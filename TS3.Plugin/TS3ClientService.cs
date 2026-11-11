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

    public class TS3ClientService : IDisposable
    {
        private static readonly TimeSpan MinRetryDelay = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

        private readonly Random _random = new Random();
        private readonly SemaphoreSlim _commandLock = new SemaphoreSlim(1, 1);
        private readonly AsyncQueue<TS3CommandResult> _commandReply = new AsyncQueue<TS3CommandResult>();
        private readonly AsyncQueue<TS3NotificationResult> _notifications = new AsyncQueue<TS3NotificationResult>();
        private readonly Dictionary<string, Func<TS3NotificationResult, CancellationToken, Task>> _notificationHandlers;

        private TcpClient _client;
        private StreamReader _reader;
        private StreamWriter _writer;
        private CancellationTokenSource _cancellationSource;
        
        private TS3Command _currentCommand;

        private readonly SemaphoreSlim _startLock = new SemaphoreSlim(1, 1);

        public TS3ClientService()
        {
            _notificationHandlers = new Dictionary<string, Func<TS3NotificationResult, CancellationToken, Task>>(StringComparer.OrdinalIgnoreCase)
            {
                { "notifyconnectstatuschange", HandleConnectStatusChangeAsync },
                { "notifyclientmoved", HandleClientMovedAsync },
                { "notifycliententerview", HandleClientEnterViewAsync },
                { "notifyclientleftview", HandleClientLeftViewAsync },
                { "notifytalkstatuschange", HandleTalkStatusChangeAsync }
            };
        }

        public bool IsConnected => _client != null && _client.IsStillConnected();
        public bool IsInChannel => IsConnected && MyChannelId > 0;

        public int SchandlerId { get; private set; } = -1;
        public int MyClientId { get; private set; } = -1;
        public int MyChannelId { get; private set; } = -1;

        public string CurrentChannelName =>
            MyChannelId > 0 && Channels.TryGetValue(MyChannelId, out var channelName)
                ? channelName
                : string.Empty;

        public ConcurrentDictionary<int, string> Channels { get; } = new ConcurrentDictionary<int, string>();
        public ConcurrentDictionary<int, TS3User> Users { get; } = new ConcurrentDictionary<int, TS3User>();

        public async Task StartAsync(string host, int port, string apiKey)
        {
            await _startLock.WaitAsync();

            try
            {
                Stop();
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

                            var stream = _client.GetStream();
                            _reader = new StreamReader(stream);
                            _writer = new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" };

                            var readLoop = ReadLoopAsync(sessionToken, sessionCts);

                            var handshakeReply = await ExecuteCommandAsync(null, sessionToken, "selected ");
                            SchandlerId = handshakeReply.TryGetInt("schandlerid", out var schandlerId) ? schandlerId : -1;

                            var authReply = await ExecuteCommandAsync($"auth apikey={apiKey}", sessionToken);
                            if (!authReply.Success)
                            {
                                TS3Log.Warn($"{nameof(StartAsync)} - Authentication failed (Error #{authReply.ErrorId}: '{authReply.ErrorMsg}'). Retrying in {retryDelay.TotalSeconds:0.#}s...");
                            }
                            else
                            {
                                foreach (var eventName in _notificationHandlers.Keys)
                                {
                                    var notificationResult = await ExecuteCommandAsync(
                                        $"clientnotifyregister schandlerid={SchandlerId} event={eventName}",
                                        sessionToken);

                                    if (notificationResult.Success)
                                    {
                                        TS3Log.Info($"{nameof(StartAsync)} - Registered for event: {eventName}");
                                    }
                                    else
                                    {
                                        TS3Log.Warn(
                                            $"{nameof(StartAsync)} - Failed to register for event: {eventName}. " +
                                            $"Error #{notificationResult.ErrorId}: '{notificationResult.ErrorMsg}'");
                                    }
                                }
                                TS3Log.Info($"{nameof(StartAsync)} - Event handlers registered.");


                                await SyncCurrentStateAsync(sessionToken);

                                var notificationLoop = ReadNotificationsLoopAsync(sessionToken);



                                sessionWasConnected = true;

                                await Task.WhenAll(readLoop, notificationLoop);
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            TS3Log.Info($"{nameof(StartAsync)} - Operation canceled.");
                        }
                        catch (Exception ex) when (ex is SocketException || ex.InnerException is SocketException)
                        {
                            var sockEx = (ex as SocketException) ?? (ex.InnerException as SocketException);
                            TS3Log.Warn($"{nameof(StartAsync)} - Could not connect to {host}:{port} ({sockEx.SocketErrorCode}). Retrying in {retryDelay.TotalSeconds:0.#}s...");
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
            Channels.Clear();

            _commandReply.Clear();
            _notifications.Clear();
        }

        /// <summary>
        /// Retrieves our identity and synchronizes channel and user lists.
        /// </summary>
        private async Task SyncCurrentStateAsync(CancellationToken token)
        {
            var whoamiResult = await ExecuteCommandAsync("whoami", token);
            if (!whoamiResult.Success)
            {
                return;
            }

            if (whoamiResult.TryGetInt("clid", out var clid))
                MyClientId = clid;
            if (whoamiResult.TryGetInt("cid", out var cid))
                MyChannelId = cid;

            if (MyChannelId > 0)
            {
                await RefreshChannelAndUsersAsync(token);
            }
        }

        /// <summary>
        /// Updates channel name and builds the list of users in the current channel.
        /// </summary>
        private async Task RefreshChannelAndUsersAsync(CancellationToken token)
        {
            // Fetch channel name
            var chanResult = await ExecuteCommandAsync($"channelvariable cid={MyChannelId} channel_name", token);
            if (chanResult.Success && chanResult.TryGetString("channel_name", out var cName))
            {
                Channels[MyChannelId] = cName;
            }

            var activeChannelClids = new HashSet<int>();

            // Fetch client list
            var clientlistResult = await ExecuteCommandAsync("clientlist -voice -away", token);
            if (clientlistResult.Success)
            {
                var allClients = clientlistResult.CollectAll(
                    ("clid", TS3ValueType.Int),
                    ("cid", TS3ValueType.Int));
                foreach (var client in allClients) {
                    var clid = (int)client.Values["clid"];
                    var cid = (int)client.Values["cid"];
                    if (cid == MyChannelId)
                    {
                        activeChannelClids.Add(clid);
                        var user = Users.GetOrAdd(clid, id => new TS3User { ClientId = id });
                        user.ChannelId = cid;
                        user.IsMyself = (clid == MyClientId);

                        if (client.RawValues.TryGetValue("client_nickname", out var nick))
                            user.Nickname = nick;
                        if (client.RawValues.TryGetValue("client_flag_talking", out var talk) &&
                            int.TryParse(talk, NumberStyles.Integer, CultureInfo.InvariantCulture, out var talking))
                            user.IsTalking = talking == 1;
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
                TS3Log.Info($"Channel updated: '{CurrentChannelName}' ({MyChannelId}) having {Users.Count} clients.");
            }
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
                        TS3Log.Warn($"{nameof(ReadLoopAsync)} - TeamSpeak socket closed by remote host.");
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    TS3Log.Info($"{nameof(ReadLoopAsync)} - < {line}");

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
                        else _currentCommand.AddResultLine(line);
                    }
                    else { 
                        TS3Log.Warn($"{nameof(ReadLoopAsync)} - Received unexpected line: {line} - No ongoing command");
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
        }

        private async Task ReadNotificationsLoopAsync(CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested && IsConnected)
                {
                    var notificationResult = await _notifications.PopAsync(token);
                    if (notificationResult == null)
                    {
                        TS3Log.Warn($"{nameof(ReadNotificationsLoopAsync)} - Notification queue returned null.");
                        break;
                    }

                    try
                    {
                        if (_notificationHandlers.TryGetValue(notificationResult.Notification, out var handler))
                        {
                            await handler(notificationResult, token);
                        }
                        else
                        {
                            TS3Log.Warn($"{nameof(ReadNotificationsLoopAsync)} - Unhandled notification: {notificationResult.Notification}");
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        TS3Log.Error($"{nameof(ReadNotificationsLoopAsync)} - Error processing notification: {notificationResult}", ex);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown when session cancels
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
                TS3Log.Info($"{nameof(HandleConnectStatusChangeAsync)} - Disconnected from TeamSpeak server.");

                MyClientId = -1;
                MyChannelId = -1;
                Users.Clear();
                Channels.Clear();
                return;
            }

            if (status.Equals("connection_established", StringComparison.OrdinalIgnoreCase))
            {
                TS3Log.Info($"{nameof(HandleConnectStatusChangeAsync)} - Connected to TeamSpeak server.");
                await SyncCurrentStateAsync(token);
                return;
            }

            TS3Log.Warn($"{nameof(HandleConnectStatusChangeAsync)} - Unhandled connection status: {status}");
        }

        private async Task HandleClientMovedAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetInt("clid", out var clientId) ||
                !notificationResult.TryGetInt("ctid", out var targetChannelId))
            {
                return;
            }

            if (clientId == MyClientId)
            {
                MyChannelId = targetChannelId;
                Users.Clear();

                if (MyChannelId > 0)
                {
                    await RefreshChannelAndUsersAsync(token);
                }
                else
                {
                    Channels.Clear();
                }

                return;
            }

            if (targetChannelId == MyChannelId)
            {
                var user = Users.GetOrAdd(clientId, id => new TS3User
                {
                    ClientId = id,
                    ChannelId = targetChannelId
                });

                user.ChannelId = targetChannelId;
                user.IsMyself = clientId == MyClientId;
                return;
            }

            Users.TryRemove(clientId, out _);
        }

        private Task HandleClientEnterViewAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetInt("clid", out var clientId) ||
                !notificationResult.TryGetInt("ctargetid", out var targetChannelId) ||
                targetChannelId != MyChannelId)
            {
                return Task.CompletedTask;
            }

            var user = Users.GetOrAdd(clientId, id => new TS3User
            {
                ClientId = id,
                ChannelId = targetChannelId
            });

            user.ChannelId = targetChannelId;
            user.IsMyself = clientId == MyClientId;

            if (notificationResult.TryGetString("client_nickname", out var nickname))
            {
                user.Nickname = nickname;
            }

            if (notificationResult.TryGetInt("client_flag_talking", out var talking))
            {
                user.IsTalking = talking == 1;
            }

            return Task.CompletedTask;
        }

        private Task HandleClientLeftViewAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (notificationResult.TryGetInt("clid", out var clientId))
            {
                Users.TryRemove(clientId, out _);
            }

            return Task.CompletedTask;
        }

        private Task HandleTalkStatusChangeAsync(TS3NotificationResult notificationResult, CancellationToken token)
        {
            if (!notificationResult.TryGetInt("clid", out var clientId) ||
                !notificationResult.TryGetInt("status", out var status))
            {
                return Task.CompletedTask;
            }

            if (Users.TryGetValue(clientId, out var user))
            {
                user.IsTalking = status == 1;
            }

            return Task.CompletedTask;
        }

        private async Task<TS3CommandResult> ExecuteCommandAsync(
            string command,
            CancellationToken token,
            string stopLine = "error ",
            int timeoutMs = 5_000_000)
        {
            using (var timeoutCts = new CancellationTokenSource(timeoutMs))
            using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, timeoutCts.Token))
            {
                var cmdToken = linkedCts.Token;
                await _commandLock.WaitAsync(cmdToken);
                try
                {
                    _currentCommand = new TS3Command
                    {
                        Command = command,
                        StopLine = stopLine
                    };

                    if (!string.IsNullOrWhiteSpace(command))
                    {
                        TS3Log.Info($"{nameof(ExecuteCommandAsync)} - > " + command);
                        await _writer.WriteLineAsync(command);
                    }

                    var result = await _commandReply.PopAsync(cmdToken);
                    if (!result.Success)
                    {
                        TS3Log.Debug($"Command '{command}' failed with error #{result.ErrorId}: '{result.ErrorMsg}'");
                    }
                    return result;
                }
                finally
                {
                    _currentCommand = null;
                    _commandLock.Release();
                }
            }
        }
    }
}
