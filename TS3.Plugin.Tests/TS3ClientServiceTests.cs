using mattno.plugins.ts3.TeamSpeakIntegration;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace TS3.Plugin.Tests
{
    [TestClass]
    public class TS3ClientServiceTests
    {
        private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [TestMethod]
        public void Constructor_InitializesEmptyUsersAndDisconnectedState()
        {
            using (var service = new TS3ClientService())
            {
                Assert.AreEqual(0, service.Users.Count);
                var state = Current(service);
                Assert.IsFalse((bool)Property(state, "ClientQueryConnected"));
                Assert.AreEqual(-1, (int)Property(state, "MyChannelId"));
                Assert.AreEqual(string.Empty, Property(state, "ClientQueryEndpoint"));
            }
        }

        [TestMethod]
        public async Task ClientEnterNotification_WithoutNickname_PreservesExistingNickname()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyChannelId", 10);
                service.Users[4] = new TS3User { ClientId = 4, Nickname = "Alice" };

                await InvokeTask(service, "HandleClientEnterViewAsync",
                    new TS3NotificationResult("notifycliententerview clid=4 ctid=10"), CancellationToken.None);

                Assert.AreEqual("Alice", service.Users[4].Nickname);
            }
        }

        [TestMethod]
        public async Task ExecuteCommand_TimeoutCancelsActiveSession()
        {
            using (var service = new TS3ClientService())
            using (var output = new MemoryStream())
            using (var sessionCts = new CancellationTokenSource())
            {
                PrepareSession(service, null, output);
                typeof(TS3ClientService).GetField("_activeSessionCts", PrivateInstance).SetValue(service, sessionCts);

                var result = (TS3CommandResult)await InvokeTaskResult(
                    service,
                    "ExecuteCommandAsync",
                    "version",
                    CancellationToken.None,
                    "error ",
                    20);

                Assert.IsFalse(result.Success);
                Assert.IsTrue(sessionCts.IsCancellationRequested);
            }
        }

        [TestMethod]
        public async Task ChannelRefresh_UpdatesExistingUserFields()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyClientId", 21);
                SetState(service, "MyChannelId", 10);
                service.Users[22] = new TS3User
                {
                    ClientId = 22,
                    Nickname = "Old name",
                    IsTalking = true,
                    IsMyself = true
                };

                var session = PrepareSession(service);
                Queue(session, "CommandReplies").Push(SuccessReply("channel_name=Lobby"));
                Queue(session, "CommandReplies").Push(SuccessReply("clid=21 cid=10 client_nickname=Me client_flag_talking=0|clid=22 cid=10 client_nickname=New\\sname client_flag_talking=0"));

                await InvokeTask(service, "RefreshChannelAndUsersAsync", CancellationToken.None);

                Assert.AreEqual("New name", service.Users[22].Nickname);
                Assert.IsFalse(service.Users[22].IsTalking);
                Assert.IsFalse(service.Users[22].IsMyself);
            }
        }

        [TestMethod]
        public async Task SetupNotifications_RegistersEveryKnownNotification()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "SchandlerId", 12);
                var session = PrepareSession(service);
                for (var i = 0; i < 6; i++)
                {
                    Queue(session, "CommandReplies").Push(SuccessReply());
                }

                await InvokeTask(service, "SetupNotificationsAsync", CancellationToken.None);
                Assert.AreEqual(0, Queue(session, "CommandReplies").Count);
            }
        }

        [TestMethod]
        public async Task StateSync_UpdatesIdentityChannelAndUsers()
        {
            using (var service = new TS3ClientService())
            {
                var session = PrepareSession(service);
                var server = SuccessReply("virtualserver_name=Test virtualserver_port=9987");
                var identity = SuccessReply("clid=21 cid=10");
                var channel = SuccessReply("channel_name=Lobby");
                var clients = SuccessReply("clid=21 cid=10 client_nickname=Me|clid=22 cid=10 client_nickname=Other");
                Queue(session, "CommandReplies").Push(server);
                Queue(session, "CommandReplies").Push(identity);
                Queue(session, "CommandReplies").Push(channel);
                Queue(session, "CommandReplies").Push(clients);

                await InvokeTask(service, "SyncCurrentStateAsync", CancellationToken.None);
                Assert.AreEqual(21, Property(Current(service), "MyClientId"));
                Assert.AreEqual("Lobby", Property(Current(service), "MyChannelName"));
                Assert.AreEqual(2, service.Users.Count);
                Assert.IsTrue(service.Users[21].IsMyself);
            }
        }

        [TestMethod]
        public async Task KeepAlive_StopsImmediatelyWhenCanceled()
        {
            using (var service = new TS3ClientService())
            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                await InvokeTask(service, "KeepAliveReadLoopAsync", cancellation.Token);
            }
        }

        [TestMethod]
        public async Task StopAsync_CanBeCalledBeforeStart()
        {
            using (var service = new TS3ClientService())
            {
                await service.StopAsync();
                Assert.AreEqual(0, service.Users.Count);
            }
        }

        [TestMethod]
        public void Dispose_ClearsUsersAndResetsState()
        {
            var service = new TS3ClientService();
            service.Users[7] = new TS3User { ClientId = 7 };
                SetState(service, "ClientQueryConnected", true);
            service.Dispose();
            Assert.AreEqual(0, service.Users.Count);
                Assert.IsFalse((bool)Property(Current(service), "ClientQueryConnected"));
        }

        [TestMethod]
        public void RetryDelay_IsWithinJitterAndMaximumBounds()
        {
            using (var service = new TS3ClientService())
            {
                var delay = (TimeSpan)Invoke(service, "GetDelayWithJitter", TimeSpan.FromSeconds(2));
                Assert.IsTrue(delay >= TimeSpan.FromSeconds(2));
                Assert.IsTrue(delay <= TimeSpan.FromSeconds(3));

                delay = (TimeSpan)Invoke(service, "GetDelayWithJitter", TimeSpan.FromSeconds(30));
                Assert.IsTrue(delay <= TimeSpan.FromSeconds(30));
            }
        }

        [TestMethod]
        public async Task ClientEnterAndLeftNotifications_UpdateUsersAndRaiseEvents()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyChannelId", 10);
                var events = new ConcurrentQueue<TS3UserEventArgs>();
                service.UserEvent += (sender, args) => events.Enqueue(args);

                await InvokeTask(service, "HandleClientEnterViewAsync",
                    new TS3NotificationResult("notifycliententerview clid=4 ctid=10 client_nickname=Alice"), CancellationToken.None);
                Assert.AreEqual("Alice", service.Users[4].Nickname);
                Assert.AreEqual(TS3UserEventType.Joined, events.TryDequeue(out var joined) ? joined.EventType : (TS3UserEventType)(-1));

                await InvokeTask(service, "HandleClientLeftViewAsync",
                    new TS3NotificationResult("notifyclientleftview clid=4"), CancellationToken.None);
                Assert.IsFalse(service.Users.ContainsKey(4));
                Assert.AreEqual(TS3UserEventType.Left, events.TryDequeue(out var left) ? left.EventType : (TS3UserEventType)(-1));
            }
        }

        [TestMethod]
        public async Task ClientMovedNotification_AddsAndRemovesUsers()
        {
            using (var service = new TS3ClientService())
            {
                var myClientId = 21;
                SetState(service, "MyClientId", myClientId);
                var myChannelId = 10;
                SetState(service, "MyChannelId", myChannelId);

                var events = new ConcurrentQueue<TS3UserEventArgs>();
                service.UserEvent += (sender, args) => events.Enqueue(args);

                // Simulate an already known user moving to the same channel (should not trigger an event)
                var bob = new TS3User { ClientId = 8, Nickname = "Bob" };
                service.Users[bob.ClientId] = bob;

                Assert.IsTrue(service.Users.ContainsKey(bob.ClientId), "User is already in registered.");
                await InvokeTask(service, "HandleClientMovedAsync",
                    new TS3NotificationResult($"notifyclientmoved clid={bob.ClientId} ctid={myChannelId}"), CancellationToken.None);
                Assert.IsTrue(events.Count == 0, "No events should be emitted when a user moves to the same channel.");
                Assert.IsTrue(service.Users.ContainsKey(bob.ClientId), "User should still be registered.");

                // Simulate an already known user moving out of my channel (should trigger a left event)

                Assert.IsTrue(service.Users.ContainsKey(bob.ClientId), "User should be registered.");
                await InvokeTask(service, "HandleClientMovedAsync",
                    new TS3NotificationResult($"notifyclientmoved clid={bob.ClientId} ctid={myChannelId + 1}"), CancellationToken.None);
                Assert.AreEqual(TS3UserEventType.Left, events.TryDequeue(out var bobLeft) ? bobLeft.EventType : (TS3UserEventType)(-1));
                Assert.IsFalse(service.Users.ContainsKey(bob.ClientId), "User should not be registered after leaving the channel.");

                // Simulate a new user moving into my channel (should trigger a joined event)
                var newUser = new TS3User { ClientId = 9, Nickname = "New user" };
                Assert.IsFalse(service.Users.ContainsKey(newUser.ClientId), "New user should not be registered yet.");       
                await InvokeTask(service, "HandleClientMovedAsync",
                    new TS3NotificationResult($"notifyclientmoved clid={newUser.ClientId} ctid={myChannelId} client_nickname=New\\suser"), CancellationToken.None);
                Assert.AreEqual(TS3UserEventType.Joined, events.TryDequeue(out var newUserJoined) ? newUserJoined.EventType : (TS3UserEventType)(-1));

                // Simulate a new user moving into my channel, but where no nicknamed is provided by the the event (should trigger a joined event)
                var newUserWithoutNickName = new TS3User { ClientId = 11, Nickname = null };
                Assert.IsFalse(service.Users.ContainsKey(newUserWithoutNickName.ClientId), "New user should not be registered yet.");


                var session = PrepareSession(service);
                Queue(session, "CommandReplies").Push(SuccessReply("client_nickname=Queried\\suser"));

                await InvokeTask(service, "HandleClientMovedAsync",
                    new TS3NotificationResult($"notifyclientmoved clid={newUserWithoutNickName.ClientId} ctid={myChannelId}"), CancellationToken.None);
                Assert.AreEqual(TS3UserEventType.Joined, events.TryDequeue(out var newUserWithoutNickNameJoined) ? newUserWithoutNickNameJoined.EventType : (TS3UserEventType)(-1));
                Assert.IsTrue(service.Users.ContainsKey(newUserWithoutNickName.ClientId), "New user should be added to the Users collection.");
                Assert.AreEqual("Queried user", service.Users[newUserWithoutNickName.ClientId].Nickname);
            }
        }

        [TestMethod]
        public async Task TalkStatusNotification_UpdatesTalkingFlags()
        {
            using (var service = new TS3ClientService())
            {
                service.Users[3] = new TS3User { ClientId = 3 };
                await InvokeTask(service, "HandleTalkStatusChangeAsync",
                    new TS3NotificationResult("notifytalkstatuschange clid=3 status=1 isreceivedwhisper=1"), CancellationToken.None);
                Assert.IsTrue(service.Users[3].IsTalking);
                Assert.IsTrue(service.Users[3].IsReceivedWhisper);
            }
        }

        [TestMethod]
        public async Task ConnectStatusNotification_DisconnectsAndClearsUsers()
        {
            using (var service = new TS3ClientService())
            {
                service.Users[3] = new TS3User { ClientId = 3 };
                SetState(service, "VirtualServer", "server:9987");
                await InvokeTask(service, "HandleConnectStatusChangeAsync",
                    new TS3NotificationResult("notifyconnectstatuschange status=disconnected"), CancellationToken.None);
                Assert.AreEqual(0, service.Users.Count);
                Assert.AreEqual(string.Empty, Property(Current(service), "VirtualServer"));
            }
        }

        [TestMethod]
        public async Task ReadLoop_QueuesNotificationsAndCommandReplies()
        {
            using (var service = new TS3ClientService())
            using (var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("notifyclientleftview clid=2\nerror id=0 msg=ok\n")))
            {
                var session = PrepareSession(service, input);
                session.GetType().GetProperty("CurrentCommand").SetValue(session, new TS3Command
                {
                    StopLine = "error "
                }, null);
                var sessionCts = new CancellationTokenSource();
                await InvokeTask(service, "ReadLoopAsync", session, sessionCts.Token, sessionCts);
                Assert.AreEqual(1, Queue(session, "Notifications").Count);
                Assert.AreEqual(1, Queue(session, "CommandReplies").Count);
            }
        }

        [TestMethod]
        public async Task ExecuteCommand_WritesCommandAndReturnsQueuedReply()
        {
            using (var service = new TS3ClientService())
            using (var output = new MemoryStream())
            {
                var session = PrepareSession(service, null, output);
                var reply = new TS3CommandResult { Command = "version" };
                Invoke(reply, "Done", "error id=0 msg=ok");
                Queue(session, "CommandReplies").Push(reply);

                var result = (TS3CommandResult)await InvokeTaskResult(service, "ExecuteCommandAsync", "version", CancellationToken.None, "error ", 5000);
                Assert.IsTrue(result.Success);
                Assert.AreEqual("version\n", System.Text.Encoding.UTF8.GetString(output.ToArray()));
            }
        }

        [TestMethod]
        public async Task ExecuteCommand_TimesOutWithFailureResult()
        {
            using (var service = new TS3ClientService())
            using (var output = new MemoryStream())
            {
                PrepareSession(service, null, output);
                var result = (TS3CommandResult)await InvokeTaskResult(service, "ExecuteCommandAsync", "version", CancellationToken.None, "error ", 20);
                Assert.IsFalse(result.Success);
                Assert.AreEqual(-1, result.ErrorId);
            }
        }

        [TestMethod]
        public async Task ReadNotificationsLoop_ProcessesRegisteredHandlers()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyChannelId", 10);
                var session = PrepareSession(service);
                Queue(session, "Notifications").Push(new TS3NotificationResult("notifycliententerview clid=5 ctid=10 client_nickname=Eve"));
                using (var cancellation = new CancellationTokenSource())
                {
                    var task = InvokeTask(service, "ReadNotificationsLoopAsync", cancellation.Token);
                    while (!service.Users.ContainsKey(5)) await Task.Delay(1);
                    cancellation.Cancel();
                    await task;
                }
                Assert.AreEqual("Eve", service.Users[5].Nickname);
            }
        }

        [TestMethod]
        public async Task ServerRefresh_StoresVirtualServer()
        {
            using (var service = new TS3ClientService())
            {
                var session = PrepareSession(service);
                var reply = new TS3CommandResult();
                reply.AddResultLine("virtualserver_name=Test virtualserver_port=9987");
                Invoke(reply, "Done", "error id=0 msg=ok");
                Queue(session, "CommandReplies").Push(reply);
                await InvokeTask(service, "RefreshServerInfoAsync", CancellationToken.None);
                Assert.AreEqual("Test:9987", Property(Current(service), "VirtualServer"));
            }
        }

        [TestMethod]
        public async Task ConnectStatusNotification_Disconnected_ReturnsAllWhenUsersPresentAndServerStateWhenEmpty()
        {
            using (var service = new TS3ClientService())
            {
                service.Users[3] = new TS3User { ClientId = 3, Nickname = "Alice", IsTalking = true };
                SetState(service, "VirtualServer", "server:9987");

                var withUsersChange = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleConnectStatusChangeAsync",
                    new TS3NotificationResult("notifyconnectstatuschange status=disconnected"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.All, withUsersChange);
                Assert.AreEqual(0, service.Users.Count);

                var withoutUsersChange = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleConnectStatusChangeAsync",
                    new TS3NotificationResult("notifyconnectstatuschange status=disconnected"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.ServerState, withoutUsersChange);
            }
        }

        [TestMethod]
        public async Task ConnectStatusNotification_ConnectionEstablished_SyncsStateAndReturnsAllTelemetryChanges()
        {
            using (var service = new TS3ClientService())
            {
                var session = PrepareSession(service);
                Queue(session, "CommandReplies").Push(SuccessReply("virtualserver_name=Test virtualserver_port=9987"));
                Queue(session, "CommandReplies").Push(SuccessReply("clid=21 cid=10"));
                Queue(session, "CommandReplies").Push(SuccessReply("channel_name=Lobby"));
                Queue(session, "CommandReplies").Push(SuccessReply("clid=21 cid=10 client_nickname=Me client_flag_talking=1"));

                var change = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleConnectStatusChangeAsync",
                    new TS3NotificationResult("notifyconnectstatuschange status=connection_established"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.All, change);
                Assert.AreEqual("Test:9987", Property(Current(service), "VirtualServer"));
                Assert.AreEqual("Lobby", Property(Current(service), "MyChannelName"));
                Assert.IsTrue(service.Users[21].IsTalking);
            }
        }

        [TestMethod]
        public async Task ClientMovedNotification_SelfMovedToNewChannel_RefreshesAndReturnsAllTelemetryChanges()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyClientId", 21);
                SetState(service, "MyChannelId", 10);
                service.Users[99] = new TS3User { ClientId = 99, Nickname = "OldSpeaker", IsTalking = true };

                var session = PrepareSession(service);
                Queue(session, "CommandReplies").Push(SuccessReply("channel_name=PitLane"));
                Queue(session, "CommandReplies").Push(SuccessReply("clid=21 cid=20 client_nickname=Me client_flag_talking=0|clid=30 cid=20 client_nickname=Bob client_flag_talking=1"));

                var change = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleClientMovedAsync",
                    new TS3NotificationResult("notifyclientmoved clid=21 ctid=20"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.All, change);
                Assert.AreEqual(20, Property(Current(service), "MyChannelId"));
                Assert.AreEqual("PitLane", Property(Current(service), "MyChannelName"));
                Assert.IsFalse(service.Users.ContainsKey(99));
                Assert.IsTrue(service.Users[30].IsTalking);
            }
        }

        [TestMethod]
        public async Task ClientMovedNotification_SelfMovedToZeroChannel_ClearsChannelNameAndUsers()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyClientId", 21);
                SetState(service, "MyChannelId", 10);
                SetState(service, "MyChannelName", "Lobby");
                service.Users[21] = new TS3User { ClientId = 21, Nickname = "Me", IsMyself = true };

                var change = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleClientMovedAsync",
                    new TS3NotificationResult("notifyclientmoved clid=21 ctid=0"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.All, change);
                Assert.AreEqual(0, Property(Current(service), "MyChannelId"));
                Assert.AreEqual(string.Empty, Property(Current(service), "MyChannelName"));
                Assert.AreEqual(0, service.Users.Count);
            }
        }

        [TestMethod]
        public async Task ClientMovedNotification_TalkingUserLeavesChannel_IncludesTalkStatusChange()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyClientId", 21);
                SetState(service, "MyChannelId", 10);
                service.Users[8] = new TS3User { ClientId = 8, Nickname = "Bob", IsTalking = true };

                var change = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleClientMovedAsync",
                    new TS3NotificationResult("notifyclientmoved clid=8 ctid=11"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.UserList | TelemetryChangeType.TalkStatus, change);
                Assert.IsFalse(service.Users.ContainsKey(8));
            }
        }

        [TestMethod]
        public async Task ClientMovedNotification_ExistingUserPopulatesNickname_ReturnsUserListChange()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyClientId", 21);
                SetState(service, "MyChannelId", 10);
                service.Users[8] = new TS3User { ClientId = 8, Nickname = string.Empty };

                var change = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleClientMovedAsync",
                    new TS3NotificationResult("notifyclientmoved clid=8 ctid=10 client_nickname=Bob"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.UserList, change);
                Assert.AreEqual("Bob", service.Users[8].Nickname);
            }
        }

        [TestMethod]
        public async Task ClientLeftViewNotification_TalkingUserLeaves_IncludesTalkStatusChange()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyClientId", 21);
                service.Users[4] = new TS3User { ClientId = 4, Nickname = "Alice", IsTalking = true };

                var change = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleClientLeftViewAsync",
                    new TS3NotificationResult("notifyclientleftview clid=4"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.UserList | TelemetryChangeType.TalkStatus, change);
                Assert.IsFalse(service.Users.ContainsKey(4));
            }
        }

        [TestMethod]
        public async Task ClientLeftViewNotification_SelfLeaves_ClearsChannelAndReturnsAllTelemetryChanges()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyClientId", 21);
                SetState(service, "MyChannelId", 10);
                SetState(service, "MyChannelName", "Lobby");
                service.Users[21] = new TS3User { ClientId = 21, Nickname = "Me", IsMyself = true };
                service.Users[22] = new TS3User { ClientId = 22, Nickname = "Other", IsTalking = true };

                var change = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleClientLeftViewAsync",
                    new TS3NotificationResult("notifyclientleftview clid=21"),
                    CancellationToken.None);

                Assert.AreEqual(TelemetryChangeType.All, change);
                Assert.AreEqual(-1, Property(Current(service), "MyChannelId"));
                Assert.AreEqual(string.Empty, Property(Current(service), "MyChannelName"));
                Assert.AreEqual(0, service.Users.Count);
            }
        }

        [TestMethod]
        public async Task TalkStatusNotification_ReturnsTalkStatusOnlyWhenChanged()
        {
            using (var service = new TS3ClientService())
            {
                service.Users[3] = new TS3User { ClientId = 3 };

                var firstChange = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleTalkStatusChangeAsync",
                    new TS3NotificationResult("notifytalkstatuschange clid=3 status=1 isreceivedwhisper=0"),
                    CancellationToken.None);
                Assert.AreEqual(TelemetryChangeType.TalkStatus, firstChange);

                var duplicateChange = (TelemetryChangeType)await InvokeTaskResult(
                    service,
                    "HandleTalkStatusChangeAsync",
                    new TS3NotificationResult("notifytalkstatuschange clid=3 status=1 isreceivedwhisper=0"),
                    CancellationToken.None);
                Assert.AreEqual(TelemetryChangeType.None, duplicateChange);
            }
        }

        [TestMethod]
        public async Task ReadNotificationsLoop_DispatchesTelemetryChangedEventsForHandledNotifications()
        {
            using (var service = new TS3ClientService())
            {
                SetState(service, "MyChannelId", 10);
                var session = PrepareSession(service);
                var telemetryEvents = new ConcurrentQueue<TelemetryChangeType>();
                service.TelemetryChanged += (sender, args) => telemetryEvents.Enqueue(args.Changes);

                Queue(session, "CommandReplies").Push(SuccessReply("virtualserver_name=UpdatedServer virtualserver_port=9987"));
                Queue(session, "Notifications").Push(new TS3NotificationResult("notifyserveredited"));
                Queue(session, "Notifications").Push(new TS3NotificationResult("notifycliententerview clid=5 ctid=10 client_nickname=Eve"));
                Queue(session, "Notifications").Push(new TS3NotificationResult("notifytalkstatuschange clid=5 status=1 isreceivedwhisper=0"));

                using (var cancellation = new CancellationTokenSource())
                {
                    var task = InvokeTask(service, "ReadNotificationsLoopAsync", cancellation.Token);
                    var deadline = DateTime.UtcNow.AddSeconds(2);
                    while (telemetryEvents.Count < 4 && DateTime.UtcNow < deadline)
                    {
                        await Task.Delay(5);
                    }
                    cancellation.Cancel();
                    await task;
                }

                var events = telemetryEvents.ToArray();
                CollectionAssert.Contains(events, TelemetryChangeType.ServerState);
                CollectionAssert.Contains(events, TelemetryChangeType.UserList);
                CollectionAssert.Contains(events, TelemetryChangeType.TalkStatus);
            }
        }

        [TestMethod]
        public void Dispose_WithExistingUsers_RaisesServerStateAndUserCleanupTelemetryNotifications()
        {
            var service = new TS3ClientService();
            SetState(service, "ClientQueryConnected", true);
            service.Users[7] = new TS3User { ClientId = 7, Nickname = "Alice", IsTalking = true };

            var telemetryEvents = new ConcurrentQueue<TelemetryChangeType>();
            service.TelemetryChanged += (sender, args) => telemetryEvents.Enqueue(args.Changes);

            service.Dispose();

            var events = telemetryEvents.ToArray();
            CollectionAssert.Contains(events, TelemetryChangeType.ServerState);
            CollectionAssert.Contains(events, TelemetryChangeType.UserList | TelemetryChangeType.TalkStatus);
        }

        private static object Current(TS3ClientService service) => Property(service, "Current");

        private static object Property(object instance, string name) => instance.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).GetValue(instance, null);

        private static void SetState(TS3ClientService service, string name, object value)
        {
            Current(service).GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(Current(service), value, null);
        }

        private static object Invoke(object instance, string method, params object[] args) => instance.GetType().GetMethod(method, PrivateInstance).Invoke(instance, args);

        private static async Task InvokeTask(object instance, string method, params object[] args)
        {
            await (Task)Invoke(instance, method, args);
        }

        private static async Task<object> InvokeTaskResult(object instance, string method, params object[] args)
        {
            var task = (Task)Invoke(instance, method, args);
            await task;
            return task.GetType().GetProperty("Result").GetValue(task, null);
        }

        private static object PrepareSession(TS3ClientService service, Stream input = null, Stream output = null)
        {
            var sessionType = typeof(TS3ClientService).Assembly.GetType("mattno.plugins.ts3.TeamSpeakIntegration.TS3ConnectionSession");
            var session = Activator.CreateInstance(sessionType, true);
            if (input != null) sessionType.GetProperty("Reader").SetValue(session, new StreamReader(input), null);
            sessionType.GetProperty("Writer").SetValue(session, new StreamWriter(output ?? new MemoryStream()) { AutoFlush = true, NewLine = "\n" }, null);
            typeof(TS3ClientService).GetField("_session", PrivateInstance).SetValue(service, session);
            return session;
        }

        private static dynamic Queue(object session, string name) => session.GetType().GetField(name).GetValue(session);

        private static TS3CommandResult SuccessReply(string data = null)
        {
            var result = new TS3CommandResult();
            if (!string.IsNullOrEmpty(data)) result.AddResultLine(data);
            Invoke(result, "Done", "error id=0 msg=ok");
            return result;
        }
    }
}
