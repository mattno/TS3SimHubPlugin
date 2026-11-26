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
        public TS3PluginSettings Settings;
        public PluginManager PluginManager { get; set; }

        private TS3ClientService _ts3Service;
        private Task _serviceTask;
        private readonly TS3TelemetrySnapshotCache _telemetryCache = new TS3TelemetrySnapshotCache();

        private readonly object _alertLock = new object();
        private string _lastUserAlertText = string.Empty;
        private string _lastUserAlertType = string.Empty;
        private string _lastUserAlertName = string.Empty;
        private bool _isUserAlertActive = false;
        private CancellationTokenSource _alertTimerCts;

        private readonly List<string> _currentBatchNames = new List<string>();
        private TS3UserEventType? _currentBatchType = null;
        private DateTime _lastJoinEventTime = DateTime.MinValue;
        private DateTime _lastLeaveEventTime = DateTime.MinValue;

        public void Init(PluginManager pluginManager)
        {
            PluginManager = pluginManager;
            Settings = this.ReadCommonSettings("TS3Settings", () => new TS3PluginSettings());

            _ts3Service = new TS3ClientService();
            _ts3Service.UserEvent += HandleUserEvent;
            _ts3Service.TelemetryChanged += ServiceTelemetryChanged;

            // Register connection, channel, talk, user, and alert properties.
            this.AttachDelegate("ClientQueryEndpoint", () => _telemetryCache.Current.ClientQueryEndpoint);
            this.AttachDelegate("ClientQueryConnected", () => _telemetryCache.Current.ClientQueryConnected);
            this.AttachDelegate("ClientQueryAuthenticated", () => _telemetryCache.Current.ClientQueryAuthenticated);
            this.AttachDelegate("VirtualServer", () => _telemetryCache.Current.VirtualServer);
            this.AttachDelegate("ChannelName", () => _telemetryCache.Current.ChannelName);
            this.AttachDelegate("ChannelUsers", () => _telemetryCache.Current.ChannelUsers);
            this.AttachDelegate("ActiveSpeakers", () => _telemetryCache.Current.ActiveSpeakers);
            this.AttachDelegate("ActiveWhispers", () => _telemetryCache.Current.ActiveWhispers);
            this.AttachDelegate("IsUserAlertActive", () => _isUserAlertActive);
            this.AttachDelegate("LastUserAlertText", () => _lastUserAlertText);
            this.AttachDelegate("LastUserAlertType", () => _lastUserAlertType);
            this.AttachDelegate("LastUserAlertName", () => _lastUserAlertName);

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
                    }
                }, TaskScheduler.Default);
            }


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
            lock (_alertLock)
            {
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
            _ts3Service.TelemetryChanged -= ServiceTelemetryChanged;
            StopService();
            _telemetryCache.Reset();
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            return new TS3SettingsControl(Settings, _ts3Service, ApplySettings);
        }

        private async void ApplySettings(TS3PluginSettings settings)
        {
            try
            {
                settings.Validate();
                Settings = settings;
                this.SaveCommonSettings("TS3Settings", Settings);

                if (_ts3Service == null)
                {
                    return;
                }

                await _ts3Service.StopAsync();
                StartService();
            }
            catch (Exception ex)
            {
                TS3Log.Error("Failed to apply TeamSpeak settings.", ex);
            }
        }

        private void StartService()
        {
            Settings.ParseEndpoint(out var host, out var port);
            _serviceTask = _ts3Service.StartAsync(host, port, Settings.ApiKey);
            _ = ObserveServiceTaskAsync(_serviceTask);
        }

        private void ServiceTelemetryChanged(object sender, TelemetryChangedEventArgs e)
        {
            RefreshTelemetrySnapshot(e.Changes);
        }


        private void RefreshTelemetrySnapshot(TelemetryChangeType changes)
        {
            var service = _ts3Service;
            if (service == null)
            {
                return;
            }

            _telemetryCache.Refresh(service.Current, service.Users, changes);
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