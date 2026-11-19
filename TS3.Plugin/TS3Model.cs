namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public class TS3User
    {
        public int ClientId { get; set; } = -1;
        public string Nickname { get; set; } = string.Empty;
        public bool IsTalking { get; set; } = false;
        public bool IsReceivedWhisper { get; set; } = false;
        public bool IsMyself { get; set; } = false;
    }

}

