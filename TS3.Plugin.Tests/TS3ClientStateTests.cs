using Microsoft.VisualStudio.TestTools.UnitTesting;
using mattno.plugins.ts3.TeamSpeakIntegration;
using System.Reflection;

namespace TS3.Plugin.Tests
{
    [TestClass]
    public class TS3ClientStateTests
    {
        [TestMethod]
        public void StateChanged_RaisesOnlyWhenAValueChanges()
        {
            var state = new TS3ClientState();
            var notificationCount = 0;
            state.StateChanged += (sender, args) => notificationCount++;

            Set(state, "ClientQueryConnected", true);
            Set(state, "ClientQueryConnected", true);
            Set(state, "ClientQueryAuthenticated", true);
            Set(state, "ClientQueryAuthenticated", false);

            Assert.AreEqual(3, notificationCount);
        }

        private static void Set(TS3ClientState state, string propertyName, object value)
        {
            state.GetType()
                .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SetValue(state, value, null);
        }
    }
}
