using System;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    public sealed class TS3PluginSettings
    {
        public string Host { get; set; } = "127.0.0.1";

        public int Port { get; set; } = 25639;

        public string ApiKey { get; set; } = string.Empty;

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(Host))
            {
                throw new System.InvalidOperationException("The TeamSpeak host is required.");
            }

            if (Port < 1 || Port > 65535)
            {
                throw new System.InvalidOperationException("The TeamSpeak port must be between 1 and 65535.");
            }

            if (string.IsNullOrWhiteSpace(ApiKey))
            {
                throw new System.InvalidOperationException("The TeamSpeak API key is required.");
            }
        }
    }
}