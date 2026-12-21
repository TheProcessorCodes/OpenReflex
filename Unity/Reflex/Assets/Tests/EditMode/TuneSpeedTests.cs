// TOP SPEED AND 0-60 (Scripts/OpenReflex/TuneSpeed.cs): the figures the engine tuning row shows against the runs they come from. Runs: every
// tunable machine of the install flat out from a standstill on level ground with its best parts fitted (.claude/scripts/tune-speed-probe,
// 2026-12-12): the vehicle's physics class, the gearing factor of the engine setting, the top speed it settled at (mph) and its 0-60 time (s).
using System;
using System.Globalization;
using NUnit.Framework;

namespace Reflex.Port.RxCore.Tests
{
    public class TuneSpeedTests
    {
        static readonly (int cls, float gearing, float top, float sixty)[] Runs =
        {
            // 125  ·  BLAZE 125S
            (0, 1.0800f, 62.11f, 4.60f), (0, 1.0714f, 62.52f, 4.49f), (0, 1.0600f, 63.08f, 4.38f), (0, 1.0400f, 64.09f, 4.26f), (0, 1.0200f, 65.13f, 4.16f), (0, 1.0000f, 66.19f, 4.10f), (0, 0.9800f, 67.31f, 4.07f), (0, 0.9600f, 68.46f, 4.04f), (0, 0.9400f, 69.66f, 4.05f), (0, 0.9286f, 70.37f, 4.05f), (0, 0.9200f, 70.91f, 4.08f),
            // 250F  ·  BLAZE 250F
            (2, 1.0571f, 65.33f, 3.98f), (2, 1.0500f, 65.71f, 3.94f), (2, 1.0333f, 66.62f, 3.91f), (2, 1.0167f, 67.55f, 3.89f), (2, 1.0000f, 68.51f, 3.88f), (2, 0.9833f, 69.50f, 3.81f), (2, 0.9667f, 70.53f, 3.85f), (2, 0.9500f, 71.58f, 3.86f), (2, 0.9333f, 72.65f, 3.87f), (2, 0.9167f, 73.76f, 3.88f), (2, 0.9143f, 73.92f, 3.96f),
            // 125  ·  DAKUMOTO 125
            (0, 1.0571f, 63.23f, 4.36f), (0, 1.0000f, 66.20f, 4.09f), (0, 0.9143f, 71.28f, 4.04f),
            // 250F  ·  DAKUMOTO 250F
            (2, 1.0571f, 65.33f, 3.98f), (2, 1.0000f, 68.51f, 3.86f), (2, 0.9143f, 73.92f, 3.81f),
            // 125  ·  KTM 125 SX
            (0, 1.0800f, 62.11f, 4.61f), (0, 1.0000f, 66.20f, 4.09f), (0, 0.9200f, 70.92f, 4.06f),
            // 250F  ·  KTM 250 SX-F
            (2, 1.0857f, 63.79f, 4.21f), (2, 1.0000f, 68.42f, 3.95f), (2, 0.9429f, 71.95f, 3.80f),
            // 125  ·  SHIMA 125R
            (0, 1.0800f, 62.11f, 4.61f), (0, 1.0000f, 66.20f, 4.09f), (0, 0.9200f, 70.92f, 4.04f),
            // 250F  ·  SHIMA 250F
            (2, 1.0857f, 63.85f, 4.21f), (2, 1.0000f, 68.52f, 3.89f), (2, 0.9429f, 72.04f, 3.79f),
            // 125  ·  TAKASHI 125R
            (0, 1.0857f, 61.84f, 4.69f), (0, 1.0000f, 66.20f, 4.08f), (0, 0.9429f, 69.50f, 4.00f),
            // 250F  ·  TAKASHI 250F
            (2, 1.0800f, 64.14f, 4.07f), (2, 1.0000f, 68.51f, 3.89f), (2, 0.9200f, 73.54f, 3.81f),
            // 250 2T  ·  BLAZE 250R
            (1, 1.0724f, 67.03f, 3.90f), (1, 1.0609f, 67.57f, 3.86f), (1, 1.0494f, 68.12f, 3.87f), (1, 1.0379f, 68.69f, 3.85f), (1, 1.0264f, 69.27f, 3.86f), (1, 1.0149f, 69.86f, 3.85f), (1, 1.0034f, 70.46f, 3.84f), (1, 0.9920f, 71.08f, 3.85f), (1, 0.9805f, 71.71f, 3.86f), (1, 0.9690f, 72.36f, 3.85f), (1, 0.9575f, 73.03f, 3.87f), (1, 0.9460f, 73.69f, 3.87f), (1, 0.9345f, 74.37f, 3.88f), (1, 0.9230f, 75.07f, 3.94f), (1, 0.9115f, 75.78f, 3.95f),
            // 450F  ·  BLAZE 450F
            (3, 1.0833f, 68.80f, 3.86f), (3, 1.0667f, 69.51f, 3.82f), (3, 1.0500f, 70.27f, 3.84f), (3, 1.0333f, 71.13f, 3.85f), (3, 1.0167f, 72.01f, 3.80f), (3, 1.0000f, 72.90f, 3.81f), (3, 0.9833f, 73.81f, 3.79f), (3, 0.9667f, 74.74f, 3.77f), (3, 0.9556f, 75.37f, 3.76f), (3, 0.9500f, 75.69f, 3.75f),
            // 250 2T  ·  DAKUMOTO 250S
            (1, 1.0856f, 66.43f, 3.96f), (1, 1.0031f, 70.49f, 3.83f), (1, 0.9513f, 73.39f, 3.76f),
            // 450F  ·  DAKUMOTO 450F
            (3, 1.0500f, 70.28f, 3.81f), (3, 1.0000f, 72.90f, 3.75f), (3, 0.9167f, 77.64f, 3.72f),
            // 250 2T  ·  KTM 250 SX
            (1, 1.0954f, 65.86f, 4.01f), (1, 1.0034f, 70.33f, 3.83f), (1, 0.9345f, 74.23f, 3.82f),
            // 450F  ·  KTM 450 SX-F
            (3, 1.0800f, 68.95f, 3.88f), (3, 1.0000f, 72.90f, 3.77f), (3, 0.9200f, 77.44f, 3.73f),
            // 250 2T  ·  SHIMA 250R
            (1, 1.0948f, 66.02f, 3.98f), (1, 1.0039f, 70.45f, 3.83f), (1, 0.9130f, 75.68f, 3.88f),
            // 450F  ·  SHIMA 450F
            (3, 1.0857f, 68.71f, 3.90f), (3, 1.0000f, 72.90f, 3.76f), (3, 0.9667f, 74.74f, 3.78f),
            // 250 2T  ·  TAKASHI 250R
            (1, 1.0954f, 65.99f, 3.97f), (1, 1.0034f, 70.47f, 3.79f), (1, 0.9345f, 74.38f, 3.82f),
            // 450F  ·  TAKASHI 450F
            (3, 1.0500f, 70.27f, 3.83f), (3, 1.0000f, 72.90f, 3.77f), (3, 0.9167f, 77.64f, 3.76f),
            // ATV  ·  BLAZE 450
            (4, 1.0833f, 85.17f, 4.04f), (4, 1.0667f, 86.14f, 4.00f), (4, 1.0500f, 87.13f, 3.98f), (4, 1.0333f, 88.13f, 3.97f), (4, 1.0167f, 89.16f, 3.98f), (4, 1.0000f, 90.20f, 3.98f), (4, 0.9833f, 91.25f, 3.99f), (4, 0.9667f, 92.32f, 3.98f), (4, 0.9556f, 93.00f, 4.00f), (4, 0.9500f, 93.40f, 4.00f),
            // ATV  ·  BURST 450FX
            (4, 1.0833f, 85.17f, 4.03f), (4, 1.0000f, 90.16f, 3.95f), (4, 0.9500f, 93.36f, 3.92f),
            // ATV  ·  DAKUMOTO 400
            (4, 1.0333f, 88.10f, 3.97f), (4, 1.0000f, 90.16f, 3.94f), (4, 0.9143f, 95.69f, 3.91f),
            // ATV  ·  DAKUMOTO 450
            (4, 1.0333f, 88.14f, 3.99f), (4, 1.0000f, 90.20f, 3.96f), (4, 0.9143f, 95.74f, 3.95f),
            // ATV  ·  KTM 450 SX
            (4, 1.0833f, 85.17f, 4.04f), (4, 1.0000f, 90.20f, 3.96f), (4, 0.9500f, 93.40f, 3.94f),
            // ATV  ·  RAVEN 450S
            (4, 1.0500f, 87.13f, 4.00f), (4, 1.0000f, 90.20f, 3.97f), (4, 0.9167f, 95.58f, 3.93f),
            // ATV  ·  SHIMA 450
            (4, 1.0800f, 85.37f, 4.04f), (4, 1.0000f, 90.19f, 3.96f), (4, 0.9200f, 95.36f, 3.93f),
            // ATV  ·  STRIKER 450
            (4, 1.0800f, 85.37f, 4.04f), (4, 1.0000f, 90.20f, 3.96f), (4, 0.9200f, 95.36f, 3.95f),
            // ATV  ·  TAKASHI 450R
            (4, 1.0500f, 87.13f, 4.00f), (4, 1.0000f, 90.20f, 3.96f), (4, 0.9167f, 95.58f, 3.93f),
        };

        [Test]
        public void TheFiguresAreTheMeasuredOnes()
        {
            Assert.AreEqual(129, Runs.Length);
            float worstTop = 0f, worstSixty = 0f;
            foreach (var r in Runs)
            {
                Assert.IsTrue(TuneSpeed.Figures(r.cls, r.gearing, out float top, out float sixty), "class " + r.cls + " gearing " + r.gearing);
                // as shown (one decimal) against the run: 0.5 mph, 0.15 s
                float shownTop = float.Parse(top.ToString("0.0", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                float shownSixty = float.Parse(sixty.ToString("0.0", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                Assert.AreEqual(r.top, shownTop, 0.5f, "top speed, class " + r.cls + " gearing " + r.gearing);
                Assert.AreEqual(r.sixty, shownSixty, 0.15f, "0-60, class " + r.cls + " gearing " + r.gearing);
                worstTop = Math.Max(worstTop, Math.Abs(r.top - top)); worstSixty = Math.Max(worstSixty, Math.Abs(r.sixty - sixty));
            }
            // the curves themselves, before rounding
            Assert.Less(worstTop, 0.15f); Assert.Less(worstSixty, 0.12f);
            // the 125s' launch is taken to 45 mph (2.57 .. 2.65 s in the runs), every other class's to 60
            Assert.AreEqual(45, TuneSpeed.LaunchMph(TuneSpeed.Mx125)); Assert.AreEqual(60, TuneSpeed.LaunchMph(TuneSpeed.Mx450F));
            foreach (float g in new[] { 0.9143f, 1f, 1.0857f })
            {
                Assert.IsTrue(TuneSpeed.Launch(TuneSpeed.Mx125, g, out float t45));
                Assert.That(t45, Is.InRange(2.55f, 2.67f), "0-45 at gearing " + g);
            }
            Assert.IsTrue(TuneSpeed.Launch(TuneSpeed.Mx450F, 1f, out float launch) & TuneSpeed.Figures(TuneSpeed.Mx450F, 1f, out _, out float sixty450));
            Assert.AreEqual(sixty450, launch);
        }

        [Test]
        public void TallerGearingIsAlwaysFaster()
        {
            for (int cls = 0; cls <= TuneSpeed.Atv; cls++)
            {
                Assert.IsTrue(TuneSpeed.Range(cls, out float min, out float max));
                float before = float.MaxValue;
                for (float g = min; g <= max; g += 0.002f)
                {
                    Assert.IsTrue(TuneSpeed.Figures(cls, g, out float top, out float sixty));
                    Assert.Less(top, before, "class " + cls + " gearing " + g); before = top;
                    Assert.IsFalse(float.IsNaN(sixty)); Assert.Greater(sixty, 3.5f); Assert.Less(sixty, 5f);   // every tunable machine reaches 60 mph
                }
            }
        }

        [Test]
        public void TheOwnersFigure()
        {
            // "the KTM and the Dakumoto max out near 77-78 mph on flat ground": their MAX TOP SPEED settings (0 / 50 + 5 / 45 points: x0.92,
            // 5 / 45 on 15 / 25: x0.9167)
            Assert.IsTrue(TuneSpeed.Figures(TuneSpeed.Mx450F, TuneScale.Gearing(TuneScale.RatioOf(20, 20, 5, 45)), out float ktm, out _));
            Assert.IsTrue(TuneSpeed.Figures(TuneSpeed.Mx450F, TuneScale.Gearing(TuneScale.RatioOf(15, 25, 5, 45)), out float dakumoto, out _));
            Assert.AreEqual(77.4f, ktm, 0.1f); Assert.AreEqual(77.6f, dakumoto, 0.1f);
        }

        [Test]
        public void NoFiguresOutsideWhatWasMeasured()
        {
            Assert.IsFalse(TuneSpeed.Figures(-1, 1f, out _, out _));
            Assert.IsFalse(TuneSpeed.Figures(5, 1f, out _, out _));
            Assert.IsFalse(TuneSpeed.Figures(TuneSpeed.Mx450F, 0.90f, out _, out _));    // (no machine of the class gears that tall)
            Assert.IsFalse(TuneSpeed.Figures(TuneSpeed.Mx450F, 1.10f, out _, out _));
            Assert.IsFalse(TuneSpeed.Figures(TuneSpeed.Atv, float.NaN, out _, out _));
            Assert.IsTrue(TuneSpeed.Figures(TuneSpeed.Mx450F, 1f, out _, out _));
        }

        [Test]
        public void ClassesAndText()
        {
            Assert.AreEqual(TuneSpeed.Mx125, TuneSpeed.ClassOf(2, 2)); Assert.AreEqual(TuneSpeed.Mx250F, TuneSpeed.ClassOf(2, 4));
            Assert.AreEqual(TuneSpeed.Mx250, TuneSpeed.ClassOf(3, 3)); Assert.AreEqual(TuneSpeed.Mx450F, TuneSpeed.ClassOf(3, 5));
            Assert.AreEqual(TuneSpeed.Atv, TuneSpeed.ClassOf(4, 6));
            Assert.AreEqual(-1, TuneSpeed.ClassOf(11, 0)); Assert.AreEqual(-1, TuneSpeed.ClassOf(12, 0)); Assert.AreEqual(-1, TuneSpeed.ClassOf(2, 9));
            Assert.AreEqual("TOP SPEED 77.4 MPH  \u00b7  0-60 3.76 S", TuneSpeed.Text(77.44f, 3.76f));   // (times to two decimals)
            Assert.AreEqual("TOP SPEED 70.9 MPH  \u00b7  0-45 2.58 S", TuneSpeed.Text(70.9f, 2.58f, 45));
            Assert.AreEqual("TOP SPEED 58.0 MPH  \u00b7  0-60 \u2014", TuneSpeed.Text(58f, float.NaN));
        }
    }
}
