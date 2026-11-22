using System;
using System.IO;
using System.Net.Sockets;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    internal sealed class TS3ConnectionSession : IDisposable
    {
        public readonly AsyncQueue<TS3CommandResult> CommandReplies = new AsyncQueue<TS3CommandResult>();
        public readonly AsyncQueue<TS3NotificationResult> Notifications = new AsyncQueue<TS3NotificationResult>();

        public TcpClient Client { get; set; }
        public StreamReader Reader { get; set; }
        public StreamWriter Writer { get; set; }
        public TS3Command CurrentCommand { get; set; }

        public void Dispose()
        {
            var client = Client;
            Client = null;
            try { client?.Close(); } catch { }

            var reader = Reader;
            Reader = null;
            try { reader?.Dispose(); } catch { }

            var writer = Writer;
            Writer = null;
            try { writer?.Dispose(); } catch { }

            CommandReplies.Clear();
            Notifications.Clear();
            CurrentCommand = null;
        }
    }
}
