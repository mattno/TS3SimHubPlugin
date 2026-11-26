using System;
using System.Collections.Concurrent;
using System.Reflection;
using mattno.plugins.ts3.TeamSpeakIntegration;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TS3.Plugin.Tests
{
    [TestClass]
    public class TS3TelemetrySnapshotCacheTests
    {
        private static readonly Type CacheType = typeof(TS3ClientService).Assembly
            .GetType("mattno.plugins.ts3.TeamSpeakIntegration.TS3TelemetrySnapshotCache");

        [TestMethod]
        public void Refresh_ServerStateOnly_UpdatesServerPropertiesAndPreservesCachedLists()
        {
            var cache = CreateCache();
            var state = new TS3ClientState();
            var users = new ConcurrentDictionary<int, TS3User>();
            users[1] = new TS3User { ClientId = 1, Nickname = "Alice", IsTalking = true };

            Set(state, "ClientQueryEndpoint", "127.0.0.1:25639");
            Set(state, "MyChannelName", "Lobby");
            Refresh(cache, state, users, TelemetryChangeType.All);

            Set(state, "ClientQueryConnected", true);
            Set(state, "ClientQueryAuthenticated", true);
            Set(state, "VirtualServer", "SimHub TS3:9987");
            Set(state, "MyChannelName", "PitLane");

            var snapshot = Refresh(cache, state, users, TelemetryChangeType.ServerState);

            Assert.AreEqual("127.0.0.1:25639", Prop(snapshot, "ClientQueryEndpoint"));
            Assert.IsTrue((bool)Prop(snapshot, "ClientQueryConnected"));
            Assert.IsTrue((bool)Prop(snapshot, "ClientQueryAuthenticated"));
            Assert.AreEqual("SimHub TS3:9987", Prop(snapshot, "VirtualServer"));
            Assert.AreEqual("PitLane (1 clients)", Prop(snapshot, "ChannelName"));
            Assert.AreEqual("Alice", Prop(snapshot, "ChannelUsers"));
            Assert.AreEqual("🎤Alice", Prop(snapshot, "ActiveSpeakers"));
            Assert.AreEqual(string.Empty, Prop(snapshot, "ActiveWhispers"));
        }

        [TestMethod]
        public void Refresh_TalkStatusOnly_UpdatesSpeakersAndWhispersWithoutRebuildingUserList()
        {
            var cache = CreateCache();
            var state = new TS3ClientState();
            Set(state, "MyChannelName", "Lobby");
            var users = new ConcurrentDictionary<int, TS3User>();
            users[1] = new TS3User { ClientId = 1, Nickname = "Alice", IsTalking = false };
            users[2] = new TS3User { ClientId = 2, Nickname = "Bob", IsTalking = false };

            Refresh(cache, state, users, TelemetryChangeType.All);

            users[1].IsTalking = true;
            users[2].IsTalking = true;
            users[2].IsReceivedWhisper = true;

            var snapshot = Refresh(cache, state, users, TelemetryChangeType.TalkStatus);

            Assert.AreEqual("Alice\nBob", Prop(snapshot, "ChannelUsers"));
            Assert.AreEqual("🎤Alice", Prop(snapshot, "ActiveSpeakers"));
            Assert.AreEqual("🎤Bob", Prop(snapshot, "ActiveWhispers"));
        }

        [TestMethod]
        public void Refresh_UserListAndTalkStatus_ClearsRemovedSpeakerFromActiveSpeakers()
        {
            var cache = CreateCache();
            var state = new TS3ClientState();
            Set(state, "MyChannelName", "Lobby");
            var users = new ConcurrentDictionary<int, TS3User>();
            users[1] = new TS3User { ClientId = 1, Nickname = "Alice", IsTalking = true };
            users[2] = new TS3User { ClientId = 2, Nickname = "Bob", IsTalking = false };

            Refresh(cache, state, users, TelemetryChangeType.All);
            Assert.AreEqual("🎤Alice", Prop(Current(cache), "ActiveSpeakers"));

            users.TryRemove(1, out _);
            var snapshot = Refresh(cache, state, users, TelemetryChangeType.UserList | TelemetryChangeType.TalkStatus);

            Assert.AreEqual("Lobby (1 clients)", Prop(snapshot, "ChannelName"));
            Assert.AreEqual("Bob", Prop(snapshot, "ChannelUsers"));
            Assert.AreEqual(string.Empty, Prop(snapshot, "ActiveSpeakers"));
        }

        [TestMethod]
        public void Refresh_WhenUsersBecomeEmpty_ClearsCachedListsEvenOnServerStateOnly()
        {
            var cache = CreateCache();
            var state = new TS3ClientState();
            Set(state, "ClientQueryConnected", true);
            Set(state, "VirtualServer", "Server:9987");
            Set(state, "MyChannelName", "Lobby");
            var users = new ConcurrentDictionary<int, TS3User>();
            users[1] = new TS3User { ClientId = 1, Nickname = "Alice", IsTalking = true };

            Refresh(cache, state, users, TelemetryChangeType.All);

            users.Clear();
            state.GetType().GetMethod("Disconnect", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(state, null);
            var snapshot = Refresh(cache, state, users, TelemetryChangeType.ServerState);

            Assert.IsFalse((bool)Prop(snapshot, "ClientQueryConnected"));
            Assert.AreEqual(string.Empty, Prop(snapshot, "VirtualServer"));
            Assert.AreEqual(string.Empty, Prop(snapshot, "ChannelName"));
            Assert.AreEqual(string.Empty, Prop(snapshot, "ChannelUsers"));
            Assert.AreEqual(string.Empty, Prop(snapshot, "ActiveSpeakers"));
            Assert.AreEqual(string.Empty, Prop(snapshot, "ActiveWhispers"));
        }

        [TestMethod]
        public void Refresh_None_ReturnsExistingSnapshotWithoutModifyingValues()
        {
            var cache = CreateCache();
            var state = new TS3ClientState();
            Set(state, "VirtualServer", "Server:9987");

            var initial = Current(cache);
            var result = Refresh(cache, state, new ConcurrentDictionary<int, TS3User>(), TelemetryChangeType.None);

            Assert.AreSame(initial, result);
            Assert.AreEqual(string.Empty, Prop(result, "VirtualServer"));
        }

        [TestMethod]
        public void Reset_ClearsSnapshotAndCachedUserStrings()
        {
            var cache = CreateCache();
            var state = new TS3ClientState();
            Set(state, "ClientQueryConnected", true);
            Set(state, "MyChannelName", "Lobby");
            var users = new ConcurrentDictionary<int, TS3User>();
            users[1] = new TS3User { ClientId = 1, Nickname = "Alice", IsTalking = true };

            Refresh(cache, state, users, TelemetryChangeType.All);
            CacheType.GetMethod("Reset", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(cache, null);

            var current = Current(cache);
            Assert.IsFalse((bool)Prop(current, "ClientQueryConnected"));
            Assert.AreEqual(string.Empty, Prop(current, "ChannelName"));
            Assert.AreEqual(string.Empty, Prop(current, "ChannelUsers"));
            Assert.AreEqual(string.Empty, Prop(current, "ActiveSpeakers"));
            Assert.AreEqual(string.Empty, Prop(current, "ActiveWhispers"));
        }

        private static object CreateCache() => Activator.CreateInstance(CacheType, true);

        private static object Current(object cache) => Prop(cache, "Current");

        private static object Refresh(object cache, TS3ClientState state, ConcurrentDictionary<int, TS3User> users, TelemetryChangeType changes)
        {
            return CacheType
                .GetMethod("Refresh", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Invoke(cache, new object[] { state, users, changes });
        }

        private static object Prop(object instance, string propertyName)
        {
            return instance.GetType()
                .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .GetValue(instance, null);
        }

        private static void Set(TS3ClientState state, string propertyName, object value)
        {
            state.GetType()
                .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SetValue(state, value, null);
        }
    }
}
