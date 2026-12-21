// The course of the running race, read from the core for the HUD's MINIMAP (Hud/ReflexModernHud.cs).
using System;
using System.Runtime.InteropServices;

namespace Reflex.Port.RxCore
{
    public static class RxCourse
    {
        /// The most points a course is asked for.
        public const int MaxPoints = 4096;
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int GatesFn(IntPtr s, [Out] float[] xyz, uint max, out int laps);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int CourseFn(IntPtr s, [Out] float[] xyz, uint max, out int closed, out float lap);
        static readonly RxNativeLoader.Fn<CourseFn> course = new RxNativeLoader.Fn<CourseFn>("rx_session_course");
        static readonly RxNativeLoader.Fn<GatesFn> gates = new RxNativeLoader.Fn<GatesFn>("rx_session_course_gates");

        /// A waypoint race's gates in order (rx_session_course_gates; laps: the race's), 0 when it is not one. Worker thread.
        public static int Gates(IntPtr session, float[] xyz, out int laps) => gates.Get()(session, xyz, (uint)(xyz.Length / 3), out laps);
        /// The course's centre line (rx_session_course: the lap's loop from the finish node). Worker thread (between frames).
        /// Returns the points (x, y, z each in xyz).
        public static int Line(IntPtr session, float[] xyz, out bool closed, out float lap)
        {
            int n = course.Get()(session, xyz, (uint)(xyz.Length / 3), out int c, out lap); closed = c != 0; return n;
        }
    }
}
