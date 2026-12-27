// CWAN fork (cwan.11): the saved window geometry at another display scale
#if NETFRAMEWORK || WINDOWS

using System.Drawing;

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
    public class WindowGeometryTests
    {
        private static readonly Size Screen4K   = new Size(3840, 2088);
        private static readonly Size Screen1080 = new Size(1920, 1040);

        [Test]
        public void Restore_FirstStart100_Default()
        {
            var (window, list, maximized) = WindowGeometry.Restore(new GUIConfiguration(), 96, Screen1080);

            Assert.AreEqual(new Size(1024, 640), window);
            Assert.AreEqual(650, list);
            Assert.IsFalse(maximized);
        }

        [Test]
        public void Restore_FirstStart300On4K_Maximized()
        {
            var (window, list, maximized) = WindowGeometry.Restore(new GUIConfiguration(), 288, Screen4K);

            Assert.AreEqual(new Size(3072, 1920), window);
            Assert.AreEqual(1950, list);
            Assert.IsTrue(maximized);
        }

        [Test]
        public void Restore_FirstStart150On1080p_Maximized()
        {
            var (window, list, maximized) = WindowGeometry.Restore(new GUIConfiguration(), 144, Screen1080);

            // 960 high is over 90% of the screen
            Assert.AreEqual(new Size(1536, 960), window);
            Assert.AreEqual(975, list);
            Assert.IsTrue(maximized);
        }

        [Test]
        public void Restore_TvValues_Kept()
        {
            var (window, list, maximized) = WindowGeometry.Restore(Saved(3810, 1785, 2717, 0, true),
                                                                   288, Screen4K);

            Assert.AreEqual(new Size(3810, 1785), window);
            Assert.AreEqual(2717, list);
            Assert.IsTrue(maximized);
        }

        [Test]
        public void Restore_OldRawFrom100At300_Repaired()
        {
            var (window, list, _) = WindowGeometry.Restore(Saved(1200, 700, 800, 0), 288, Screen4K);

            Assert.AreEqual(new Size(2640, 1200), window);
            Assert.AreEqual(1680, list);
        }

        [Test]
        public void Restore_SavedAt96OpenedAt288_Tripled()
        {
            var (window, list, _) = WindowGeometry.Restore(Saved(1200, 600, 700, 96), 288, Screen4K);

            Assert.AreEqual(new Size(3600, 1800), window);
            Assert.AreEqual(2100, list);
        }

        [Test]
        public void Restore_SavedAt288OpenedAt96_Third()
        {
            var (window, list, _) = WindowGeometry.Restore(Saved(3600, 1800, 2100, 288), 96, Screen1080);

            Assert.AreEqual(new Size(1200, 600), window);
            Assert.AreEqual(700, list);
        }

        [Test]
        public void Restore_TwoAccountsTakingTurns_Stable()
        {
            var cfg   = Saved(1200, 700, 800, 96);
            var first = new (Size window, int list)[2];
            for (int round = 0; round < 5; ++round)
            {
                foreach (var (dpi, screen, account) in new[] { (288, Screen4K, 0), (96, Screen1080, 1) })
                {
                    var (window, list, _) = WindowGeometry.Restore(cfg, dpi, screen);
                    if (round == 0)
                    {
                        first[account] = (window, list);
                    }
                    else if (round > 1)
                    {
                        Assert.That(window.Width,  Is.EqualTo(first[account].window.Width).Within(3));
                        Assert.That(window.Height, Is.EqualTo(first[account].window.Height).Within(3));
                        Assert.That(list,          Is.EqualTo(first[account].list).Within(3));
                    }
                    else
                    {
                        // The limits have applied once by now
                        first[account] = (window, list);
                    }
                    cfg = Saved(window.Width, window.Height, list, dpi);
                }
            }
        }

        [Test]
        public void Restore_NeverLargerThanScreen()
        {
            foreach (var dpi in new[] { 96, 144, 192, 240, 288 })
            {
                var (window, list, _) = WindowGeometry.Restore(Saved(9000, 5000, 8000, 96),
                                                               dpi, Screen1080);

                Assert.LessOrEqual(window.Width,  Screen1080.Width);
                Assert.LessOrEqual(window.Height, Screen1080.Height);
                Assert.Less(list, Screen1080.Width);
            }
        }

        [Test]
        public void Restore_SidePanelKeepsItsWidth()
        {
            var (window, list, _) = WindowGeometry.Restore(Saved(1200, 700, 1180, 96), 96, Screen1080);

            Assert.AreEqual(window.Width - 320, list);
        }

        private static GUIConfiguration Saved(int width, int height, int list, int dpi,
                                              bool maximized = false)
            => new GUIConfiguration()
            {
                WindowSize        = new Size(width, height),
                PanelPosition     = list,
                GeometryDpi       = dpi,
                IsWindowMaximised = maximized,
            };
    }
}

#endif
