using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;

namespace Reflex.Port.Platform
{
    /// Controllers on Linux. Unity's Linux player reports every pad as an SDL joystick (interface "Linux", the state 'LJOY' described by
    /// the device's capabilities JSON), and the Input System turns each one into a generic Joystick (SDLLayoutBuilder): it has no Xbox or
    /// PlayStation layout on Linux. The game reads <Gamepad> only (rides, menus, remapping, split screen), and ReflexInputDevices leaves
    /// joysticks out, so no pad worked on Linux.
    ///
    /// Here a device that looks like a pad (the evdev A and B buttons and an X / Y stick) gets a layout of its own that extends Gamepad and
    /// points every Gamepad control at the joystick's state: the device is a real Gamepad, its native events go straight in. Everything
    /// else (wheels, pedals, flight sticks) still goes to the Input System's SDL builder.
    ///
    /// The kernel names the face buttons by code, and the drivers disagree: xpad (Xbox pads, Steam's virtual pad, 8BitDo in X mode, most
    /// others) sends the X button (left) as BTN_X and Y (top) as BTN_Y, while hid-playstation / hid-sony and hid-nintendo place them by
    /// position (BTN_NORTH = BTN_X is the top button, BTN_WEST = BTN_Y the left one). Sony and Nintendo pads are told apart by name.
    /// Axes: left stick X / Y, right stick RX / RY, analog triggers Z / RZ (xpad, hid-playstation); a pad with no RX / RY (cheap HID pads)
    /// takes Z / RZ as its right stick and the digital TL2 / TR2 as triggers. The d-pad is hat 0. A control the pad lacks reads a zero
    /// word placed after the device's own state. The guide button (MODE) is not used.
    public static class ReflexLinuxPads
    {
        const string LinuxInterface = "Linux";
        static readonly FourCC LJOY = new FourCC('L', 'J', 'O', 'Y');

        // SDLAxisUsage / SDLButtonUsage / JoystickFeatureType of the Input System's Linux support (internal there).
        const int FeatureAxis = 1, FeatureButton = 3, FeatureHat = 4;
        const int AxisX = 1, AxisY = 2, AxisZ = 3, AxisRX = 4, AxisRY = 5, AxisRZ = 6, Hat0X = 12, Hat0Y = 13;
        const int BtnA = 14, BtnB = 15, BtnX = 16, BtnY = 17, BtnTL = 19, BtnTR = 20, BtnTL2 = 21, BtnTR2 = 22,
                  BtnSelect = 23, BtnStart = 24, BtnThumbL = 26, BtnThumbR = 27;

        // Axis values arrive as ints of +-32768 (SDL's range): the Input System's own SDL layouts read them with these parameters.
        const string AxisParams = "scale,scaleFactor=65538,clamp=1,clampMin=-1,clampMax=1";

#pragma warning disable 0649
        [Serializable] struct Feature { public int featureType, usageHint, featureSize, offset, bit, min, max; }
        [Serializable] class Descriptor { public Feature[] controls; }
#pragma warning restore 0649

        static InputDeviceFindControlLayoutDelegate s_sdl;        // the Input System's SDL builder, called for every device that is no pad
        static InputDeviceFindControlLayoutDelegate s_ours;
        static readonly HashSet<string> s_registered = new HashSet<string>();

        /// True on a Linux player or editor (the only place devices come in as SDL joysticks).
        public static bool OnLinux => Application.platform == RuntimePlatform.LinuxPlayer || Application.platform == RuntimePlatform.LinuxEditor;

        /// Puts the pad builder in front of the Input System's SDL builder. Adding the callback makes the Input System retry the devices it
        /// has not created (ReflexInputDevices drops the pads made as joysticks first, so they come back as gamepads). force: also off Linux
        /// (the editor test).
        public static bool Install(bool force = false)
        {
            if (s_ours != null) return true;
            if (!force && !OnLinux) return false;
            try
            {
                InputSystem.RegisterLayout<HatButton>(HatButtonLayout);
                var t = typeof(InputSystem).Assembly.GetType("UnityEngine.InputSystem.Linux.SDLLayoutBuilder");
                var m = t?.GetMethod("OnFindLayoutForDevice", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (m != null)
                {
                    s_sdl = (InputDeviceFindControlLayoutDelegate)Delegate.CreateDelegate(typeof(InputDeviceFindControlLayoutDelegate), m);
                    InputSystem.onFindLayoutForDevice -= s_sdl;
                }
                else Debug.LogWarning("[input] Linux pads: the Input System's SDL layout builder was not found; pads are made as gamepads only if they are seen first");
                s_ours = FindLayout;
                InputSystem.onFindLayoutForDevice += s_ours;
                Debug.Log("[input] Linux pads: SDL joysticks that look like pads are made as gamepads");
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[input] Linux pads: could not install the pad layouts: " + e.Message);
                return false;
            }
        }

        /// Puts the Input System's SDL builder back (the editor test).
        public static void Uninstall()
        {
            if (s_ours == null) return;
            InputSystem.onFindLayoutForDevice -= s_ours;
            if (s_sdl != null) InputSystem.onFindLayoutForDevice += s_sdl;
            s_ours = null;
            s_sdl = null;
        }

        static string FindLayout(ref InputDeviceDescription d, string matchedLayout, InputDeviceExecuteCommandDelegate execute)
        {
            string pad = null;
            try { pad = PadLayoutFor(d); }
            catch (Exception e) { Debug.LogWarning("[input] Linux pads: " + d.product + ": " + e.Message); }
            if (pad != null) return pad;
            return s_sdl?.Invoke(ref d, matchedLayout, execute);
        }

        /// The pad layout of a device (registered on first use), or null when it is not an SDL joystick shaped like a pad.
        public static string PadLayoutFor(InputDeviceDescription d)
        {
            if (d.interfaceName != LinuxInterface || string.IsNullOrEmpty(d.capabilities)) return null;
            var desc = JsonUtility.FromJson<Descriptor>(d.capabilities);
            if (desc?.controls == null || !IsPad(desc.controls)) return null;

            string who = (d.manufacturer ?? "") + " " + (d.product ?? "");
            bool playStation = Has(who, "Sony", "PlayStation", "DualSense", "DualShock");
            bool positional = playStation || Has(who, "Nintendo", "Pro Controller", "Joy-Con");
            // "PlayStation" in the name draws PlayStation glyphs (OuModern.PadIsPlayStation reads the layout name).
            string name = (playStation ? "ReflexLinuxPlayStationPad::" : "ReflexLinuxPad::") + Sanitize(who);
            if (s_registered.Add(name))
            {
                var controls = desc.controls;
                InputSystem.RegisterLayoutBuilder(() => Build(controls, positional), name, "Gamepad");
                Debug.Log($"[input] Linux pad: {who.Trim()} as {name} ({(positional ? "buttons by position" : "Xbox button codes")})");
            }
            return name;
        }

        static bool IsPad(Feature[] c) =>
            Find(c, FeatureButton, BtnA) >= 0 && Find(c, FeatureButton, BtnB) >= 0 &&
            Find(c, FeatureAxis, AxisX) >= 0 && Find(c, FeatureAxis, AxisY) >= 0;

        static InputControlLayout Build(Feature[] c, bool positional)
        {
            int end = 0;
            foreach (var f in c) end = Math.Max(end, f.offset + Math.Max(f.featureSize, 1));
            int zero = (end + 3) & ~3;                     // a word after the device's own state: never written, reads 0

            var b = new InputControlLayout.Builder { type = typeof(Gamepad), stateFormat = LJOY, extendsLayout = "Gamepad", stateSizeInBytes = zero + 4 };

            Button(b, c, "buttonSouth", BtnA, zero);
            Button(b, c, "buttonEast", BtnB, zero);
            Button(b, c, "buttonWest", positional ? BtnY : BtnX, zero);
            Button(b, c, "buttonNorth", positional ? BtnX : BtnY, zero);
            Button(b, c, "leftShoulder", BtnTL, zero);
            Button(b, c, "rightShoulder", BtnTR, zero);
            Button(b, c, "select", BtnSelect, zero);
            Button(b, c, "start", BtnStart, zero);
            Button(b, c, "leftStickPress", BtnThumbL, zero);
            Button(b, c, "rightStickPress", BtnThumbR, zero);

            Stick(b, c, "leftStick", AxisX, AxisY, zero);
            bool rightOnRotate = Find(c, FeatureAxis, AxisRX) >= 0 && Find(c, FeatureAxis, AxisRY) >= 0;
            if (rightOnRotate)
            {
                Stick(b, c, "rightStick", AxisRX, AxisRY, zero);
                Trigger(b, c, "leftTrigger", AxisZ, BtnTL2, zero);
                Trigger(b, c, "rightTrigger", AxisRZ, BtnTR2, zero);
            }
            else
            {
                Stick(b, c, "rightStick", AxisZ, AxisRZ, zero);
                Trigger(b, c, "leftTrigger", -1, BtnTL2, zero);
                Trigger(b, c, "rightTrigger", -1, BtnTR2, zero);
            }
            Dpad(b, c, zero);
            return b.Build();
        }

        static void Button(InputControlLayout.Builder b, Feature[] c, string name, int usage, int zero)
        {
            int i = Find(c, FeatureButton, usage);
            b.AddControl(name).WithLayout("Button").WithFormat(InputStateBlock.FormatBit).WithSizeInBits(1)
                .WithByteOffset((uint)(i >= 0 ? c[i].offset : zero)).WithBitOffset((uint)(i >= 0 ? c[i].bit : 0));
        }

        /// An analog trigger rests at -32768: read as 0..1. Its default state is the rest value, so it reads 0 before the first event.
        static void Trigger(InputControlLayout.Builder b, Feature[] c, string name, int axis, int button, int zero)
        {
            int i = axis >= 0 ? Find(c, FeatureAxis, axis) : -1;
            if (i >= 0)
            {
                b.AddControl(name).WithLayout("Button").WithFormat(InputStateBlock.FormatInt).WithSizeInBits(32)
                    .WithByteOffset((uint)c[i].offset)
                    .WithParameters(AxisParams + ",normalize,normalizeMin=-1,normalizeMax=1,normalizeZero=-1")
                    .WithDefaultState(new PrimitiveValue(-32768));
                return;
            }
            Button(b, c, name, button, zero);
        }

        static void Stick(InputControlLayout.Builder b, Feature[] c, string name, int xAxis, int yAxis, int zero)
        {
            int xi = Find(c, FeatureAxis, xAxis), yi = Find(c, FeatureAxis, yAxis);
            int xo = xi >= 0 ? c[xi].offset : zero, yo = yi >= 0 ? c[yi].offset : zero;
            int lo = Math.Min(xo, yo), hi = Math.Max(xo, yo) + 4;
            b.AddControl(name).WithLayout("Stick").WithByteOffset((uint)lo).WithSizeInBits((uint)(hi - lo) * 8);
            b.AddControl(name + "/x").WithFormat(InputStateBlock.FormatInt).WithSizeInBits(32).WithByteOffset((uint)(xo - lo))
                .WithParameters("clamp=1,clampMin=-1,clampMax=1,scale,scaleFactor=65538");
            b.AddControl(name + "/y").WithFormat(InputStateBlock.FormatInt).WithSizeInBits(32).WithByteOffset((uint)(yo - lo))
                .WithParameters("clamp=1,clampMin=-1,clampMax=1,scale,scaleFactor=65538,invert");
            b.AddControl(name + "/up").WithParameters("clamp=1,clampMin=-1,clampMax=0,scale,scaleFactor=65538,invert");
            b.AddControl(name + "/down").WithParameters("clamp=1,clampMin=0,clampMax=1,scale,scaleFactor=65538,invert=false");
            b.AddControl(name + "/left").WithParameters("clamp=1,clampMin=-1,clampMax=0,scale,scaleFactor=65538,invert");
            b.AddControl(name + "/right").WithParameters("clamp=1,clampMin=0,clampMax=1,scale,scaleFactor=65538");
        }

        static void Dpad(InputControlLayout.Builder b, Feature[] c, int zero)
        {
            int xi = Find(c, FeatureHat, Hat0X), yi = Find(c, FeatureHat, Hat0Y);
            int xo = xi >= 0 ? c[xi].offset : zero, yo = yi >= 0 ? c[yi].offset : zero;
            int lo = Math.Min(xo, yo), hi = Math.Max(xo, yo) + 4;
            b.AddControl("dpad").WithLayout("Dpad").WithByteOffset((uint)lo).WithSizeInBits((uint)(hi - lo) * 8);
            void Dir(string dir, int off, int sign) =>
                b.AddControl("dpad/" + dir).WithLayout(HatButtonLayout).WithFormat(InputStateBlock.FormatInt).WithSizeInBits(32).WithBitOffset(0)
                    .WithByteOffset((uint)(off - lo)).WithParameters("sign=" + sign);
            Dir("up", yo, -1);
            Dir("down", yo, 1);
            Dir("left", xo, -1);
            Dir("right", xo, 1);
        }

        const string HatButtonLayout = "ReflexLinuxHatButton";

        /// One direction of a hat: pressed while the hat's int has the given sign. The Input System's own SDL layouts read hats as
        /// normalized ints scaled back up, and a float cannot hold a raw -1 / +1 that way (it reads 0); the sign works for any range.
        public class HatButton : ButtonControl
        {
            public int sign;
            public override unsafe float ReadUnprocessedValueFromState(void* statePtr)
            {
                int v = *(int*)((byte*)statePtr + m_StateBlock.byteOffset);
                return (sign < 0 ? v < 0 : v > 0) ? 1f : 0f;
            }
        }

        static int Find(Feature[] c, int type, int usage)
        {
            for (int i = 0; i < c.Length; i++)
                if (c[i].featureType == type && c[i].usageHint == usage) return i;
            return -1;
        }

        static bool Has(string s, params string[] keys)
        {
            foreach (var k in keys)
                if (s.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static string Sanitize(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            return sb.Length > 0 ? sb.ToString() : "Pad";
        }
    }
}
