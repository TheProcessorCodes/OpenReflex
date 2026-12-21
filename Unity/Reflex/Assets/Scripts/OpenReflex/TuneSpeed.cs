// (In the Reflex.OpenReflex assembly, free of the game and of Unity, so the edit-mode tests reach it: Tests/EditMode/TuneSpeedTests.cs.)
// TOP SPEED AND 0-60: how fast a machine is at an engine setting, for the tuning rows (OpenFrontEnd/OuTuneRow.cs).
//
// What the engine setting is: the factor on every gear ratio (TuneScale.Gearing: 0.91 the tallest .. 1.10 the shortest). The vehicle's
// physics are its class's parameter file (mx125 / mx250 / mx250f / mx450f / atv _vehicle: every machine of a class has the same engine,
// gears, mass and drag; a machine only differs in which gearing factors its sliders reach), so the two numbers are a function of the
// class and the gearing factor alone.
//
// What limits them (core/game/bike_force.c, vehicle_atv_physics_engine.c, read with the parameter files): the wheel force is the engine's
// torque curve at the engine speed x the overall ratio / the rear wheel's radius; against it stand the ground drag curve (a curve of the
// speed) and the tyres' terrain drag. There is no speed cap and the rev limit is never reached in top gear (a 450F at 77 mph turns
// 9 250 rpm of 11 500): the top speed is where the falling torque curve meets the drag, in fifth. Taller gearing moves that point up
// (the engine turns slower, where it still has torque), so the top speed rises by less than the gearing: +8.7 % speed in gear gives
// +6.2 % top speed on a 450F. The gearbox shifts by itself to the gear with the most wheel force, at once and without a cut, so the
// 0-60 time hardly moves with the gearing (a 450F: 3.7 .. 3.9 s) except where 60 mph is close to the top speed (a 125: 4.0 .. 4.7 s).
//
// Where the numbers come from: measured in the game, not computed. Every tunable machine of the install (29: the 125, 250F, 250
// two-stroke and 450F bikes and the ATVs; the UTVs, buggies and trucks have no performance parts and nothing to tune) rode flat out
// from a standstill on dead level ground (the Untamed Loading Compound's Free Ride, the 2 000 ft of flat ground beside the hall), with
// the best engine, suspension and tire parts fitted, at both ends of its engine slider and at its even setting, one machine of each
// class at every setting: 129 runs (2026-12-12, core 1.5.0, .claude/scripts/tune-speed-probe). Top speed: where the speed settles (the
// last seconds' rise extrapolated to its limit: at most 0.2 mph more than the last reading). 0-60: from the throttle going on at a
// standstill to 60 mph. Two machines of a class at the same gearing gave the same top speed within 0.15 mph and the same 0-60 time
// within 0.15 s; the same run repeated gave the same top speed within 0.01 mph and a 0-60 time within 0.05 s (so the figures are shown
// to one decimal). The other sliders hardly matter: suspension and tires at their
// ends moved the top speed by at most 0.2 mph and the 0-60 time by about 0.1 s.
// A curve per class through those runs (a cubic in the gearing factor) is within 0.13 mph and 0.11 s of every one of them.
using System;
using System.Globalization;

namespace Reflex.Port.RxCore
{
    public static class TuneSpeed
    {
        /// The vehicle physics classes with tuning (core/game/phys_studio.h RX_PS_*: the class parameter files).
        public const int Mx125 = 0, Mx250 = 1, Mx250F = 2, Mx450F = 3, Atv = 4;

        sealed class Curve
        {
            public readonly float min, max; readonly float[] top, sixty;
            public Curve(float min, float max, float[] top, float[] sixty) { this.min = min; this.max = max; this.top = top; this.sixty = sixty; }
            static float At(float[] c, float x) { float v = 0f; for (int i = c.Length - 1; i >= 0; i--) v = v * x + c[i]; return v; }
            public float Top(float gearing) => At(top, gearing - 1f);
            public float Sixty(float gearing) => At(sixty, gearing - 1f);
        }

        /// Per class: the measured range of the gearing factor, then the top speed (mph) and the 0-60 time (s) as cubics in (gearing - 1).
        static readonly Curve[] Curves =
        {
            // MX 125 (mx125_vehicle): 23 runs of 5 machines, gearing 0.9143 .. 1.0857; the fit is within 0.01 mph and 0.05 s of every run
            new Curve(0.9143f, 1.0857f, new[] { 66.2f, -54.612f, 48.7404f, -62.479f }, new[] { 4.08836f, 2.24636f, 37.3163f, 188.408f }),
            // MX 250 two-stroke (mx250_vehicle): 27 runs of 5 machines, gearing 0.9115 .. 1.0954; the fit is within 0.13 mph and 0.09 s of every run
            new Curve(0.9115f, 1.0954f, new[] { 70.6407f, -53.3261f, 48.5442f, -43.8946f }, new[] { 3.8281f, 0.224035f, 13.5446f, 10.8847f }),
            // MX 250F (mx250f_vehicle): 23 runs of 5 machines, gearing 0.9143 .. 1.0857; the fit is within 0.09 mph and 0.11 s of every run
            new Curve(0.9143f, 1.0857f, new[] { 68.504f, -58.2877f, 50.5405f, -79.8677f }, new[] { 3.86095f, 0.954563f, 20.6403f, 117.351f }),
            // MX 450F (mx450f_vehicle): 22 runs of 5 machines, gearing 0.9167 .. 1.0857; the fit is within 0.03 mph and 0.04 s of every run
            new Curve(0.9167f, 1.0857f, new[] { 72.8867f, -54.7017f, 47.1514f, 238.137f }, new[] { 3.78235f, 0.555319f, 3.5772f, 41.1923f }),
            // ATV (atv_vehicle): 34 runs of 9 machines, gearing 0.9143 .. 1.0833; the fit is within 0.04 mph and 0.05 s of every run
            new Curve(0.9143f, 1.0833f, new[] { 90.1902f, -62.7566f, 26.4341f, 52.8434f }, new[] { 3.96694f, -0.0222407f, 2.95156f, 96.4293f }),
        };

        /// How far past the measured range of a class a gearing factor may be and still get numbers (rounding of the factor).
        const float Slack = 0.002f;

        /// The physics class of a vehicle model (VehicleModel.VehicleTypeId, VehicleEngineSizeId), -1: one without tuning figures.
        /// Types 2 and 3 are the bikes, by engine: 2 the 125, 3 the 250 two-stroke, 4 the 250F, 5 the 450F; type 4 is the ATVs.
        public static int ClassOf(int vehicleType, int engineSize)
        {
            if (vehicleType == 4) return Atv;
            if (vehicleType == 2 || vehicleType == 3)
                switch (engineSize) { case 2: return Mx125; case 3: return Mx250; case 4: return Mx250F; case 5: return Mx450F; }
            return -1;
        }

        /// The measured range of the gearing factor of a class (false: no such class).
        public static bool Range(int physClass, out float min, out float max)
        {
            min = max = 1f;
            if (physClass < 0 || physClass >= Curves.Length) return false;
            min = Curves[physClass].min; max = Curves[physClass].max; return true;
        }

        /// The top speed (mph) and the 0-60 mph time (s; NaN: the machine does not reach 60 mph) of a class at a gearing factor
        /// (TuneScale.Gearing). False: no figures (an unknown class, or a factor outside what was measured).
        public static bool Figures(int physClass, float gearing, out float topMph, out float zeroToSixty)
        {
            topMph = zeroToSixty = float.NaN;
            if (physClass < 0 || physClass >= Curves.Length || float.IsNaN(gearing)) return false;
            var c = Curves[physClass];
            if (gearing < c.min - Slack || gearing > c.max + Slack) return false;
            float g = Math.Min(c.max, Math.Max(c.min, gearing));
            topMph = c.Top(g);
            zeroToSixty = topMph > 60.5f ? c.Sixty(g) : float.NaN;
            return true;
        }

        /// The speed a class's standing-start time is taken to: 60 mph, and 45 mph for the 125s (60 mph is close to their top speed, so
        /// their 0-60 time says more about the top speed than about the launch).
        public static int LaunchMph(int physClass) => physClass == Mx125 ? 45 : 60;

        // The 125s' 0-45 mph time (s) as a quadratic in (gearing - 1): the same 23 runs' traces read at 45 mph (2.57 .. 2.65 s; the
        // curve is within 0.03 s of every run, about what two frames of the simulation are).
        static readonly float[] Mx125FortyFive = { 2.5834f, -0.320099f, 3.77338f };

        /// The standing-start time (s) to LaunchMph of the class at a gearing factor (NaN: the machine does not get there). False: as Figures.
        public static bool Launch(int physClass, float gearing, out float seconds)
        {
            if (!Figures(physClass, gearing, out _, out seconds)) return false;
            if (physClass == Mx125)
            {
                float x = Math.Min(Curves[Mx125].max, Math.Max(Curves[Mx125].min, gearing)) - 1f;
                seconds = Mx125FortyFive[0] + x * (Mx125FortyFive[1] + x * Mx125FortyFive[2]);
            }
            return true;
        }

        /// "TOP SPEED 77.4 MPH  ·  0-60 3.74 S" (a machine that never gets to that speed: "0-60 —"). launchMph: LaunchMph of the class.
        public static string Text(float topMph, float launch, int launchMph = 60) =>
            "TOP SPEED " + topMph.ToString("0.0", CultureInfo.InvariantCulture) + " MPH  ·  0-" + launchMph + " "
            + (float.IsNaN(launch) ? "—" : launch.ToString("0.00", CultureInfo.InvariantCulture) + " S");   // (two decimals: the owner's choice; runs repeat within 0.05 s)
    }
}
