namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public class TS3User
    {
        private readonly object _sync = new object();
        private int _clientId = -1;
        private string _nickname = string.Empty;
        private bool _isTalking;
        private bool _isReceivedWhisper;
        private bool _isMyself;

        public int ClientId
        {
            get { lock (_sync) return _clientId; }
            set { lock (_sync) _clientId = value; }
        }

        public string Nickname
        {
            get { lock (_sync) return _nickname; }
            set { lock (_sync) _nickname = value; }
        }

        public bool IsTalking
        {
            get { lock (_sync) return _isTalking; }
            set { lock (_sync) _isTalking = value; }
        }

        public bool IsReceivedWhisper
        {
            get { lock (_sync) return _isReceivedWhisper; }
            set { lock (_sync) _isReceivedWhisper = value; }
        }

        public bool IsMyself
        {
            get { lock (_sync) return _isMyself; }
            set { lock (_sync) _isMyself = value; }
        }
    }


}