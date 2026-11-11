namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public class T3Channel
    {
        public int ChannelId { get; set; } = -1;
        public string ChannelName { get; set; } = string.Empty;
    }

    public class TS3User
    {
        public int ChannelId { get; set; } = -1;
        public int ClientId { get; set; } = -1;
        public string Nickname { get; set; } = string.Empty;
        public bool IsTalking { get; set; } = false;
        public bool IsMyself { get; set; } = false;
    }

}

