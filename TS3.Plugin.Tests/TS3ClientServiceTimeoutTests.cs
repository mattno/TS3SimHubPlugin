using Microsoft.VisualStudio.TestTools.UnitTesting;
using mattno.plugins.ts3.TeamSpeakIntegration;
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace TS3.Plugin.Tests
{
    [TestClass]
    public class TS3ClientServiceTimeoutTests
    {
        private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [TestMethod]
        public async Task CommandTimeout_ClosesSessionAndUnblocksReadLoop()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();

            try
            {
                var endpoint = (IPEndPoint)listener.LocalEndpoint;
                using (var client = new TcpClient())
                using (var server = await AcceptClientAsync(listener, client, endpoint.Port))
                using (var service = new TS3ClientService())
                using (var sessionCts = new CancellationTokenSource())
                {
                    PrepareSession(service, client);
                    typeof(TS3ClientService)
                        .GetField("_activeSessionCts", PrivateInstance)
                        .SetValue(service, sessionCts);

                    var readLoop = (Task)Invoke(
                        service,
                        "ReadLoopAsync",
                        GetSession(service),
                        sessionCts.Token,
                        sessionCts);

                    var result = await ExecuteCommandAsync(service, "version", sessionCts.Token, 50);

                    Assert.IsFalse(result.Success);
                    Assert.AreEqual(-1, result.ErrorId);

                    var completed = await Task.WhenAny(readLoop, Task.Delay(TimeSpan.FromSeconds(2)));
                    Assert.AreSame(readLoop, completed, "The read loop did not stop after the command timeout.");
                    await readLoop;
                }
            }
            finally
            {
                listener.Stop();
            }
        }

        private static async Task<TcpClient> AcceptClientAsync(TcpListener listener, TcpClient client, int port)
        {
            var connectTask = client.ConnectAsync(IPAddress.Loopback, port);
            var server = await listener.AcceptTcpClientAsync();
            await connectTask;
            return server;
        }

        private static void PrepareSession(TS3ClientService service, TcpClient client)
        {
            var sessionType = typeof(TS3ClientService).Assembly.GetType(
                "mattno.plugins.ts3.TeamSpeakIntegration.TS3ConnectionSession");
            var session = Activator.CreateInstance(sessionType, true);
            var stream = client.GetStream();
            sessionType.GetProperty("Client").SetValue(session, client, null);
            sessionType.GetProperty("Reader").SetValue(session, new StreamReader(stream), null);
            sessionType.GetProperty("Writer").SetValue(
                session,
                new StreamWriter(stream) { AutoFlush = true, NewLine = "\n" },
                null);
            typeof(TS3ClientService).GetField("_session", PrivateInstance).SetValue(service, session);
        }

        private static object GetSession(TS3ClientService service)
        {
            return typeof(TS3ClientService).GetField("_session", PrivateInstance).GetValue(service);
        }

        private static async Task<TS3CommandResult> ExecuteCommandAsync(
            TS3ClientService service,
            string command,
            CancellationToken token,
            int timeoutMs)
        {
            var task = (Task)Invoke(service, "ExecuteCommandAsync", command, token, "error ", timeoutMs);
            await task;
            return (TS3CommandResult)task.GetType().GetProperty("Result").GetValue(task, null);
        }

        private static object Invoke(object instance, string method, params object[] args)
        {
            return instance.GetType().GetMethod(method, PrivateInstance).Invoke(instance, args);
        }
    }
}
