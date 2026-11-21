namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public sealed class TS3ClientState
    {
        private readonly object _sync = new object();
        private string _host = string.Empty;
        private bool _connected;
        private bool _retrying;
        private int _schandlerId;
        private bool _authenticated;
        private string _serverName;
        private int _myClientId;
        private int _myChannelId;
        private string _myChannelName;

        public string Host
        {
            get { lock (_sync) return _host; }
            internal set { lock (_sync) _host = value; }
        }

        public bool Connected
        {
            get { lock (_sync) return _connected; }
            internal set { lock (_sync) _connected = value; }
        }

        internal bool Retrying
        {
            get { lock (_sync) return _retrying; }
            set { lock (_sync) _retrying = value; }
        }

        public int SchandlerId
        {
            get { lock (_sync) return _schandlerId; }
            internal set { lock (_sync) _schandlerId = value; }
        }

        public bool Authenticated
        {
            get { lock (_sync) return _authenticated; }
            internal set { lock (_sync) _authenticated = value; }
        }

        public string ServerName
        {
            get { lock (_sync) return _serverName; }
            internal set { lock (_sync) _serverName = value; }
        }

        public int MyClientId
        {
            get { lock (_sync) return _myClientId; }
            internal set { lock (_sync) _myClientId = value; }
        }

        public int MyChannelId
        {
            get { lock (_sync) return _myChannelId; }
            internal set { lock (_sync) _myChannelId = value; }
        }

        public string MyChannelName
        {
            get { lock (_sync) return _myChannelName; }
            internal set { lock (_sync) _myChannelName = value; }
        }

        public TS3ClientState()
        {
            Disconnect();
        }

        internal void Disconnect()
        {
            Connected = false;
            Authenticated = false;
            SchandlerId = -1;
            DisconnectFromServer();
        }

        internal void DisconnectFromServer()
        {
            DisconnectFromChannel();
            ServerName = string.Empty;
        }

        /// <summary>
        ///    Disconnected from any channel
        /// </summary>
        /// <returns></returns>
        internal void DisconnectFromChannel()
        {
            MyClientId = -1;
            MyChannelId = -1;
            MyChannelName = string.Empty;
        }
    }

}