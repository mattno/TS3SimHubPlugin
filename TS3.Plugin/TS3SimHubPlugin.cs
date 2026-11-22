using GameReaderCommon;
using SimHub.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    [PluginName("TeamSpeak 3")]
    [PluginDescription("TeamSpeak 3 ClientQuery Integration")]
    [PluginAuthor("mattno (c) 2026")]
    public class TS3SimHubPlugin : IPlugin, IWPFSettings
    {
        private static readonly string Microphone = "🎤";

        public TS3PluginSettings Settings;
        public PluginManager PluginManager { get; set; }

        private TS3ClientService _ts3Service;
        private Task _serviceTask;
        private TS3TelemetrySnapshot _telemetrySnapshot;

        private string _lastUserAlertText = string.Empty;
        private string _lastUserAlertType = string.Empty;
        private string _lastUserAlertName = string.Empty;
        private bool _isUserAlertActive = false;
        private readonly object _alertLock = new object();
        private CancellationTokenSource _alertTimerCts;
        private readonly SemaphoreSlim _settingsLock = new SemaphoreSlim(1, 1);
        private int _isEnding;
        private readonly List<string> _currentBatchNames = new List<string>();
        private TS3UserEventType? _currentBatchType = null;
        private DateTime _lastJoinEventTime = DateTime.MinValue;
        private DateTime _lastLeaveEventTime = DateTime.MinValue;


        public void Init(PluginManager pluginManager)
        {
            Interlocked.Exchange(ref _isEnding, 0);
            PluginManager = pluginManager;
            Settings = this.ReadCommonSettings("TS3Settings", () => new TS3PluginSettings());

            _ts3Service = new TS3ClientService();
            _ts3Service.UserEvent += HandleUserEvent;

            // Register connection, channel, talk, user, and alert properties.
            this.AttachDelegate("ClientQueryEndpoint", () => Volatile.Read(ref _telemetrySnapshot).ClientQueryEndpoint);
            this.AttachDelegate("ClientQueryConnected", () => Volatile.Read(ref _telemetrySnapshot).ClientQueryConnected);
            this.AttachDelegate("ClientQueryAuthenticated", () => Volatile.Read(ref _telemetrySnapshot).ClientQueryAuthenticated);
            this.AttachDelegate("VirtualServer", () => Volatile.Read(ref _telemetrySnapshot).VirtualServer);
            this.AttachDelegate("ChannelName", () => Volatile.Read(ref _telemetrySnapshot).ChannelName);
            this.AttachDelegate("ChannelUsers", () => Volatile.Read(ref _telemetrySnapshot).ChannelUsers);
            this.AttachDelegate("ActiveSpeakers", () => Volatile.Read(ref _telemetrySnapshot).ActiveSpeakers);
            this.AttachDelegate("ActiveWhispers", () => Volatile.Read(ref _telemetrySnapshot).ActiveWhispers);
            this.AttachDelegate("IsUserAlertActive", () => Volatile.Read(ref _telemetrySnapshot).IsUserAlertActive);
            this.AttachDelegate("LastUserAlertText", () => Volatile.Read(ref _telemetrySnapshot).LastUserAlertText);
            this.AttachDelegate("LastUserAlertType", () => Volatile.Read(ref _telemetrySnapshot).LastUserAlertType);
            this.AttachDelegate("LastUserAlertName", () => Volatile.Read(ref _telemetrySnapshot).LastUserAlertName);

            // Register SimHub Events for triggers/alerts
            this.AddEvent("OnUserJoined"); // Triggered when another user joins your channel
            this.AddEvent("OnUserLeft"); // Triggered when another user leaves your channel

            try
            {
                Settings.Validate();
                StartService();
            }
            catch (InvalidOperationException ex)
            {
                TS3Log.Warn($"Invalid TeamSpeak settings: {ex.Message}");
            }
        }

        private void HandleUserEvent(object sender, TS3UserEventArgs e)
        {
            var nickname = !string.IsNullOrWhiteSpace(e.Nickname) ? e.Nickname : $"Client #{e.ClientId}";

            lock (_alertLock)
            {
                // If an alert of the same type is already active, aggregate the names into the current batch
                if (_isUserAlertActive && _currentBatchType == e.EventType)
                {
                    if (!_currentBatchNames.Contains(nickname))
                    {
                        _currentBatchNames.Add(nickname);
                    }
                }
                else
                {
                    _currentBatchNames.Clear();
                    _currentBatchNames.Add(nickname);
                    _currentBatchType = e.EventType;
                }

                _lastUserAlertName = string.Join(", ", _currentBatchNames);
                _lastUserAlertType = e.EventType == TS3UserEventType.Joined ? "JOIN" : "LEAVE";
                _lastUserAlertText = FormatBatchMessage(_currentBatchNames, e.EventType);
                _isUserAlertActive = true;

                // Reset the 4-second display timer so the aggregated message stays on screen
                _alertTimerCts?.Cancel();
                _alertTimerCts?.Dispose();
                _alertTimerCts = new CancellationTokenSource();
                var token = _alertTimerCts.Token;

                Task.Delay(4000, token).ContinueWith(t =>
                {
                    if (!t.IsCanceled)
                    {
                        lock (_alertLock)
                        {
                            _isUserAlertActive = false;
                            _currentBatchNames.Clear();
                            _currentBatchType = null;
                        }
                        RefreshTelemetrySnapshot();
                    }
                }, TaskScheduler.Default);
            }

            RefreshTelemetrySnapshot();

            // Debounce SimHub event triggers so rapid bursts don't spam audio/LED notifications
            var now = DateTime.UtcNow;
            if (e.EventType == TS3UserEventType.Joined)
            {
                if ((now - _lastJoinEventTime).TotalMilliseconds > 500)
                {
                    _lastJoinEventTime = now;
                    this.TriggerEvent("OnUserJoined");
                }
            }
            else
            {
                if ((now - _lastLeaveEventTime).TotalMilliseconds > 500)
                {
                    _lastLeaveEventTime = now;
                    this.TriggerEvent("OnUserLeft");
                }
            }
        }

        private static string FormatBatchMessage(List<string> names, TS3UserEventType type)
        {
            var verb = type == TS3UserEventType.Joined ? "joined" : "left";
            if (names == null || names.Count == 0)
            {
                return string.Empty;
            }

            if (names.Count == 1)
            {
                return $"{names[0]} {verb}";
            }

            if (names.Count == 2)
            {
                return $"{names[0]} & {names[1]} {verb}";
            }

            if (names.Count == 3)
            {
                return $"{names[0]}, {names[1]} & {names[2]} {verb}";
            }

            return $"{names[0]}, {names[1]} and {names.Count - 2} others {verb}";
        }

        public void End(PluginManager pluginManager)
        {
            Interlocked.Exchange(ref _isEnding, 1);
            lock (_alertLock)
            {
                _settingsLock?.Dispose();
                _alertTimerCts?.Cancel();
                _alertTimerCts?.Dispose();
                _alertTimerCts = null;
                _currentBatchNames.Clear();
                _currentBatchType = null;
                _isUserAlertActive = false;
                _lastUserAlertText = string.Empty;
                _lastUserAlertType = string.Empty;
                _lastUserAlertName = string.Empty;
                _lastJoinEventTime = DateTime.MinValue;
                _lastLeaveEventTime = DateTime.MinValue;
            }
            _ts3Service.StateChanged -= ServiceTelemetryChanged;
            _ts3Service.TelemetryChanged -= ServiceTelemetryChanged;
            StopService();
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            return new TS3SettingsControl(Settings, _ts3Service, ApplySettings);
        }

        private async void ApplySettings(TS3PluginSettings settings)
        {
            await _settingsLock.WaitAsync();
            try
            {
                if (Volatile.Read(ref _isEnding) != 0)
                {
                    return;
                }

                settings.Validate();
                Settings = settings;
                this.SaveCommonSettings("TS3Settings", Settings);

                if (_ts3Service == null)
                {
                    return;
                }

                await _ts3Service.StopAsync();
                if (Volatile.Read(ref _isEnding) == 0)
                {
                    StartService();
                }
            }
            catch (Exception ex)
            {
                TS3Log.Error("Failed to apply TeamSpeak settings.", ex);
            }
            finally
            {
                _settingsLock.Release();
            }
        }

        private void StartService()
        {
            Settings.ParseEndpoint(out var host, out var port);
            _serviceTask = _ts3Service.StartAsync(host, port, Settings.ApiKey);
            _ = ObserveServiceTaskAsync(_serviceTask);
        }

        private void ServiceTelemetryChanged(object sender, EventArgs e)
        {
            RefreshTelemetrySnapshot();
        }

        private void RefreshTelemetrySnapshot()
        {
            var service = _ts3Service;
            if (service == null)
            {
                return;
            }

            string alertText;
            string alertType;
            string alertName;
            bool alertActive;
            lock (_alertLock)
            {
                alertText = _lastUserAlertText;
                alertType = _lastUserAlertType;
                alertName = _lastUserAlertName;
                alertActive = _isUserAlertActive;
            }

            var users = service.Users.Values.ToList();
            var channelUsers = users
                .Select(user => user.Nickname ?? string.Empty)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
            var activeSpeakers = users
                .Where(user => user.IsTalking && !user.IsReceivedWhisper)
                .Select(user => Microphone + (user.Nickname ?? string.Empty))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
            var activeWhispers = users
                .Where(user => user.IsTalking && user.IsReceivedWhisper)
                .Select(user => Microphone + (user.Nickname ?? string.Empty))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
            var channelName = service.Current.MyChannelName ?? string.Empty;
            if (users.Count > 0)
            {
                channelName += $" ({users.Count} clients)";
            }

            var snapshot = new TS3TelemetrySnapshot(
                service.Current.ClientQueryEndpoint ?? string.Empty,
                service.Current.ClientQueryConnected,
                service.Current.ClientQueryAuthenticated,
                service.Current.VirtualServer ?? string.Empty,
                channelName,
                string.Join("\n", channelUsers),
                string.Join("\n", activeSpeakers),
                string.Join("\n", activeWhispers),
                alertActive,
                alertText,
                alertType,
                alertName);
            Volatile.Write(ref _telemetrySnapshot, snapshot);
        }

        private async Task ObserveServiceTaskAsync(Task serviceTask)
        {
            try
            {
                await serviceTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                TS3Log.Error("TeamSpeak service stopped unexpectedly.", ex);
            }
        }

        private void StopService()
        {
            if (_ts3Service == null)
            {
                return;
            }
            try
            {
                _ts3Service.Dispose();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                TS3Log.Error("Failed to stop the TeamSpeak service.", ex);
            }
            finally
            {
                _serviceTask = null;
            }
        }


    }
}