using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Sockets;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    internal static class Extensions
    {

        public static bool IsStillConnected(this TcpClient client)
        {
            try
            {
                if (client?.Client == null || !client.Client.Connected)
                    return false;

                var socket = client.Client;

                // Poll with SelectRead:
                // Returns true if:
                // 1. Connection was closed/reset/terminated.
                // 2. Data is pending to be read.
                if (socket.Poll(1000, SelectMode.SelectRead))
                {
                    // If poll is readable but Available is 0, remote endpoint sent a FIN (closed)
                    return socket.Available > 0;
                }

                // Poll returned false -> connection is open and idle
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }


        public static bool TryGetString(this Dictionary<string, string> dict, string key, out string value, string defaultValue = null)
        {
            if (dict != null && dict.TryGetValue(key, out var strVal))
            {
                value = strVal;
                return true;
            }
            value = defaultValue;
            return false;
        }


        public static bool TryGetInt(this Dictionary<string, string> dict, string key, out int value, int defaultValue = 0)
        {
            if (dict != null && dict.TryGetValue(key, out var strVal) && int.TryParse(strVal, out value))
            {
                return true;
            }
            value = defaultValue;
            return false;
        }

        public static bool TryGetBool(this Dictionary<string, string> dict, string key, out bool value, bool defaultValue = false)
        {
            if (dict != null && dict.TryGetValue(key, out var strVal))
            {
                if (int.TryParse(strVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
                {
                    value = intVal == 1;
                    return true;
                }

                if (bool.TryParse(strVal, out value))
                {
                    return true;
                }
            }
            value = defaultValue;
            return false;
        }
    }

}