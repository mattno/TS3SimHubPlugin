namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    internal sealed class TS3TelemetrySnapshot
    {
        public TS3TelemetrySnapshot(
            string clientQueryEndpoint,
            bool clientQueryConnected,
            bool clientQueryAuthenticated,
            string virtualServer,
            string channelName,
            string channelUsers,
            string activeSpeakers,
            string activeWhispers,
            bool isUserAlertActive,
            string lastUserAlertText,
            string lastUserAlertType,
            string lastUserAlertName)
        {
            ClientQueryEndpoint = clientQueryEndpoint;
            ClientQueryConnected = clientQueryConnected;
            ClientQueryAuthenticated = clientQueryAuthenticated;
            VirtualServer = virtualServer;
            ChannelName = channelName;
            ChannelUsers = channelUsers;
            ActiveSpeakers = activeSpeakers;
            ActiveWhispers = activeWhispers;
            IsUserAlertActive = isUserAlertActive;
            LastUserAlertText = lastUserAlertText;
            LastUserAlertType = lastUserAlertType;
            LastUserAlertName = lastUserAlertName;
        }

        public string ClientQueryEndpoint { get; }
        public bool ClientQueryConnected { get; }
        public bool ClientQueryAuthenticated { get; }
        public string VirtualServer { get; }
        public string ChannelName { get; }
        public string ChannelUsers { get; }
        public string ActiveSpeakers { get; }
        public string ActiveWhispers { get; }
        public bool IsUserAlertActive { get; }
        public string LastUserAlertText { get; }
        public string LastUserAlertType { get; }
        public string LastUserAlertName { get; }
    }
}
