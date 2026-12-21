using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;

namespace Reflex.Port.RxCore.Tests
{
    /// UntamedImporter.Outdated / SameTrackFiles (Assembly-CSharp, reached by reflection): which Untamed imports the import screen calls
    /// "IMPORTED BY AN OLDER VERSION". Each case writes one import manifest into a scratch Mods/Tracks/Untamed/<short> and asks Outdated.
    /// The Loading Compound Race's tuff block walls (PR #188) shipped under UxBuildTrack/10, so a /10 import of it may be the old build
    /// with the yellow stakes: UxBuildTrack/11 makes that one outdated and leaves every other track's status as it was.
    /// UxBuildTrack/12 builds the ten free ride maps with only what Untamed's free ride holds (UxFrDress): an import of
    /// one of them by any older version is outdated unless its files are the tested build's.
    public class UntamedOutdatedTests
    {
        const string Ns = "Reflex.Port.Content.UntamedImport.";
        // the Loading Compound Race's tested build before PR #188 (yellow stakes; experimental before 4866df59): database, package, scene
        static readonly string[] OldCompound =
        {
            "2dd33186fdefa8c8d1fd074685df70b6ab92d5840f5aa2dc63099375e8a0a910",
            "5685f59b8a0117fedd2fdc56f0fb4ba7f5beaf6f490698ad54cc2d48d0f97481",
            "0169d4a3752be840947d5729939f8d2555c1cc8d61f163c5ea5596febb388fd2",
        };
        static readonly string Other = new string('0', 64);
        // the free ride maps whose track files UxBuildTrack/12 changed (all ten)
        static readonly string[] ChangedFreeRide = { "delsol-fr", "sutherlin-fr", "coyoteridge-fr", "greenfield-fr", "kittery-fr", "lakewood-fr", "pinelakes-fr", "splitoak-fr", "clearwater-fr", "crawley-fr" };

        static Type T(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(Ns + name)).First(t => t != null);
        static Type Importer => T("UntamedImporter");
        static string Port => (string)T("UxBuildTrack").GetField("PORT").GetValue(null);
        static object Known(string shortName) => ((IEnumerable)Importer.GetField("KnownTracks").GetValue(null)).Cast<object>()
            .First(k => ShortName(k) == shortName);
        static string ShortName(object k) => (string)k.GetType().GetField("shortName").GetValue(k);
        static string Tested(string shortName, string kind) => (string)Importer.GetMethod("TestedSha256").Invoke(null, new object[] { shortName, kind });

        string _scratch;
        [SetUp] public void SetUp() => _scratch = Path.Combine(Path.GetTempPath(), "rx-untamed-outdated-" + Guid.NewGuid().ToString("N"));
        [TearDown] public void TearDown() { if (Directory.Exists(_scratch)) Directory.Delete(_scratch, true); }

        /// Outdated for one import of k by converter, its four .dx9 files' hashes { database, level, package, scene }.
        bool Outdated(object k, string converter, string[] sha)
        {
            string tracks = Path.Combine(_scratch, Guid.NewGuid().ToString("N"), "Mods", "Tracks");
            string d = Path.Combine(tracks, "Untamed", ShortName(k));
            Directory.CreateDirectory(d);
            string[] kinds = { "database", "level", "package", "scene" };
            var files = new StringBuilder();
            for (int i = 0; i < kinds.Length; i++)
                files.Append(i == 0 ? "" : ",").Append("{\"name\":\"Beta_Sx_Track_Slot_1.dx9.").Append(kinds[i]).Append("\",\"bytes\":1,\"sha256\":\"").Append(sha[i]).Append("\"}");
            File.WriteAllText(Path.Combine(d, "untamed-import.json"),
                "{\"version\":1,\"importer\":\"untamed-import/1\",\"converter\":\"" + converter + "\",\"short\":\"" + ShortName(k) + "\",\"files\":[" + files + "]}");
            return (bool)Importer.GetMethod("Outdated").Invoke(null, new object[] { tracks, k });
        }

        static string[] TestedFiles(string shortName) => new[] { Tested(shortName, "database"), Tested(shortName, "level"), Tested(shortName, "package"), Tested(shortName, "scene") };
        static string[] OtherFiles => new[] { Other, Other, Other, Other };

        [Test]
        public void PortIsTwelve() => Assert.AreEqual("UxBuildTrack/12", Port);

        [Test]
        public void OldCompoundRaceOfTenIsOutdated()
        {
            var k = Known("compound-race");
            var tested = TestedFiles("compound-race");
            var old = new[] { OldCompound[0], tested[1], OldCompound[1], OldCompound[2] };
            CollectionAssert.AreNotEqual(tested, old, "the tested build is the rebuild");
            Assert.IsTrue(Outdated(k, "UxBuildTrack/10", old), "compound-race of /10 with the yellow stakes' files: outdated");
            Assert.IsTrue(Outdated(k, "UxBuildTrack/9", old) && Outdated(k, "UxBuildTrack/8", old), "compound-race of /9 or /8 with the old files: outdated");
            Assert.IsFalse(Outdated(k, "UxBuildTrack/10", tested), "compound-race of /10 with the tuff block rebuild's files: not outdated");
            Assert.IsFalse(Outdated(k, Port, OtherFiles), "compound-race of this version from another library: not outdated");
        }

        /// Every other track keeps the status it had before /11: one of /10 is never outdated, /9 only Lincoln, /8 only Fairview and Lincoln
        /// (each with another library's files: the tested build's are never outdated); since /12 the ten free ride maps (only what Untamed's
        /// free ride holds) are outdated from every older version (/11 too), and no other track is from /11.
        [Test]
        public void EveryOtherTrackKeepsItsStatus()
        {
            var all = ((IEnumerable)Importer.GetField("KnownTracks").GetValue(null)).Cast<object>().Where(k => ShortName(k) != "compound-race").ToList();
            Assert.Greater(all.Count, 60);
            foreach (var k in all)
            {
                string s = ShortName(k);
                if (Tested(s, "database") == null) continue;    // no tested build: Outdated has nothing to compare
                bool fr = Array.IndexOf(ChangedFreeRide, s) >= 0;
                Assert.IsFalse(Outdated(k, Port, OtherFiles), s + " of this version: not outdated");
                Assert.AreEqual(fr, Outdated(k, "UxBuildTrack/11", OtherFiles), s + " of /11");
                Assert.AreEqual(fr, Outdated(k, "UxBuildTrack/10", OtherFiles), s + " of /10");
                Assert.AreEqual(fr || s == "lincoln", Outdated(k, "UxBuildTrack/9", OtherFiles), s + " of /9");
                Assert.AreEqual(fr || s == "lincoln" || s == "fairview", Outdated(k, "UxBuildTrack/8", OtherFiles), s + " of /8");
                Assert.IsFalse(Outdated(k, "UxBuildTrack/10", TestedFiles(s)), s + " of /10 with the tested build's files: not outdated");
                Assert.IsFalse(Outdated(k, "UxBuildTrack/11", TestedFiles(s)), s + " of /11 with the tested build's files: not outdated");
            }
            foreach (string s in ChangedFreeRide.Concat(new[] { "fairview", "lincoln", "norton", "pinelakes", "sutherlin", "compound" }))
                Assert.IsTrue(all.Any(k => ShortName(k) == s), s + " is a known track");
        }
    }
}
