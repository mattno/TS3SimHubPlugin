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

            Assert.AreEqual("127.0.0.1:25639", settings.ClientQueryEndpoint);
            Assert.AreEqual(string.Empty, settings.ApiKey);
        }

        [TestMethod]
        public void Validate_AcceptsValidSettings()
        {
            var settings = new TS3PluginSettings
            {
                ClientQueryEndpoint = "localhost:25639",
                ApiKey = "client-query-key"
            };

            settings.Validate();
        }

        [DataTestMethod]
        [DataRow(null, "key", "host and port")]
        [DataRow("", "key", "host and port")]
        [DataRow("   ", "key", "host and port")]
        [DataRow("localhost", "key", "host:port")]
        [DataRow("localhost:0", "key", "port")]
        [DataRow("localhost:65536", "key", "port")]
        [DataRow("localhost:25639", null, "API key")]
        [DataRow("localhost:25639", "", "API key")]
        [DataRow("localhost:25639", "   ", "API key")]
        public void Validate_RejectsInvalidSettings(string clientQueryHost, string apiKey, string expectedMessagePart)
        {
            var settings = new TS3PluginSettings
            {
                ClientQueryEndpoint = clientQueryHost,
                ApiKey = apiKey
            };

            var exception = Assert.ThrowsException<InvalidOperationException>(() => settings.Validate());

            StringAssert.Contains(exception.Message, expectedMessagePart);
        }

        [DataTestMethod]
        [DataRow("localhost:25639", "localhost", 25639)]
        [DataRow("[::1]:25639", "::1", 25639)]
        public void ParseEndpoint_SplitsHostAndPort(string value, string expectedHost, int expectedPort)
        {
            var settings = new TS3PluginSettings { ClientQueryEndpoint = value };

            settings.ParseEndpoint(out var host, out var port);

            Assert.AreEqual(expectedHost, host);
            Assert.AreEqual(expectedPort, port);
        }
    }
}
