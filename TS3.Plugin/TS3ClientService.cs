using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public enum TS3UserEventType
    {
        Joined,
        Left
    }

    public sealed class TS3UserEventArgs : EventArgs
    {
        public int ClientId { get; }
        public string Nickname { get; }
        public TS3UserEventType EventType { get; }

        public TS3UserEventArgs(int clientId, string nickname, TS3UserEventType eventType)
        {
            ClientId = clientId;
            Nickname = nickname;
            EventType = eventType;
        }
    }

    public class TS3ClientService : IDisposable
    {
        private static readonly TimeSpan MinRetryDelay = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

        private readonly Random _random = new Random();

        private readonly SemaphoreSlim _startLock = new SemaphoreSlim(1, 1);
        private readonly SemaphoreSlim _commandLock = new SemaphoreSlim(1, 1);

        private readonly Dictionary<string, Func<TS3NotificationResult, CancellationToken, Task>> _notificationHandlers;

        private TS3ConnectionSession _session = new TS3ConnectionSession();
        private CancellationTokenSource _cancellationSource;
        private CancellationTokenSource _activeSessionCts;
        internal TS3ClientState Current { get; } = new TS3ClientState();

        public event EventHandler<TS3UserEventArgs> UserEvent;
        public event EventHandler StateChanged;
        public event EventHandler TelemetryChanged;

        private void OnUserJoined(int clientId, string nickname)
        {
            UserEvent?.Invoke(this, new TS3UserEventArgs(clientId, nickname, TS3UserEventType.Joined));
        }

        private void OnUserLeft(int clientId, string nickname)
        {
            UserEvent?.Invoke(this, new TS3UserEventArgs(clientId, nickname, TS3UserEventType.Left));
        }

        public TS3ClientService()
        {
            Current.StateChanged += CurrentStateChanged;
            _notificationHandlers = new Dictionary<string, Func<TS3NotificationResult, CancellationToken, Task>>(StringComparer.OrdinalIgnoreCase)
            {
                { "notifyconnectstatuschange", HandleConnectStatusChangeAsync },
                { "notifyclientmoved", HandleClientMovedAsync },
                { "notifycliententerview", HandleClientEnterViewAsync },
                { "notifyclientleftview", HandleClientLeftViewAsync },
                { "notifytalkstatuschange", HandleTalkStatusChangeAsync },
                { "notifyserveredited", HandleServerEditedAsync }
            };
        }

        private void CurrentStateChanged(object sender, EventArgs e)
        {
            StateChanged?.Invoke(this, e);
        }

        public ConcurrentDictionary<int, TS3User> Users { get; } = new ConcurrentDictionary<int, TS3User>();

        public async Task StartAsync(string host, int port, string apiKey)
        {
            await _startLock.WaitAsync().ConfigureAwait(false);
            try
            {
                Stop();
                Current.ClientQueryEndpoint = $"{host}:{port}";
                Current.Retrying = true;
                _cancellationSource = new CancellationTokenSource();

                var token = _cancellationSource.Token;

                var currentDelay = MinRetryDelay;

                while (!token.IsCancellationRequested)
                {
                    bool sessionWasConnected = false;
                    var retryDelay = GetDelayWithJitter(currentDelay);

                    using (var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        _activeSessionCts = sessionCts;
                        var sessionToken = sessionCts.Token;
                        Task readLoop = null;

                        try
                        {
                            _session = new TS3ConnectionSession
                            {
                                Client = new TcpClient { SendBufferSize = 256 }
                            };

                            await ConnectWithCancellationAsync(_session.Client, host, port, sessionToken);
                            TS3Log.Debug($"{nameof(StartAsync)} - Connected to {host}:{port}");
                            Current.ClientQueryConnected = true;
                            Current.Retrying = false;

                            var stream = _session.Client.GetStream();
                            _session.Reader = new StreamReader(stream);
                            _session.Writer = new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" };

                            readLoop = ReadLoopAsync(_session, sessionToken, sessionCts);

                            var handshakeReply = await ExecuteCommandAsync(null, sessionToken, "selected ");
                            if (!handshakeReply.Success)
                            {
                                TS3Log.Debug($"{nameof(StartAsync)} - Handshake failed. Next attempt in {retryDelay.TotalSeconds:0.#}s...");
                                throw new TS3CommandException("selected", handshakeReply.ErrorId, handshakeReply.ErrorMsg);
                            }
                            Current.SchandlerId = handshakeReply.TryGetInt("schandlerid", out var schandlerId) ? schandlerId : -1;

                            var authReply = await ExecuteCommandAsync($"auth apikey={apiKey}", sessionToken);
                            if (!authReply.Success)
                            {
                                Current.ClientQueryAuthenticated = false;
                                TS3Log.Debug($"{nameof(StartAsync)} - Authentication failed (Error #{authReply.ErrorId}: '{authReply.ErrorMsg}'). Next attempt in {retryDelay.TotalSeconds:0.#}s...");
                                throw new TS3CommandException("auth", authReply.ErrorId, authReply.ErrorMsg);
                            }
                            Current.ClientQueryAuthenticated = true;

                            await SetupNotificationsAsync(sessionToken);
                            await SyncCurrentStateAsync(sessionToken);
                            OnTelemetryChanged();
                            var notificationLoop = ReadNotificationsLoopAsync(sessionToken);
                            sessionWasConnected = true;

                            var keepAliveLoop = KeepAliveReadLoopAsync(sessionToken);
                            await Task.WhenAll(readLoop, notificationLoop, keepAliveLoop);
                        }
                        catch (OperationCanceledException)
                        {
                            TS3Log.Debug($"{nameof(StartAsync)} - Operation canceled.");
                        }
                        catch (Exception ex) when (ex is SocketException || ex.InnerException is SocketException)
                        {
                            var sockEx = (ex as SocketException) ?? (ex.InnerException as SocketException);
                            var message = $"{nameof(StartAsync)} - Could not connect to {host}:{port} ({sockEx.SocketErrorCode}). Next attempt in {retryDelay.TotalSeconds:0.#}s...";
                            TS3Log.Debug(message);
                        }
                        catch (Exception ex)
                        {
                            var message = $"{nameof(StartAsync)} - Error: {ex?.Message}. Next attempt in {retryDelay.TotalSeconds:0.#}s...";
                            TS3Log.Debug(message);
                        }
                        finally
                        {
                            sessionCts.Cancel();
                            if (readLoop != null)
                            {
                                try
                                {
                                    var completedTask = await Task.WhenAny(
                                        readLoop,
                                        Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None)
                                    ).ConfigureAwait(false);
                                    if (completedTask != readLoop)
                                    {
                                        TS3Log.Warn($"{nameof(StartAsync)} - Read loop did not stop within the shutdown timeout.");
                                    }
                                }
                                catch (Exception)
                                {
                                }
                            }
                            CleanupConnection();

                            if (ReferenceEquals(_activeSessionCts, sessionCts))
                            {
                                _activeSessionCts = null;
                            }
                        }
                    }

                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    if (sessionWasConnected)
                    {
                        currentDelay = MinRetryDelay;
                        retryDelay = GetDelayWithJitter(MinRetryDelay);
                        TS3Log.Debug($"{nameof(StartAsync)} - Disconnected from TeamSpeak. Next connection attempt in {retryDelay.TotalSeconds:0.#}s...");
                    }
                    else
                    {
                        currentDelay = TimeSpan.FromMilliseconds(
                            Math.Min(MaxRetryDelay.TotalMilliseconds, currentDelay.TotalMilliseconds * 2)
                        );
                    }

                    Current.Retrying = true;
                    try
                    {
                        await Task.Delay(retryDelay, token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
            finally
            {
                _startLock.Release();
                TS3Log.Debug($"{nameof(StartAsync)} - Start lock released - i.e service stopped.");
            }
        }


        /// <summary>
        /// Requests an immediate, non-blocking shutdown of the current connection.
        /// </summary>
        private void Stop()
        {
            CleanupConnection();

            var cancellationSource = _cancellationSource;
            _cancellationSource = null;
            try
            {
                cancellationSource?.Cancel();
            }
            finally
            {
                cancellationSource?.Dispose();
            }

            Current.Retrying = false;
        }

        /// <summary>
        /// Stops the current connection and asynchronously waits for the active
        /// connection loop to finish before returning.
        /// </summary>
        public async Task StopAsync()
        {
            await StopAsync(Timeout.InfiniteTimeSpan).ConfigureAwait(false);
        }

        public async Task<bool> StopAsync(TimeSpan timeout)
        {
            if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout));
            }

            Stop();

            var waitTask = _startLock.WaitAsync();
            if (await Task.WhenAny(waitTask, Task.Delay(timeout)).ConfigureAwait(false) != waitTask)
            {
                _ = waitTask.ContinueWith(
                    task =>
                    {
                        if (task.Status == TaskStatus.RanToCompletion)
                        {
                            _startLock.Release();
                        }
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
                return false;
            }

            _startLock.Release();
            return true;
        }

        public void Dispose()
        {
            Stop();
        }

        private static async Task ConnectWithCancellationAsync(
            TcpClient client,
            string host,
            int port,
            CancellationToken cancellationToken)
        {
            var connectTask = client.ConnectAsync(host, port);
            var cancellationTask = Task.Delay(Timeout.Infinite, cancellationToken);

            if (await Task.WhenAny(connectTask, cancellationTask).ConfigureAwait(false) != connectTask)
            {
                try
                {
                    client.Close();
                }
                catch (Exception)
                {
                }

                _ = connectTask.ContinueWith(
                    task => { var ignored = task.Exception; },
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);

                cancellationToken.ThrowIfCancellationRequested();
            }

            await connectTask.ConfigureAwait(false);
        }

        private TimeSpan GetDelayWithJitter(TimeSpan delay)
        {
            var jitterMs = _random.Next(0, 1000);
            var totalMs = Math.Min(MaxRetryDelay.TotalMilliseconds, delay.TotalMilliseconds + jitterMs);
            return TimeSpan.FromMilliseconds(totalMs);
        }

        private void CleanupConnection()
        {
            _session.Dispose();

            Users.Clear();

            Current.Disconnect();
        }


        private async Task SetupNotificationsAsync(CancellationToken token)
        {
            var numberOfEvents = 0;
            foreach (var eventName in _notificationHandlers.Keys)
            {
                var notificationResult = await ExecuteCommandAsync(
                    $"clientnotifyregister schandlerid={Current.SchandlerId} event={eventName}",
                    token);

                if (notificationResult.Success)
                {
                    numberOfEvents++;
                    TS3Log.Debug($"{nameof(SetupNotificationsAsync)} - Registered for event: {eventName}");
                }
                else
                {
                    TS3Log.Warn(
                        $"{nameof(SetupNotificationsAsync)} - Failed to register for event: {eventName}. " +
                        $"Error #{notificationResult.ErrorId}: '{notificationResult.ErrorMsg}'");
                }
            }
            TS3Log.Debug($"{nameof(SetupNotificationsAsync)} - {numberOfEvents} event handlers registered.");
        }




        /// <summary>
        /// Retrieves our identity and synchronizes channel and user lists.
        /// </summary>
        private async Task SyncCurrentStateAsync(CancellationToken token)
        {
            await RefreshServerInfoAsync(token);

            var whoamiResult = await ExecuteCommandAsync("whoami", token);
            if (!whoamiResult.Success)
            {
                return;
            }

            Current.MyClientId = whoamiResult.TryGetInt("clid", out var clientId) ? clientId : -1;
            Current.MyChannelId = whoamiResult.TryGetInt("cid", out var channelId) ? channelId : -1;

            if (Current.MyChannelId > 0)
            {
                await RefreshChannelAndUsersAsync(token);
            }
        }

        private async Task RefreshServerInfoAsync(CancellationToken token)
        {
            var serverInfoResult = await ExecuteCommandAsync(
                "servervariable virtualserver_name virtualserver_port",
                token);
            if (!serverInfoResult.Success)
            {
                return;
            }
            Current.VirtualServer = (serverInfoResult.TryGetString("virtualserver_name", out var serverName) ? serverName : string.Empty)
                + ":" + (serverInfoResult.TryGetInt("virtualserver_port", out var serverPort) ? serverPort : -1);
        }


        /// <summary>
        /// Updates channel name and builds the list of users in the current channel.
        /// </summary>
        private async Task RefreshChannelAndUsersAsync(CancellationToken token)
        {
            // Fetch channel name
            var chanResult = await ExecuteCommandAsync($"channelvariable cid={Current.MyChannelId} channel_name", token);
            if (chanResult.Success && chanResult.TryGetString("channel_name", out var channelName))
            {
                Current.MyChannelName = channelName;
            }

            var activeChannelClids = new HashSet<int>();

            // Fetch client list
            var clientlistResult = await ExecuteCommandAsync("clientlist -voice -away", token);
            if (clientlistResult.Success)
            {
                var allClients = clientlistResult.CollectAll(("clid", TS3ValueType.Int), ("cid", TS3ValueType.Int));
                foreach (var client in allClients)
                {
                    var clid = (int)client.Values["clid"];
                    var cid = (int)client.Values["cid"];
                    if (cid == Current.MyChannelId)
                    {
                        activeChannelClids.Add(clid);
                        client.RawValues.TryGetString("client_nickname", out var nickname, string.Empty);
                        client.RawValues.TryGetBool("client_flag_talking", out var isTalking);
                        var user = Users.GetOrAdd(clid, id => new TS3User
                        {
                            ClientId = id,
                        });
                        user.IsMyself = clid == Current.MyClientId;
                        user.Nickname = nickname;
                        user.IsTalking = isTalking;
                    }
                }

                // Remove clients that are no longer in the channel
                foreach (var existingClid in Users.Keys.ToList())
                {
                    if (!activeChannelClids.Contains(existingClid))
                    {
                        Users.TryRemove(existingClid, out _);
                    }
                }
                TS3Log.Debug($"Channel updated: '{Current.MyChannelName}' ({Current.MyChannelId}) having {Users.Count} clients.");
            }
        }


        private async Task KeepAliveReadLoopAsync(CancellationToken token)
        {
            var keepAliveFailureReported = false;

            while (!token.IsCancellationRequested)
            {
                try
                {
                    var result = await ExecuteCommandAsync("currentschandlerid", token, "error ", 3000);
                    if (!result.Success)
                    {
                        var message = $"{nameof(KeepAliveReadLoopAsync)} - Keep-alive command failed: Error #{result.ErrorId}: '{result.ErrorMsg}'";
                        if (!keepAliveFailureReported)
                        {
                            TS3Log.Warn(message);
                            keepAliveFailureReported = true;
                        }
                        else
                        {
                            TS3Log.Debug(message);
                        }
                    }
                    else
                    {
                        keepAliveFailureReported = false;
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    var message = $"{nameof(KeepAliveReadLoopAsync)} - Keep-alive command failed: {ex.Message}";
                    if (!keepAliveFailureReported)
                    {
                        TS3Log.Warn(message);
                        keepAliveFailureReported = true;
                    }
                    else
                    {
                        TS3Log.Debug(message);
                    }
                }
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            TS3Log.Debug($"{nameof(KeepAliveReadLoopAsync)} - Loop ended.");
        }


        private async Task ReadLoopAsync(
            TS3ConnectionSession session,
            CancellationToken token,
            CancellationTokenSource sessionCts)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var line = await session.Reader.ReadLineAsync();
                    if (line == null)
                    {
                        TS3Log.Debug($"{nameof(ReadLoopAsync)} - TeamSpeak socket closed by remote host.");
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    TS3Log.Debug($"{nameof(ReadLoopAsync)} - << {line}");

                    if (line.StartsWith("notify", StringComparison.OrdinalIgnoreCase))
                    {
                        session.Notifications.Push(new TS3NotificationResult(line));
                    }
                    else if (session.CurrentCommand != null && !string.IsNullOrEmpty(session.CurrentCommand.StopLine))
                    {
                        if (line.StartsWith(session.CurrentCommand.StopLine, StringComparison.OrdinalIgnoreCase))
                        {
                            session.CommandReplies.Push(session.CurrentCommand.Done(line));

                        }
                        else
                        {
                            session.CurrentCommand.AddResultLine(line);
                        }
                    }
                    else
                    {
                        TS3Log.Debug($"{nameof(ReadLoopAsync)} - Received unexpected line: '{line} - No ongoing command");
                    }
                }
            }

            catch (OperationCanceledException)
            {
                // Normal session shutdown.
            }
            catch (ObjectDisposedException) when (token.IsCancellationRequested)
            {
                // Normal shutdown after the connection was disposed.
            }
            catch (IOException) when (token.IsCancellationRequested)
            {
                // Normal shutdown after the connection was closed.
            }
            catch (Exception ex)
            {
                TS3Log.Warn($"{nameof(ReadLoopAsync)} - Read loop failed: {ex.Message}");
            }
            finally
            {
                sessionCts.Cancel();
            }

            TS3Log.Debug($"{nameof(ReadLoopAsync)} - Loop ended.");
        }

        private async Task ReadNotificationsLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var notificationResult = await _session.Notifications.PopAsync(token);
                    if (notificationResult == null)
                    {
                        TS3Log.Warn($"{nameof(ReadNotificationsLoopAsync)} - Notification queue returned null.");
                        break;
                    }

                    if (_notificationHandlers.TryGetValue(notificationResult.Notification, out var handler))
                    {
                        try
                        {
                            await handler(notificationResult, token);
                            OnTelemetryChanged();
                        }
                        catch (Exception ex) when (!(ex is OperationCanceledException))
                        {
                            TS3Log.Error($"{nameof(ReadNotificationsLoopAsync)} - Error processing notification: {notificationResult}", ex);
                        }
                    }
                    else
                    {
                        TS3Log.Debug($"{nameof(ReadNotificationsLoopAsync)} - No handler registered for notification: {notificationResult}");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown when session cancels
            }
            TS3Log.Debug($"{nameof(ReadNotificationsLoopAsync)} - Loop ended.");
        }

        private void OnTelemetryChanged()
        {
            try
            {
                TelemetryChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                TS3Log.Error("Failed to notify telemetry listeners.", ex);
            }
        }

        private async Task HandleConnectStatusChangeAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetString("status", out var status))
            {
                return;
            }

            if (status.Equals("disconnected", StringComparison.OrdinalIgnoreCase))
            {
                TS3Log.Debug($"{nameof(HandleConnectStatusChangeAsync)} - Disconnected from TeamSpeak server.");

                Current.DisconnectFromServer();
                Users.Clear();
                return;
            }

            if (status.Equals("connection_established", StringComparison.OrdinalIgnoreCase))
            {
                TS3Log.Debug($"{nameof(HandleConnectStatusChangeAsync)} - Connected to TeamSpeak server.");
                await SyncCurrentStateAsync(token);
                return;
            }

            TS3Log.Debug($"{nameof(HandleConnectStatusChangeAsync)} - Unhandled connection status: {status}");
        }

        private async Task HandleServerEditedAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            await RefreshServerInfoAsync(token);
        }

        private async Task HandleClientMovedAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetInt("clid", out var clientId) ||
                !notificationResult.TryGetInt("ctid", out var targetChannelId))
            {
                // If the notification does not contain the required information, we cannot process it.
                return;
            }

            if (clientId == Current.MyClientId)
            {
                Current.MyChannelId = targetChannelId;
                Users.Clear();
                if (Current.MyChannelId > 0)
                {
                    // If we moved to a new channel, refresh the channel name and user list - which also adds myself to the list of users.
                    await RefreshChannelAndUsersAsync(token);
                }
                return;
            }

            if (targetChannelId == Current.MyChannelId)
            {
                var user = new TS3User
                {
                    ClientId = clientId
                };
                var wasAdded = Users.TryAdd(clientId, user);
                if (!Users.TryGetValue(clientId, out user)) {
                    TS3Log.Warn($"${nameof(HandleClientMovedAsync)} - Failed to retrieve user {clientId} from to Users dictionary.");
                    return; 
                }

                user.IsMyself = clientId == Current.MyClientId;

                if (string.IsNullOrEmpty(user.Nickname))
                {
                    if (notificationResult.TryGetString("client_nickname", out var nick))
                    {
                        user.Nickname = nick;
                    }
                    else
                    {
                        var nickResult = await ExecuteCommandAsync($"clientvariable clid={clientId} client_nickname", token);
                        if (nickResult.Success && nickResult.TryGetString("client_nickname", out nick))
                        {
                            user.Nickname = nick;
                        }
                    }
                }

                if (!user.IsMyself && wasAdded)
                {
                    var displayName = !string.IsNullOrWhiteSpace(user.Nickname) ? user.Nickname : $"Client #{clientId}";
                    OnUserJoined(clientId, displayName);
                }
                return;
            }

            if (Users.TryRemove(clientId, out var leavingUser))
            {
                if (!leavingUser.IsMyself)
                {
                    var displayName = !string.IsNullOrWhiteSpace(leavingUser.Nickname) ? leavingUser.Nickname : $"Client #{clientId}";
                    OnUserLeft(clientId, displayName);
                }
            }
        }

        private Task HandleClientEnterViewAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetInt("clid", out var clientId) ||
                (!notificationResult.TryGetInt("ctid", out var targetChannelId) &&
                 !notificationResult.TryGetInt("ctargetid", out targetChannelId)) ||
                targetChannelId != Current.MyChannelId)
            {
                return Task.CompletedTask;
            }

            var user = new TS3User
            {
                ClientId = clientId
            };

            var wasAdded = Users.TryAdd(clientId, user);
            user.IsMyself = clientId == Current.MyClientId;
            if (notificationResult.TryGetString("client_nickname", out var nickname, string.Empty))
            {
                user.Nickname = nickname;
            }

            if (!user.IsMyself && wasAdded)
            {
                var displayName = !string.IsNullOrWhiteSpace(user.Nickname) ? user.Nickname : $"Client #{clientId}";
                OnUserJoined(clientId, displayName);
            }

            return Task.CompletedTask;
        }

        private Task HandleClientLeftViewAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (notificationResult.TryGetInt("clid", out var clientId))
            {
                if (Users.TryRemove(clientId, out var leavingUser))
                {
                    if (!leavingUser.IsMyself)
                    {
                        var displayName = !string.IsNullOrWhiteSpace(leavingUser.Nickname) ? leavingUser.Nickname : $"Client #{clientId}";
                        OnUserLeft(clientId, displayName);
                    }
                }
                if (clientId == Current.MyClientId)
                {
                    Current.DisconnectFromChannel();
                }
            }

            return Task.CompletedTask;
        }

        private Task HandleTalkStatusChangeAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetInt("clid", out var clientId) ||
                !notificationResult.TryGetInt("status", out var status) ||
                !notificationResult.TryGetBool("isreceivedwhisper", out var isReceivedWhisper))
            {
                return Task.CompletedTask;
            }

            if (Users.TryGetValue(clientId, out var user))
            {
                user.IsTalking = status == 1;
                user.IsReceivedWhisper = isReceivedWhisper;
            }

            return Task.CompletedTask;
        }

        private async Task<TS3CommandResult> ExecuteCommandAsync(
            string command,
            CancellationToken token,
            string stopLine = "error ",
            int timeoutMs = 5000)
        {
            var lockAcquired = false;
            try
            {
                await _commandLock.WaitAsync(token).ConfigureAwait(false);
                lockAcquired = true;

                if (_session.CurrentCommand != null)
                {
                    TS3Log.Warn($"{nameof(ExecuteCommandAsync)} - Command '{command}' not empty, waiting for the previous command '{_session.CurrentCommand.Command}' to complete.");
                }
                _session.CurrentCommand = new TS3Command
                {
                    Command = command,
                    StopLine = stopLine
                };

                if (!string.IsNullOrWhiteSpace(command))
                {
                    TS3Log.Debug($"{nameof(ExecuteCommandAsync)} - >> " + command);
                    await _session.Writer.WriteLineAsync(command).ConfigureAwait(false);
                }

                var replyTask = _session.CommandReplies.PopAsync(token);
                var timeoutTask = Task.Delay(timeoutMs, token);
                if (await Task.WhenAny(replyTask, timeoutTask).ConfigureAwait(false) != replyTask)
                {
                    token.ThrowIfCancellationRequested();
                    TS3Log.Debug(
                        $"{nameof(ExecuteCommandAsync)} - Command '{command}' timed out after {timeoutMs}ms. " +
                        "Aborting the current session.");
                    _activeSessionCts?.Cancel();
                    _session.Dispose();
                    var timeoutResult = new TS3CommandResult { Command = command };
                    timeoutResult.Done("error id=-1 msg=command\\stimeout");
                    return timeoutResult;
                }

                var result = await replyTask.ConfigureAwait(false);
                if (!result.Success)
                {
                    TS3Log.Debug($"{nameof(ExecuteCommandAsync)} - Command '{command}' failed with error #{result.ErrorId}: '{result.ErrorMsg}'");
                }
                return result;
            }
            finally
            {
                if (lockAcquired)
                {
                    _session.CurrentCommand = null;
                    _commandLock.Release();
                }
            }
        }
    }

}
