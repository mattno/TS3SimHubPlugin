using Microsoft.VisualStudio.TestTools.UnitTesting;
using mattno.plugins.ts3.TeamSpeakIntegration;
using System;

namespace TS3.Plugin.Tests
{
    [TestClass]
    public class TS3PluginSettingsTests
    {
        [TestMethod]
        public void Defaults_AreSuitableForLocalClientQuery()
        {
            var settings = new TS3PluginSettings();

            Assert.AreEqual("127.0.0.1", settings.Host);
            Assert.AreEqual(25639, settings.Port);
            Assert.AreEqual(string.Empty, settings.ApiKey);
        }

        [TestMethod]
        public void Validate_AcceptsValidSettings()
        {
            var settings = new TS3PluginSettings
            {
                Host = "localhost",
                Port = 25639,
                ApiKey = "client-query-key"
            };

            settings.Validate();
        }

        [DataTestMethod]
        [DataRow(null, 25639, "key", "host")]
        [DataRow("", 25639, "key", "host")]
        [DataRow("   ", 25639, "key", "host")]
        [DataRow("localhost", 0, "key", "port")]
        [DataRow("localhost", 65536, "key", "port")]
        [DataRow("localhost", 25639, null, "API key")]
        [DataRow("localhost", 25639, "", "API key")]
        [DataRow("localhost", 25639, "   ", "API key")]
        public void Validate_RejectsInvalidSettings(string host, int port, string apiKey, string expectedMessagePart)
        {
            var settings = new TS3PluginSettings
            {
                Host = host,
                Port = port,
                ApiKey = apiKey
            };

            var exception = Assert.ThrowsException<InvalidOperationException>(() => settings.Validate());

            StringAssert.Contains(exception.Message, expectedMessagePart);
        }
    }
}
