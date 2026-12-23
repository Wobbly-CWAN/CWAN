using System;
using System.Collections.Generic;
using System.IO;

using CKAN;
using CKAN.IO;

using Tests.Core.Configuration;

namespace Tests.Data
{
    /// <summary>
    /// A fake Steam with Wobbly Life installed, a client config and per-user data folder
    /// </summary>
    public sealed class SteamFixture : IDisposable
    {
        public SteamFixture(int stateFlags = 4)
        {
            steamDir = new TemporarySteamDirectory(
                           new (string acfFileName, int appId, string appName)[]
                           {
                               (acfFileName: "appmanifest_1211020.acf",
                                appId:       1211020,
                                appName:     "Wobbly Life"),
                           },
                           Array.Empty<(string name, string absPath)>());
            WobblyLifeDirs.WriteAppManifest(steamDir.AppsDirectory.FullName, stateFlags);
            GameDir = Path.Combine(steamDir.AppsDirectory.FullName, "common", "Wobbly Life");
            WobblyLifeDirs.Make(GameDir);
            userDataDir = new TemporaryDirectory();
            Config  = new FakeConfiguration(new List<Tuple<string, string, string>>(), null, null);
            Manager = new GameInstanceManager(new NullUser(), Config, new SteamLibrary(steamDir));
            Manager.userDataDirOverride = g => userDataDir.Directory.FullName;
            // No Xbox installs, whatever this computer has
            Manager.XboxSystem = new FakeXboxSystem();
        }

        public readonly string              GameDir;
        public readonly FakeConfiguration   Config;
        public readonly GameInstanceManager Manager;

        public string UserData => userDataDir.Directory.FullName;

        public void Dispose()
        {
            Manager.Dispose();
            Config.Dispose();
            userDataDir.Dispose();
            steamDir.Dispose();
        }

        private readonly TemporarySteamDirectory steamDir;
        private readonly TemporaryDirectory      userDataDir;
    }
}
