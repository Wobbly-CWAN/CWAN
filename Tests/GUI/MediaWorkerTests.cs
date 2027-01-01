#if NETFRAMEWORK || WINDOWS

using System;
using System.Threading;

#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

using NUnit.Framework;

using CKAN.GUI;

namespace Tests.GUI
{
    #if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
    #endif
    [TestFixture]
    [NonParallelizable]
    public class MediaWorkerTests
    {
        // Idle media threads kept CWAN running after its window was closed, on Mono
        [Test]
        public void Enqueue_MoreThanOnce_ThreadsEndWhenIdle()
        {
            for (int round = 0; round < 2; ++round)
            {
                AssertIdle();
                const int count = 10;
                using (var go   = new ManualResetEventSlim(false))
                using (var done = new CountdownEvent(count))
                {
                    for (int i = 0; i < count; ++i)
                    {
                        var fail = i == 4;
                        MediaWorker.Enqueue(() =>
                        {
                            go.Wait();
                            done.Signal();
                            if (fail)
                            {
                                throw new InvalidOperationException("Work that fails");
                            }
                        });
                    }
                    Assert.AreEqual(3, MediaWorker.Threads);
                    go.Set();
                    Assert.IsTrue(done.Wait(TimeSpan.FromSeconds(10)), "All the work is done");
                }
                AssertIdle();
            }
        }

        private static void AssertIdle()
            => Assert.IsTrue(SpinWait.SpinUntil(() => MediaWorker.Threads == 0,
                                                TimeSpan.FromSeconds(10)),
                             "No media thread is left");
    }
}

#endif
