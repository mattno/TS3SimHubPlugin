using GameReaderCommon;
using mattno.plugins.ts3.TeamSpeakIntegration;
using SimHub.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    [PluginName("TeamSpeak 3")]
    [PluginDescription("TeamSpeak 3 ClientQuery Integration")]
    [PluginAuthor("mattno (c) 2026")]
    public class TS3SimHubPlugin : IPlugin, IDataPlugin, IWPFSettings
    {
        public TS3PluginSettings Settings;
        public PluginManager PluginManager { get; set; }

        private TS3ClientService _ts3Service;

        // Exposed state properties
        private bool _connected;
        private bool _isInChannel;
        private int _channelId = 0;
        private int _channelUserCount = 0;
        private string _channelUsersRaw = "";
        private string _connectionStatus = "Disconnected";
        private string _activeSpeakersRaw = string.Empty;
        private bool _amITalking;

        // State change tracking
        private bool _lastConnected;
        private int _lastChannelId = -1;

        public void Init(PluginManager pluginManager)
        {
            PluginManager = pluginManager;
            Settings = this.ReadCommonSettings("TS3Settings", () => new TS3PluginSettings());

            _ts3Service = new TS3ClientService();

            // Register connection & channel properties

            this.AttachDelegate("Connected", () => _ts3Service?.IsConnected ?? false);
            this.AttachDelegate("ConnectionStatus", () => _connectionStatus);
            this.AttachDelegate("IsInChannel", () => _ts3Service?.IsInChannel ?? false);
            this.AttachDelegate("MyClientId", () => _ts3Service?.MyClientId ?? -1);
            this.AttachDelegate("ChannelId", () => _ts3Service?.MyChannelId ?? -1);
            this.AttachDelegate("ChannelName", () => _ts3Service?.CurrentChannelName ?? string.Empty);

            // Register talk & user properties
            this.AttachDelegate("ChannelUserCount", () => _channelUserCount);
            this.AttachDelegate("ChannelUsers", () => _channelUsersRaw);
            this.AttachDelegate("ActiveSpeakers", () => _activeSpeakersRaw);
            this.AttachDelegate("AmITalking", () => _amITalking);

  
            // Register SimHub Events for triggers/alerts
            this.AddEvent("OnConnected"); // Triggered when the plugin connects to the TeamSpeak server
            this.AddEvent("OnDisconnected"); // Triggered when the plugin disconnects from the TeamSpeak server
            this.AddEvent("OnChannelJoined"); // Triggered when the user joins a channel
            this.AddEvent("OnChannelLeft"); // Triggered when the user leaves a channel
            this.AddEvent("OnChannelChanged"); // Triggered when the user switches channels


            _ = _ts3Service.StartAsync(Settings.Host, Settings.Port, Settings.ApiKey);
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            UpdateState();
        }

        private void UpdateState()
        {
            _connected = _ts3Service.IsConnected;
            _isInChannel = _ts3Service.IsInChannel;
            _channelId = _ts3Service.MyChannelId;
            _connectionStatus = !_connected ? "Disconnected" : !_isInChannel ? "Not in a channel" : "Connected";

            if (_connected != _lastConnected)
            {
                this.TriggerEvent(_connected ? "OnConnected" : "OnDisconnected");
                _lastConnected = _connected;
            }

            if (_channelId != _lastChannelId)
            {
                if (_lastChannelId > 0) this.TriggerEvent("OnChannelLeft");
                if (_channelId > 0) this.TriggerEvent("OnChannelJoined");
                if (_lastChannelId > 0 && _channelId > 0) this.TriggerEvent("OnChannelChanged");
                _lastChannelId = _channelId;
            }

            var users = _ts3Service.Users.Values.Where(u => u.ChannelId == _channelId && !string.IsNullOrEmpty(u.Nickname)).ToList();
            _channelUserCount = _isInChannel ? users.Count : 0;
            _channelUsersRaw = !_connected ? "Disconnected" : !_isInChannel ? "Not in a channel" : string.Join(", ", users.Select(u => u.Nickname));
            _activeSpeakersRaw = string.Join(", ", users.Where(u => u.IsTalking).Select(u => u.Nickname));
            _amITalking = users.Any(u => u.ClientId == _ts3Service.MyClientId && u.IsTalking);
        }

        public void End(PluginManager pluginManager)
        {
            _ts3Service?.Dispose();
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            return new TS3SettingsControl(Settings, ApplySettings);
        }

        private void ApplySettings(TS3PluginSettings settings)
        {
            Settings = settings;
            this.SaveCommonSettings("TS3Settings", Settings);
            _ts3Service?.Stop();
            _ = _ts3Service?.StartAsync(Settings.Host, Settings.Port, Settings.ApiKey);
        }


    }
}