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
    public class TS3SimHubPlugin : IPlugin, IWPFSettings
    {
        public TS3PluginSettings Settings;
        public PluginManager PluginManager { get; set; }

        private TS3ClientService _ts3Service;


        public void Init(PluginManager pluginManager)
        {
            PluginManager = pluginManager;
            Settings = this.ReadCommonSettings("TS3Settings", () => new TS3PluginSettings());

            _ts3Service = new TS3ClientService();

            // Register connection & channel properties

            this.AttachDelegate("Host", () => _ts3Service?.Current.Host ?? string.Empty);
            this.AttachDelegate("Connected", () => _ts3Service?.Current.Connected ?? false);
            this.AttachDelegate("Authenticated", () => _ts3Service?.Current.Authenticated ?? false);
            this.AttachDelegate("ServerName", () => _ts3Service?.Current.ServerName ?? string.Empty);
            this.AttachDelegate("ChannelName", () => (_ts3Service?.Current.MyChannelName ?? string.Empty) + (_ts3Service?.Users.Count() > 0 ? " (" + _ts3Service?.Users.Count() + " clients)" : ""));

            // Register talk & user properties
            this.AttachDelegate("ChannelUsers", () => string.Join("\n", _ts3Service?.Users.Values.Select(u => u.Nickname) ?? Enumerable.Empty<string>()));
            this.AttachDelegate("ActiveSpeakers", () => string.Join("\n", _ts3Service?.Users.Values.Where(u => u.IsTalking
                && !u.IsReceivedWhisper).Select(u => u.Nickname) ?? Enumerable.Empty<string>()));
            this.AttachDelegate("ActiveWhispers", () => string.Join("\n", _ts3Service?.Users.Values.Where(u => u.IsTalking
                && u.IsReceivedWhisper).Select(u => u.Nickname) ?? Enumerable.Empty<string>()));

            // Register SimHub Events for triggers/alerts
            this.AddEvent("OnConnected"); // Triggered when the plugin connects to the TeamSpeak server
            this.AddEvent("OnDisconnected"); // Triggered when the plugin disconnects from the TeamSpeak server
            this.AddEvent("OnChannelJoined"); // Triggered when the user joins a channel
            this.AddEvent("OnChannelLeft"); // Triggered when the user leaves a channel
            this.AddEvent("OnChannelChanged"); // Triggered when the user switches channels

            _ = _ts3Service.StartAsync(Settings.Host, Settings.Port, Settings.ApiKey);
        }


        public void End(PluginManager pluginManager)
        {
            _ts3Service?.Dispose();
        }

        public System.Windows.Controls.Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            return new TS3SettingsControl(Settings, _ts3Service, ApplySettings);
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