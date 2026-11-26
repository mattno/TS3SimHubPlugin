using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{
    internal sealed class TS3TelemetrySnapshot
    {
        public static readonly TS3TelemetrySnapshot Empty = new TS3TelemetrySnapshot(
            string.Empty,
            false,
            false,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty);

        public TS3TelemetrySnapshot(
            string clientQueryEndpoint,
            bool clientQueryConnected,
            bool clientQueryAuthenticated,
            string virtualServer,
            string channelName,
            string channelUsers,
            string activeSpeakers,
            string activeWhispers)
        {
            ClientQueryEndpoint = clientQueryEndpoint;
            ClientQueryConnected = clientQueryConnected;
            ClientQueryAuthenticated = clientQueryAuthenticated;
            VirtualServer = virtualServer;
            ChannelName = channelName;
            ChannelUsers = channelUsers;
            ActiveSpeakers = activeSpeakers;
            ActiveWhispers = activeWhispers;
        }

        public string ClientQueryEndpoint { get; }
        public bool ClientQueryConnected { get; }
        public bool ClientQueryAuthenticated { get; }
        public string VirtualServer { get; }
        public string ChannelName { get; }
        public string ChannelUsers { get; }
        public string ActiveSpeakers { get; }
        public string ActiveWhispers { get; }
    }

    /// <summary>
    /// Maintains cached user/speaker strings and produces immutable telemetry snapshots
    /// updated according to the reported <see cref="TelemetryChangeType"/> flags.
    /// </summary>
    internal sealed class TS3TelemetrySnapshotCache
    {
        private const string Microphone = "🎤";

        private readonly object _sync = new object();
        private string _cachedChannelUsers = string.Empty;
        private string _cachedActiveSpeakers = string.Empty;
        private string _cachedActiveWhispers = string.Empty;
        private TS3TelemetrySnapshot _snapshot = TS3TelemetrySnapshot.Empty;

        public TS3TelemetrySnapshot Current => Volatile.Read(ref _snapshot);

        public TS3TelemetrySnapshot Refresh(
            TS3ClientState state,
            ConcurrentDictionary<int, TS3User> usersById,
            TelemetryChangeType changes)
        {
            if (state == null || changes == TelemetryChangeType.None)
            {
                return Current;
            }

            lock (_sync)
            {
                var needsUserList = changes.HasFlag(TelemetryChangeType.UserList);
                var needsTalkStatus = changes.HasFlag(TelemetryChangeType.TalkStatus);

                List<TS3User> users = null;
                var userCount = 0;
                if (usersById != null)
                {
                    if (needsUserList || needsTalkStatus)
                    {
                        users = usersById.Values.ToList();
                        userCount = users.Count;
                    }
                    else
                    {
                        userCount = usersById.Count;
                    }
                }

                if (userCount == 0)
                {
                    _cachedChannelUsers = string.Empty;
                    _cachedActiveSpeakers = string.Empty;
                    _cachedActiveWhispers = string.Empty;
                }
                else
                {
                    if (needsUserList)
                    {
                        _cachedChannelUsers = string.Join("\n", users
                            .Select(user => user.Nickname ?? "User#" + user.ClientId)
                            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
                    }

                    if (needsTalkStatus)
                    {
                        _cachedActiveSpeakers = FormatSpeakers(users, whisper: false);
                        _cachedActiveWhispers = FormatSpeakers(users, whisper: true);
                    }
                }

                var channelName = state.MyChannelName ?? string.Empty;
                if (userCount > 0)
                {
                    channelName += $" ({userCount} clients)";
                }

                var snapshot = new TS3TelemetrySnapshot(
                    state.ClientQueryEndpoint ?? string.Empty,
                    state.ClientQueryConnected,
                    state.ClientQueryAuthenticated,
                    state.VirtualServer ?? string.Empty,
                    channelName,
                    _cachedChannelUsers,
                    _cachedActiveSpeakers,
                    _cachedActiveWhispers);

                Volatile.Write(ref _snapshot, snapshot);
                return snapshot;
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                _cachedChannelUsers = string.Empty;
                _cachedActiveSpeakers = string.Empty;
                _cachedActiveWhispers = string.Empty;
                Volatile.Write(ref _snapshot, TS3TelemetrySnapshot.Empty);
            }
        }

        private static string FormatSpeakers(IEnumerable<TS3User> users, bool whisper)
        {
            return string.Join("\n", users
                .Where(user => user.IsTalking && user.IsReceivedWhisper == whisper)
                .Select(user => Microphone + (user.Nickname ?? string.Empty))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
        }
    }
}
