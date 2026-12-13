using System;
using System.Collections.Generic;
using System.Threading;

using log4net;

namespace CKAN.GUI
{
    /// <summary>
    /// CWAN fork (D47): a few dedicated threads that download and decode mod images.
    /// A slow or hanging download then holds one of these, never a thread-pool thread
    /// that the mod list's filtering needs. The newest request runs first, so what the
    /// player is looking at now loads before rows they scrolled past.
    /// </summary>
    public static class MediaWorker
    {
        /// <summary>
        /// Run some work on a media thread. It should check first whether it's still wanted.
        /// </summary>
        public static void Enqueue(Action work)
        {
            lock (queue)
            {
                queue.AddFirst(work);
                while (threads < MaxThreads && threads < queue.Count + busy)
                {
                    ++threads;
                    new Thread(Run)
                    {
                        Name         = "CWAN media",
                        IsBackground = true,
                    }.Start();
                }
                Monitor.Pulse(queue);
            }
        }

        private static void Run()
        {
            while (true)
            {
                Action work;
                lock (queue)
                {
                    while (queue.Count == 0)
                    {
                        Monitor.Wait(queue);
                    }
                    work = queue.First!.Value;
                    queue.RemoveFirst();
                    ++busy;
                }
                try
                {
                    work();
                }
                catch (Exception exc)
                {
                    // E.g. the form closed while its image was loading
                    log.Debug("Media work failed", exc);
                }
                finally
                {
                    lock (queue)
                    {
                        --busy;
                    }
                }
            }
        }

        // Few, because .NET Framework allows 2 connections per host anyway
        private const int MaxThreads = 3;

        private static readonly LinkedList<Action> queue = new LinkedList<Action>();
        private static int threads;
        private static int busy;

        private static readonly ILog log = LogManager.GetLogger(typeof(MediaWorker));
    }
}
