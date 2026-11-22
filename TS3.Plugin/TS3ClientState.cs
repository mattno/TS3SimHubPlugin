using System;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public sealed class TS3ClientState
    {
        private readonly object _sync = new object();
        private string _clientQueryHost = string.Empty;
        private bool _connected;
        private bool _retrying;
        private int _schandlerId;
        private bool _clientQueryAuthenticated;
        private string _virtualServer;
        private int _myClientId;
        private int _myChannelId;
        private string _myChannelName;

        public event System.EventHandler StateChanged;

        public string ClientQueryEndpoint
        {
            get { lock (_sync) return _clientQueryHost; }
            internal set
            {
                if (SetValue(ref _clientQueryHost, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        public bool ClientQueryConnected
        {
            get { lock (_sync) return _connected; }
            internal set
            {
                if (SetValue(ref _connected, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        internal bool Retrying
        {
            get { lock (_sync) return _retrying; }
            set
            {
                if (SetValue(ref _retrying, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        public int SchandlerId
        {
            get { lock (_sync) return _schandlerId; }
            internal set
            {
                if (SetValue(ref _schandlerId, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        public bool ClientQueryAuthenticated
        {
            get { lock (_sync) return _clientQueryAuthenticated; }
            internal set
            {
                if (SetValue(ref _clientQueryAuthenticated, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        public string VirtualServer
        {
            get { lock (_sync) return _virtualServer; }
            internal set
            {
                if (SetValue(ref _virtualServer, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        public int MyClientId
        {
            get { lock (_sync) return _myClientId; }
            internal set
            {
                if (SetValue(ref _myClientId, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        public int MyChannelId
        {
            get { lock (_sync) return _myChannelId; }
            internal set
            {
                if (SetValue(ref _myChannelId, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        public string MyChannelName
        {
            get { lock (_sync) return _myChannelName; }
            internal set
            {
                if (SetValue(ref _myChannelName, value)) StateChanged?.Invoke(this, System.EventArgs.Empty);
            }
        }

        private bool SetValue<T>(ref T field, T value)
        {
            lock (_sync)
            {
                if (Equals(field, value))
                {
                    return false;
                }

                field = value;
                return true;
            }
        }

        public TS3ClientState()
        {
            Disconnect();
        }

        internal void Disconnect()
        {
            ClientQueryConnected = false;
            ClientQueryAuthenticated = false;
            SchandlerId = -1;
            DisconnectFromServer();
        }

        internal void DisconnectFromServer()
        {
            DisconnectFromChannel();
            VirtualServer = string.Empty;
            MyClientId = -1;
        }

        /// <summary>
        ///    Disconnected from any channel
        /// </summary>
        /// <returns></returns>
        internal void DisconnectFromChannel()
        {
            MyChannelId = -1;
            MyChannelName = string.Empty;
        }
    }

}