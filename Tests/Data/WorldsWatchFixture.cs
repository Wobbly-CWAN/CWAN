using System;
using System.IO;

using CKAN;
using CKAN.Games.WobblyLife;
using CKAN.Instances;

namespace Tests.Data
{
    /// <summary>
    /// CWAN fork: a modded copy with a made-up Steam folder, played once, for what is said
    /// about the normal worlds afterwards. No test waits: time passes when asked to.
    /// </summary>
    public sealed class WorldsWatchFixture : IDisposable
    {
        public WorldsWatchFixture()
        {
            WobblyLifeDirs.Make(game);
            meta = new CopyMetadata() { Version = "1.2.0.0", BuildHash = "e212af2372d" };
            meta.Save(game);
            Inst   = new GameInstance(new WobblyLife(), game, "copy");
            Timing = new WatchTiming()
            {
                UserDataDir = i => userData.Directory.FullName,
                IsRunning   = i => Running,
                Wait        = (time, token) =>
                {
                    token.ThrowIfCancellationRequested();
                    Waited += time;
                },
            };
            Put("the good world", Date);
        }

        public GameInstance Inst    { get; }
        public WatchTiming  Timing  { get; }
        public bool         Running { get; set; }
        public TimeSpan     Waited  { get; private set; }

        public string Folder => CopySaves.CopyDataDir(userData, meta.Id);

        public bool Watched => File.Exists(Path.Combine(Folder, "worlds-watch.json"));
        public bool Told    => File.Exists(Path.Combine(Folder, "worlds-watch.told"));

        /// <returns>The backup that the worlds will be compared with</returns>
        public string Play()
        {
            clock = clock.AddMinutes(1);
            var path = SteamWorldsBackup.BeforePlay(game, userData, clock).Path!;
            SteamWorldsWatch.Begin(game, userData, path, clock);
            return path;
        }

        /// <summary>As if the backup at a Play after this one had failed</summary>
        public void Missed()
        {
            clock = clock.AddMinutes(1);
            SteamWorldsWatch.BeginMissed(game, userData, clock);
        }

        public void Older() => Put("an old world",  Date.AddDays(-1));
        public void Newer() => Put("played on",     Date.AddDays(1));
        public void Gone()  => File.Delete(World);

        /// <summary>One file goes back and another forward while this is played</summary>
        public void Mixed(Action play)
        {
            Put("second",       Date, "PlayerData_2.sav");
            play();
            Put("an old world", Date.AddDays(-1));
            Put("second, on",   Date.AddHours(-1).AddDays(1), "PlayerData_2.sav");
        }

        public void DeleteBackup(string backup) => Directory.Delete(backup, true);

        public void Dispose()
        {
            game.Dispose();
            userData.Dispose();
        }

        private string World => Path.Combine(userData, "Save", "76561190000000000", "GameSaves",
                                             "SaveSlot_1", "PlayerData.sav");

        private void Put(string text, DateTime date, string name = "PlayerData.sav")
        {
            var path = Path.Combine(Path.GetDirectoryName(World)!, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTimeUtc(path, date);
        }

        private static readonly DateTime Date = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        private DateTime clock = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        private readonly TemporaryDirectory game     = new TemporaryDirectory();
        private readonly TemporaryDirectory userData = new TemporaryDirectory();
        private readonly CopyMetadata       meta;
    }
}
