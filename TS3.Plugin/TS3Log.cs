using System;

namespace mattno.plugins.ts3.TeamSpeakIntegration
{

    public static class TS3Log
    {
        private const string Prefix = "[TS3] ";

        public static void Info(string message)
        {
            SimHub.Logging.Current.Info(Prefix + message);
        }

        public static void Warn(string message)
        {
            SimHub.Logging.Current.Warn(Prefix + message);
        }

        public static void Error(string message)
        {
            SimHub.Logging.Current.Error(Prefix + message);
        }

        public static void Error(string message, Exception ex)
        {
            SimHub.Logging.Current.Error(Prefix + message, ex);
        }

        internal static void Debug(string message)
        {
            SimHub.Logging.Current.Debug(Prefix + message);
        }
    }
}
