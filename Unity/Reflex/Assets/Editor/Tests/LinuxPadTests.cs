using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Reflex.Port.Platform;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;

namespace Reflex.Port.Editor
{
    // Linux pads (Platform/ReflexLinuxPads.cs): SDL joysticks as the Linux player reports them (interface "Linux", 'LJOY' state described by the
    // capabilities JSON) become Gamepads. Synthetic devices in edit mode: an xpad Xbox pad (X button = BTN_X, triggers on Z / RZ), a DualShock 4
    // (buttons by position, PlayStation layout name), a cheap HID pad (right stick on Z / RZ, digital triggers) and a wheel (stays a joystick).
    // Run: Unity -batchmode -projectPath <wt>/Unity/Reflex -executeMethod Reflex.Port.Editor.LinuxPadTests.Verify -quit -logFile <log>
    //      exit code 0 = pass; report in LINUX_PAD_REPORT or <temporaryCachePath>/linux-pads.txt.
    public static class LinuxPadTests
    {
        static readonly StringBuilder report = new StringBuilder();
        static int bad;
        static void Log(string s) { report.AppendLine(s); Debug.Log("[LINUXPAD] " + s); }
        static void Check(bool ok, string what) { if (!ok) bad++; Log((ok ? "ok   " : "FAIL ") + what); }
        static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.02f;

        // Feature types and usages as LinuxSupport.cs numbers them.
        const int Axis = 1, Button = 3, Hat = 4;

        [StructLayout(LayoutKind.Explicit, Size = 36)]
        struct Joy : IInputStateTypeInfo
        {
            [FieldOffset(0)] public int x;
            [FieldOffset(4)] public int y;
            [FieldOffset(8)] public int z;
            [FieldOffset(12)] public int rx;
            [FieldOffset(16)] public int ry;
            [FieldOffset(20)] public int rz;
            [FieldOffset(24)] public int hx;
            [FieldOffset(28)] public int hy;
            [FieldOffset(32)] public int buttons;
            public FourCC format => new FourCC('L', 'J', 'O', 'Y');
        }

        static string F(int type, int usage, int offset, int bit = 0, int size = 4) =>
            $"{{\"featureType\":{type},\"usageHint\":{usage},\"featureSize\":{size},\"offset\":{offset},\"bit\":{bit},\"min\":0,\"max\":0}}";

        // buttons: usage -> bit in the word at 32
        static string Caps(bool rotate, bool hat, params int[] buttons)
        {
            var parts = new System.Collections.Generic.List<string> { F(Axis, 1, 0), F(Axis, 2, 4), F(Axis, 3, 8) };
            if (rotate) { parts.Add(F(Axis, 4, 12)); parts.Add(F(Axis, 5, 16)); }
            parts.Add(F(Axis, 6, 20));
            if (hat) { parts.Add(F(Hat, 12, 24)); parts.Add(F(Hat, 13, 28)); }
            for (int i = 0; i < buttons.Length; i++) parts.Add(F(Button, buttons[i], 32, i, 1));
            return "{\"controls\":[" + string.Join(",", parts) + "]}";
        }

        static InputDevice Add(string manufacturer, string product, string caps) =>
            InputSystem.AddDevice(new InputDeviceDescription { interfaceName = "Linux", deviceClass = "Joystick", manufacturer = manufacturer, product = product, capabilities = caps });

        static void Send(InputDevice d, Joy j) { InputSystem.QueueStateEvent(d, j); InputSystem.Update(); }

        public static void Verify()
        {
            int code = 1;
            var added = new System.Collections.Generic.List<InputDevice>();
            try
            {
                Check(ReflexLinuxPads.Install(force: true), "pad builder installed in front of the SDL builder");
                // usages: A 14, B 15, X 16, Y 17, TL 19, TR 20, TL2 21, TR2 22, Select 23, Start 24, Mode 25, ThumbL 26, ThumbR 27
                int[] xpadButtons = { 14, 15, 16, 17, 19, 20, 23, 24, 25, 26, 27 };

                // 1. Xbox 360 pad through xpad
                var xb = Add("", "Microsoft X-Box 360 pad", Caps(true, true, xpadButtons)); added.Add(xb);
                var pad = xb as Gamepad;
                Check(pad != null, $"Xbox pad is a Gamepad ({xb.layout})");
                Check(xb.layout.StartsWith("ReflexLinuxPad::"), "Xbox pad layout name " + xb.layout);
                if (pad != null)
                {
                    Check(Near(pad.leftTrigger.ReadValue(), 0) && Near(pad.rightTrigger.ReadValue(), 0), $"triggers read 0 before any event ({pad.leftTrigger.ReadValue()}, {pad.rightTrigger.ReadValue()})");
                    // left stick right + up, right stick left, LT full, RT rest, d-pad left + down, A + X (bit 2) + LB + Start (bit 7)
                    Send(xb, new Joy { x = 32767, y = -32768, rx = -32768, ry = 32767, z = 32767, rz = -32768, hx = -1, hy = 1,
                                       buttons = (1 << 0) | (1 << 2) | (1 << 4) | (1 << 7) });
                    var ls = pad.leftStick.ReadValue(); var rs = pad.rightStick.ReadValue();
                    Check(ls.x > 0.6f && ls.y > 0.6f, $"left stick right + up ({ls})");
                    Check(rs.x < -0.6f && rs.y < -0.6f, $"right stick left + down ({rs})");
                    Check(Near(pad.leftTrigger.ReadValue(), 1) && pad.leftTrigger.isPressed, $"LT full ({pad.leftTrigger.ReadValue()})");
                    Check(Near(pad.rightTrigger.ReadValue(), 0), $"RT at rest ({pad.rightTrigger.ReadValue()})");
                    Check(pad.dpad.left.isPressed && pad.dpad.down.isPressed && !pad.dpad.up.isPressed && !pad.dpad.right.isPressed, "d-pad left + down");
                    Check(pad.buttonSouth.isPressed && !pad.buttonEast.isPressed, "A = south");
                    Check(pad.buttonWest.isPressed && !pad.buttonNorth.isPressed, "xpad X (BTN_X) = west");
                    Check(pad.leftShoulder.isPressed && !pad.rightShoulder.isPressed, "LB");
                    Check(pad.startButton.isPressed && !pad.selectButton.isPressed, "Start");
                    Send(xb, new Joy { rz = 32767, z = -32768, hx = 32767, hy = -32768, buttons = (1 << 3) | (1 << 1) | (1 << 10) });
                    Check(pad.dpad.right.isPressed && pad.dpad.up.isPressed && !pad.dpad.left.isPressed && !pad.dpad.down.isPressed, "d-pad right + up from a hat in the +-32768 range");
                    Check(pad.buttonNorth.isPressed && pad.buttonEast.isPressed && !pad.buttonSouth.isPressed, "Y = north, B = east");
                    Check(pad.rightStickButton.isPressed && Near(pad.rightTrigger.ReadValue(), 1) && Near(pad.leftTrigger.ReadValue(), 0), "R3, RT full, LT back to rest");
                    bool listed = false; foreach (var g in Gamepad.all) listed |= g == pad;
                    Check(listed, "listed in Gamepad.all");
                }

                // 2. DualShock 4 through hid-playstation: BTN_NORTH (= BTN_X) is triangle
                int[] dsButtons = { 14, 15, 16, 17, 19, 20, 21, 22, 23, 24, 25, 26, 27 };
                var ds = Add("Sony Interactive Entertainment", "Wireless Controller", Caps(true, true, dsButtons)); added.Add(ds);
                var dpad4 = ds as Gamepad;
                Check(dpad4 != null && ds.layout.Contains("PlayStation"), $"DualShock 4 is a Gamepad with a PlayStation layout name ({ds.layout})");
                if (dpad4 != null)
                {
                    Send(ds, new Joy { z = -32768, rz = -32768, buttons = 1 << 2 });
                    Check(dpad4.buttonNorth.isPressed && !dpad4.buttonWest.isPressed, "DS4 BTN_NORTH = triangle (north)");
                    Send(ds, new Joy { z = -32768, rz = -32768, buttons = 1 << 3 });
                    Check(dpad4.buttonWest.isPressed && !dpad4.buttonNorth.isPressed, "DS4 BTN_WEST = square (west)");
                }

                // 3. Cheap HID pad: no RX / RY, right stick on Z / RZ, TL2 / TR2 digital triggers, no hat
                int[] cheapButtons = { 14, 15, 16, 17, 19, 20, 21, 22, 23, 24 };
                var ch = Add("", "Generic USB Gamepad", Caps(false, false, cheapButtons)); added.Add(ch);
                var cp = ch as Gamepad;
                Check(cp != null, $"cheap pad is a Gamepad ({ch.layout})");
                if (cp != null)
                {
                    Send(ch, new Joy { z = 32767, rz = 32767, buttons = 1 << 7 });
                    var rs = cp.rightStick.ReadValue();
                    Check(rs.x > 0.6f && rs.y < -0.6f, $"cheap pad right stick on Z / RZ ({rs})");
                    Check(cp.rightTrigger.isPressed && !cp.leftTrigger.isPressed, "cheap pad TR2 = right trigger");
                    Check(!cp.dpad.up.isPressed && !cp.dpad.left.isPressed, "cheap pad without a hat: d-pad reads nothing");
                }

                // 4. A wheel: no A / B buttons, stays a joystick (Trigger 1, Thumb 2, Thumb2 3, Top 4)
                string wheelCaps = "{\"controls\":[" + string.Join(",", F(Axis, 1, 0), F(Axis, 2, 4), F(Axis, 3, 8), F(Button, 1, 12, 0, 1), F(Button, 2, 12, 1, 1)) + "]}";
                var wh = Add("Logitech", "G29 Driving Force Racing Wheel", wheelCaps); added.Add(wh);
                Check(!(wh is Gamepad), $"wheel is not a Gamepad ({wh.layout})");

                code = bad == 0 ? 0 : 1;
            }
            catch (Exception e) { Log("FAIL exception " + e); code = 1; }
            finally
            {
                foreach (var d in added) if (d != null && d.added) InputSystem.RemoveDevice(d);
                ReflexLinuxPads.Uninstall();
                Log(bad == 0 && code == 0 ? "PASS" : $"FAILED ({bad})");
                string outPath = Environment.GetEnvironmentVariable("LINUX_PAD_REPORT") ?? Path.Combine(Application.temporaryCachePath, "linux-pads.txt");
                try { File.WriteAllText(outPath, report.ToString()); } catch (Exception) { }
                if (Application.isBatchMode) EditorApplication.Exit(code);
            }
        }
    }
}
