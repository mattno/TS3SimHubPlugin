using Microsoft.VisualStudio.TestTools.UnitTesting;
using mattno.plugins.ts3.TeamSpeakIntegration;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace TS3.Plugin.Tests
{
    [TestClass]
    public class AsyncQueueTests
    {
        [TestMethod]
        public async Task PopAsync_ReturnsItemsInFifoOrder()
        {
            var queue = new AsyncQueue<int>();
            queue.Push(1);
            queue.Push(2);

            Assert.AreEqual(1, await queue.PopAsync(CancellationToken.None));
            Assert.AreEqual(2, await queue.PopAsync(CancellationToken.None));
            Assert.AreEqual(0, queue.Count);
        }

        [TestMethod]
        public async Task PopAsync_CanBeCanceledWhileWaiting()
        {
            var queue = new AsyncQueue<int>();
            using (var cancellation = new CancellationTokenSource())
            {
                var popTask = queue.PopAsync(cancellation.Token);
                cancellation.Cancel();

                await Assert.ThrowsExceptionAsync<OperationCanceledException>(async () => await popTask);
            }
        }

        [TestMethod]
        public async Task PopAsync_WaitsUntilAnItemIsPushed()
        {
            var queue = new AsyncQueue<string>();
            var popTask = queue.PopAsync(CancellationToken.None);

            await Task.Delay(10);
            Assert.IsFalse(popTask.IsCompleted);

            queue.Push("notification");

            Assert.AreEqual("notification", await popTask);
        }
    }
}
