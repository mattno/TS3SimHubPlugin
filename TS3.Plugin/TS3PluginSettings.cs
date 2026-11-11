using System;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    public class TS3PluginSettings
    {
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 25639;
        public string ApiKey { get; set; } = ""; // Set your ClientQuery API Key here
    }
}