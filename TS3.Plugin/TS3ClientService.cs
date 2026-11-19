using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public sealed class TS3ClientState
    {
        public string Host { get; internal set; }
        public bool Connected { get; internal set; }
        public int SchandlerId { get; internal set; }
        public bool Authenticated { get; internal set; }

        public string ServerName { get; internal set; }

        public int MyClientId { get; internal set; }
        public int MyChannelId { get; internal set; }
        public string MyChannelName { get; internal set; }

        public TS3ClientState()
        {
            Disconnect(); // Initialize to disconnected state
        }

        internal void Disconnect()
        {
            Host = string.Empty;
            Connected = false;
            Authenticated = false;
            SchandlerId = -1;
            DisconnectFromServer();
        }

        internal void DisconnectFromServer() {
            DisconnectFromChannel();
            ServerName = string.Empty;
        }

        /// <summary>
        ///    Disconnected from any channel
        /// </summary>
        /// <returns></returns>
        internal void DisconnectFromChannel()
        {
            MyClientId = -1;
            MyChannelId = -1;
            MyChannelName = string.Empty;
        }
    }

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

        private readonly AsyncQueue<TS3CommandResult> _commandReply = new AsyncQueue<TS3CommandResult>();
        private readonly AsyncQueue<TS3NotificationResult> _notifications = new AsyncQueue<TS3NotificationResult>();
        private readonly Dictionary<string, Func<TS3NotificationResult, CancellationToken, Task>> _notificationHandlers;

        private TcpClient _client;
        private StreamReader _reader;
        private StreamWriter _writer;
        private CancellationTokenSource _cancellationSource;

        private TS3Command _currentCommand;
        internal TS3ClientState Current { get; } = new TS3ClientState();

        public event EventHandler<TS3UserEventArgs> UserEvent;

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

        public ConcurrentDictionary<int, TS3User> Users { get; } = new ConcurrentDictionary<int, TS3User>();

        public async Task StartAsync(string host, int port, string apiKey)
        {
            if (!await _startLock.WaitAsync(1000))
            {
                TS3Log.Warn($"{nameof(StartAsync)} - Already starting or already running. Ignoring duplicate start request.");
                return;
            }
            try
            {
                Stop();
                Current.Host = host ?? string.Empty;
                _cancellationSource = new CancellationTokenSource();

                var token = _cancellationSource.Token;

                var currentDelay = MinRetryDelay;

                while (!token.IsCancellationRequested)
                {
                    bool sessionWasConnected = false;
                    var retryDelay = GetDelayWithJitter(currentDelay);

                    using (var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        var sessionToken = sessionCts.Token;

                        try
                        {
                            _client = new TcpClient { SendBufferSize = 256 };

                            await _client.ConnectAsync(host, port);
                            TS3Log.Info($"{nameof(StartAsync)} - Connected to {host}:{port}");
                            Current.Connected = true;


                            var stream = _client.GetStream();
                            _reader = new StreamReader(stream);
                            _writer = new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" };

                            var readLoop = ReadLoopAsync(sessionToken, sessionCts);

                            var handshakeReply = await ExecuteCommandAsync(null, sessionToken, "selected ");
                            if (!handshakeReply.Success)
                            {
                                TS3Log.Error($"{nameof(StartAsync)} - Handshake failed.  Retrying in {{retryDelay.TotalSeconds:0.#}}s...\"");
                                break;
                            }
                            Current.SchandlerId = handshakeReply.TryGetInt("schandlerid", out var schandlerId) ? schandlerId : -1;

                            var authReply = await ExecuteCommandAsync($"auth apikey={apiKey}", sessionToken);
                            if (!authReply.Success)
                            {
                                Current.Authenticated = false;
                                TS3Log.Error($"{nameof(StartAsync)} - Authentication failed (Error #{authReply.ErrorId}: '{authReply.ErrorMsg}'). Please ensure configuring settings accordingly. Retrying in {retryDelay.TotalSeconds:0.#}s...");
                                break;
                            }
                            Current.Authenticated = true;

                            await SetupNotificationsAsync(sessionToken);
                            await SyncCurrentStateAsync(sessionToken);
                            var notificationLoop = ReadNotificationsLoopAsync(sessionToken);
                            sessionWasConnected = true;

                            var keepAliveLoop = KeepAliveReadLoopAsync(sessionToken);
                            await Task.WhenAll(readLoop, notificationLoop, keepAliveLoop);
                        }
                        catch (OperationCanceledException)
                        {
                            TS3Log.Info($"{nameof(StartAsync)} - Operation canceled.");
                        }
                        catch (Exception ex) when (ex is SocketException || ex.InnerException is SocketException)
                        {
                            var sockEx = (ex as SocketException) ?? (ex.InnerException as SocketException);
                            TS3Log.Debug($"{nameof(StartAsync)} - Could not connect to {host}:{port} ({sockEx.SocketErrorCode}). Retrying in {retryDelay.TotalSeconds:0.#}s...");
                        }
                        catch (Exception ex)
                        {
                            TS3Log.Error($"{nameof(StartAsync)} - Error: {ex?.Message}. Retrying in {retryDelay.TotalSeconds:0.#}s...", ex);
                        }
                        finally
                        {
                            sessionCts.Cancel();
                            CleanupConnection();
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
                        TS3Log.Info($"{nameof(StartAsync)} - Disconnected from TeamSpeak. Reconnecting in {retryDelay.TotalSeconds:0.#}s...");
                    }
                    else
                    {
                        currentDelay = TimeSpan.FromMilliseconds(
                            Math.Min(MaxRetryDelay.TotalMilliseconds, currentDelay.TotalMilliseconds * 2)
                        );
                    }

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
                TS3Log.Info($"{nameof(StartAsync)} - Start lock released - i.e service stopped.");
            }
        }


        public void Stop()
        {
            _cancellationSource?.Cancel();
            _cancellationSource?.Dispose();
            _cancellationSource = null;

            CleanupConnection();
        }

        public void Dispose()
        {
            Stop();
        }

        private TimeSpan GetDelayWithJitter(TimeSpan delay)
        {
            var jitterMs = _random.Next(0, 1000);
            var totalMs = Math.Min(MaxRetryDelay.TotalMilliseconds, delay.TotalMilliseconds + jitterMs);
            return TimeSpan.FromMilliseconds(totalMs);
        }

        private void CleanupConnection()
        {
            try { _reader?.Dispose(); } catch { }
            _reader = null;

            try { _writer?.Dispose(); } catch { }
            _writer = null;

            try { _client?.Close(); } catch { }
            _client = null;


            Users.Clear();

            _commandReply.Clear();
            _notifications.Clear();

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
            TS3Log.Info($"{nameof(SetupNotificationsAsync)} - {numberOfEvents} event handlers registered.");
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
            Current.ServerName = (serverInfoResult.TryGetString("virtualserver_name", out var serverName) ? serverName : string.Empty)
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
                        var user = Users.GetOrAdd(clid, id => new TS3User
                        {
                            ClientId = id,
                            IsMyself = (clid == Current.MyClientId),
                            Nickname = client.RawValues.TryGetValue("client_nickname", out var nick) ? nick : string.Empty,
                            IsTalking = client.RawValues.TryGetInt("client_flag_talking", out var talking) && talking == 1
                        });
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
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var result = await ExecuteCommandAsync("currentschandlerid", token, "error ", 3000);
                    if (!result.Success)
                    {
                        TS3Log.Warn($"{nameof(KeepAliveReadLoopAsync)} - Keep-alive command failed: Error #{result.ErrorId}: '{result.ErrorMsg}'");
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    TS3Log.Warn($"{nameof(KeepAliveReadLoopAsync)} - Keep-alive command failed: {ex.Message}");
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
            TS3Log.Info($"{nameof(KeepAliveReadLoopAsync)} - Loop ended.");
        }


        private async Task ReadLoopAsync(CancellationToken token, CancellationTokenSource sessionCts)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var line = await _reader.ReadLineAsync();
                    if (line == null)
                    {
                        TS3Log.Info($"{nameof(ReadLoopAsync)} - TeamSpeak socket closed by remote host.");
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    TS3Log.Info($"{nameof(ReadLoopAsync)} - << {line}");

                    if (line.StartsWith("notify", StringComparison.OrdinalIgnoreCase))
                    {
                        _notifications.Push(new TS3NotificationResult(line));
                    }
                    else if (_currentCommand != null && !string.IsNullOrEmpty(_currentCommand.StopLine))
                    {
                        if (line.StartsWith(_currentCommand.StopLine, StringComparison.OrdinalIgnoreCase))
                        {
                            _commandReply.Push(_currentCommand.Done(line));

                        }
                        else
                        {
                            _currentCommand.AddResultLine(line);
                        }
                    }
                    else
                    {
                        TS3Log.Info($"{nameof(ReadLoopAsync)} - Received unexpected line: '{line} - No ongoing command");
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

            TS3Log.Info($"{nameof(ReadLoopAsync)} - Loop ended.");
        }

        private async Task ReadNotificationsLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var notificationResult = await _notifications.PopAsync(token);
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
                        }
                        catch (Exception ex) when (!(ex is OperationCanceledException))
                        {
                            TS3Log.Error($"{nameof(ReadNotificationsLoopAsync)} - Error processing notification: {notificationResult}", ex);
                        }
                    }
                    else
                    {
                        TS3Log.Warn($"{nameof(ReadNotificationsLoopAsync)} - No handler registered for notification: {notificationResult}");
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown when session cancels
            }
            TS3Log.Info($"{nameof(ReadNotificationsLoopAsync)} - Loop ended.");
        }

        private async Task HandleConnectStatusChangeAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetString("status", out var status))
            {
                return;
            }

            if (status.Equals("disconnected", StringComparison.OrdinalIgnoreCase))
            {
                TS3Log.Info($"{nameof(HandleConnectStatusChangeAsync)} - Disconnected from TeamSpeak server.");

                Current.DisconnectFromServer();
                Users.Clear();
                return;
            }

            if (status.Equals("connection_established", StringComparison.OrdinalIgnoreCase))
            {
                TS3Log.Info($"{nameof(HandleConnectStatusChangeAsync)} - Connected to TeamSpeak server.");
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
                return;
            }

            if (clientId == Current.MyClientId)
            {
                Current.MyChannelId = targetChannelId;
                Users.Clear();

                if (Current.MyChannelId > 0)
                {
                    await RefreshChannelAndUsersAsync(token);
                }
                return;
            }

            if (targetChannelId == Current.MyChannelId)
            {
                var user = Users.GetOrAdd(clientId, id => new TS3User
                {
                    ClientId = id,
                });

                user.IsMyself = clientId == Current.MyClientId;

                if (string.IsNullOrEmpty(user.Nickname))
                {
                    var nickResult = await ExecuteCommandAsync($"clientvariable clid={clientId} client_nickname", token);
                    if (nickResult.Success && nickResult.TryGetString("client_nickname", out var nick))
                    {
                        user.Nickname = nick;
                    }
                }

                if (!user.IsMyself)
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

            var user = Users.GetOrAdd(clientId, id => new TS3User
            {
                ClientId = id,
            });
            user.IsMyself = clientId == Current.MyClientId;
            user.Nickname = notificationResult.TryGetString("client_nickname", out var nickname) ? nickname : string.Empty;

            if (!user.IsMyself)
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
                    Current.MyChannelId = -1;
                    Current.MyChannelName = string.Empty;
                }
            }

            return Task.CompletedTask;
        }

        private Task HandleTalkStatusChangeAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetInt("clid", out var clientId) ||
                !notificationResult.TryGetInt("status", out var status) ||
                !notificationResult.TryGetInt("isreceivedwhisper", out var isReceivedWhisper))
            {
                return Task.CompletedTask;
            }

            if (Users.TryGetValue(clientId, out var user))
            {
                user.IsTalking = status == 1;
                user.IsReceivedWhisper = isReceivedWhisper == 1;
            }

            return Task.CompletedTask;
        }

        private async Task<TS3CommandResult> ExecuteCommandAsync(
            string command,
            CancellationToken token,
            string stopLine = "error ",
            int timeoutMs = 5000)
        {
            using (var timeoutCts = new CancellationTokenSource(timeoutMs))
            using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, timeoutCts.Token))
            {
                var cmdToken = linkedCts.Token;
                bool lockAcquired = false;
                try
                {
                    await _commandLock.WaitAsync(cmdToken);
                    lockAcquired = true;

                    _currentCommand = new TS3Command
                    {
                        Command = command,
                        StopLine = stopLine
                    };

                    if (!string.IsNullOrWhiteSpace(command))
                    {
                        TS3Log.Info($"{nameof(ExecuteCommandAsync)} - >> " + command);
                        await _writer.WriteLineAsync(command);
                    }

                    var result = await _commandReply.PopAsync(cmdToken);
                    if (!result.Success)
                    {
                        TS3Log.Debug($"{nameof(ExecuteCommandAsync)} - Command '{command}' failed with error #{result.ErrorId}: '{result.ErrorMsg}'");
                    }
                    return result;
                }
                catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !token.IsCancellationRequested)
                {
                    TS3Log.Warn($"{nameof(ExecuteCommandAsync)} - Command '{command}' timed out after {timeoutMs}ms.");
                    var timeoutResult = new TS3CommandResult { Command = command };
                    timeoutResult.Done("error id=-1 msg=command\\stimeout");
                    return timeoutResult;
                }
                finally
                {
                    if (lockAcquired)
                    {
                        _currentCommand = null;
                        _commandLock.Release();
                    }
                }
            }
        }
    }

}
