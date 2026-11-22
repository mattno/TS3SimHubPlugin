using System;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    public sealed class TS3PluginSettings
    {
        public string ClientQueryEndpoint { get; set; } = "127.0.0.1:25639";

        public string ApiKey { get; set; } = string.Empty;

        public void Validate()
        {
            ParseEndpoint(out _, out _);

            if (string.IsNullOrWhiteSpace(ApiKey))
            {
                throw new System.InvalidOperationException("The TeamSpeak API key is required.");
            }
        }

        public void ParseEndpoint(out string host, out int port)
        {
            var value = ClientQueryEndpoint?.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new System.InvalidOperationException("The ClientQuery host and port are required.");
            }

            string portText;
            if (value[0] == '[')
            {
                var closingBracket = value.IndexOf(']');
                if (closingBracket <= 1 || closingBracket + 1 >= value.Length || value[closingBracket + 1] != ':')
                {
                    throw new System.InvalidOperationException("The ClientQuery host must use the format host:port.");
                }

                host = value.Substring(1, closingBracket - 1);
                portText = value.Substring(closingBracket + 2);
            }
            else
            {
                var separator = value.LastIndexOf(':');
                if (separator <= 0 || separator == value.Length - 1 || value.IndexOf(':') != separator)
                {
                    throw new System.InvalidOperationException("The ClientQuery host must use the format host:port.");
                }

                host = value.Substring(0, separator);
                portText = value.Substring(separator + 1);
            }

            if (!int.TryParse(portText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out port) ||
                port < 1 || port > 65535)
            {
                throw new System.InvalidOperationException("The ClientQuery port must be between 1 and 65535.");
            }
        }
    }
}