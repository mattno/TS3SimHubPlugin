using Microsoft.VisualStudio.TestTools.UnitTesting;
using mattno.plugins.ts3.TeamSpeakIntegration;
using System.Reflection;

namespace TS3.Plugin.Tests
{
    [TestClass]
    public class TS3ResultTests
    {
        private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        [TestMethod]
        public void TryGetString_UnescapesTeamSpeakValues()
        {
            var result = new TS3CommandResult();
            result.AddResultLine("channel_name=Race\\sRoom\\pA\\nB");

            Assert.IsTrue(result.TryGetString("channel_name", out var value));
            Assert.AreEqual("Race Room|A\nB", value);
        }

        [DataTestMethod]
        [DataRow("client_flag_talking=0", false)]
        [DataRow("client_flag_talking=1", true)]
        public void TryGetBool_ParsesTeamSpeakIntegerFlags(string response, bool expected)
        {
            var result = new TS3CommandResult();
            result.AddResultLine(response);

            Assert.IsTrue(result.TryGetBool("client_flag_talking", out var value));
            Assert.AreEqual(expected, value);
        }

        [TestMethod]
        public void TryGetMethods_ReturnDefaultsWhenFieldIsMissing()
        {
            var result = new TS3CommandResult();

            Assert.IsFalse(result.TryGetString("missing", out var stringValue, "fallback"));
            Assert.AreEqual("fallback", stringValue);
            Assert.IsFalse(result.TryGetInt("missing", out var intValue, 42));
            Assert.AreEqual(42, intValue);
            Assert.IsFalse(result.TryGetBool("missing", out var boolValue, true));
            Assert.IsTrue(boolValue);
        }

        [TestMethod]
        public void Done_ParsesErrorAndMessage()
        {
            var result = new TS3CommandResult();
            typeof(TS3CommandResult)
                .GetMethod("Done", PrivateInstance)
                .Invoke(result, new object[] { "error id=512 msg=not\\spermitted" });

            Assert.IsFalse(result.Success);
            Assert.AreEqual(512, result.ErrorId);
            Assert.AreEqual("not permitted", result.ErrorMsg);
        }
    }
}
