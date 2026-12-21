using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Reflex.Port.RxCore.Tests
{
    public class FrameRateSettingsTests
    {
        // Options lives in Assembly-CSharp. Exercise its actual precedence and
        // Unity application path without reading/writing any player's save.
        static Type Live => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Reflex.Port.Options.ReflexClientLive"))
            .First(t => t != null);
        static int Resolve(string launch, int saved, int launchSeen = -1) => (int)Live.GetMethod("ResolveFrameRateCap", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { launch, saved, launchSeen });
        static bool Apply(int cap, bool vsync) => (bool)Live.GetMethod("ApplyFrameRateLimit", BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(int), typeof(bool) }, null).Invoke(null, new object[] { cap, vsync });

        [TestCase("30", 144, true, 30, 0)]
        [TestCase(null, 30, true, 30, 0)]
        [TestCase(null, 0, true, 0, 1)]
        [TestCase(null, 0, false, 0, 0)]
        [TestCase("invalid", 0, true, 0, 1)]
        [TestCase("0", 60, true, 60, 0)]
        [TestCase("-10", 0, false, 0, 0)]
        [TestCase("999", 0, true, 240, 0)]
        [TestCase("1", 60, true, 15, 0)]
        [TestCase(null, 70, true, 70, 0)]
        [TestCase(null, 999, true, 240, 0)]
        [TestCase(null, 5, true, 15, 0)]
        public void LaunchThenSavedCapOverridesVsync(string launch, int saved, bool vsync, int expectedCap, int expectedSync)
        {
            int target = Application.targetFrameRate, sync = QualitySettings.vSyncCount;
            try
            {
                int cap = Resolve(launch, saved);
                Assert.AreEqual(expectedCap, cap);
                Assert.AreEqual(cap > 0, Apply(cap, vsync));
                Assert.AreEqual(expectedSync, QualitySettings.vSyncCount);
                if (cap > 0) Assert.AreEqual(cap, Application.targetFrameRate);
            }
            finally { Application.targetFrameRate = target; QualitySettings.vSyncCount = sync; }
        }

        // the launcher's cap (REFLEX_FPS_CAP) vs the in-game choice: the last change wins (launchSeen: the launcher's value when chosen in game)
        [TestCase("75", 70, -1, 75)]    // never chosen in game (old save): the launcher's
        [TestCase("75", 70, 75, 70)]    // chosen in game while the launcher sent 75: the in-game 70
        [TestCase("75", -1, 75, -1)]    // ... DISPLAY RATE chosen in game also wins
        [TestCase("120", 70, 75, 120)]  // the launcher changed since: the launcher's
        [TestCase("75", 70, 0, 75)]     // chosen in game with no launcher cap, the launcher set one later: the launcher's
        [TestCase(null, 70, 75, 70)]    // the launcher's cap removed: the in-game choice
        [TestCase("75", 999, 75, 240)]  // the in-game choice stays within 240
        public void LastChangeWinsBetweenLauncherAndGame(string launch, int saved, int launchSeen, int expected) => Assert.AreEqual(expected, Resolve(launch, saved, launchSeen));

        static Type Settings => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetType("Reflex.Port.Options.ReflexSettings"))
            .First(t => t != null);
        static int Clamp(int cap) => (int)Settings.GetMethod("ClampFpsCap").Invoke(null, new object[] { cap });
        static int Next(int cap, int d) => (int)Settings.GetMethod("NextFpsCap").Invoke(null, new object[] { cap, d });

        // issue #166: a custom cap is any whole number from 15 to 240; 240 is the most the game allows
        [TestCase(-1, -1)]
        [TestCase(-7, -1)]
        [TestCase(0, 0)]
        [TestCase(1, 15)]
        [TestCase(70, 70)]
        [TestCase(240, 240)]
        [TestCase(241, 240)]
        [TestCase(1000, 240)]
        public void CustomCapStaysWithinLimits(int cap, int expected) => Assert.AreEqual(expected, Clamp(cap));

        [TestCase(60, 1, 75)]
        [TestCase(60, -1, 30)]
        [TestCase(240, 1, -1)]
        [TestCase(-1, -1, 240)]
        [TestCase(70, 1, 75)]
        [TestCase(70, -1, 60)]
        [TestCase(20, -1, 0)]
        [TestCase(200, 1, 240)]
        [TestCase(239, 1, 240)]
        public void FrameRateCapRowStepsFromCustomToNearestPreset(int cap, int d, int expected) => Assert.AreEqual(expected, Next(cap, d));

        [Test]
        public void TurningCapOffRestoresVsyncAfterItWasSuppressed()
        {
            int target = Application.targetFrameRate, sync = QualitySettings.vSyncCount;
            try
            {
                Assert.IsTrue(Apply(30, true));
                Assert.AreEqual(0, QualitySettings.vSyncCount);
                Assert.IsFalse(Apply(0, true));
                Assert.AreEqual(1, QualitySettings.vSyncCount);
            }
            finally { Application.targetFrameRate = target; QualitySettings.vSyncCount = sync; }
        }
    }
}
