using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;

namespace Reflex.Port.Platform
{
    /// The input devices the game takes: keyboards, pointers (mouse, pen, touch) and gamepads (XInput pads and the HID ones Unity knows as
    /// gamepads: DualShock / DualSense, Switch Pro, ...). Every other device (wheels, pedals, shifters, handbrakes, button boxes, flight sticks:
    /// generic HID joysticks) is left out of the Input System (InputSettings.supportedDevices).
    ///
    /// Why: two players' games crashed natively at the same instruction (UnityPlayer.dll +0x1818ad6, 1.7.0 / Unity 6000.6.1f1 and the
    /// 2026-11-03 w-joincrash build): a heap allocation found an Input System state event header ('STAT') written into freed memory. The
    /// 2026-12-17 dump names the device: 'STAT', 33 bytes, device #20 = HID::Gudsen MOZA SRP pedals (the player also had a T500 shifter and
    /// an MMJOY2 DIY handbrake); w-joincrash's was device 8 with a 40-byte report, also a HID size. Unity's Windows HID code has a record of
    /// crashing on HID devices that do not follow the spec (UUM-59628). Nothing in the game reads those devices (rides, menus and remapping
    /// read <Gamepad> and the keyboard only), so a device the game cannot use is never created: the Input System then sends it no commands
    /// (no enable, no sync on focus change) and drops its events. Only its discovery (one HID descriptor read) still happens.
    /// A player who wants every device back (for a test): -reflexAllInputDevices or REFLEX_ALL_INPUT_DEVICES=1.
    /// On Linux every pad comes in as an SDL joystick: ReflexLinuxPads makes the ones shaped like a pad gamepads.
    public static class ReflexInputDevices
    {
        static readonly string[] s_used = { "Keyboard", "Pointer", "Gamepad" };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Apply()
        {
            bool all = AllDevicesAsked();
            if (ReflexLinuxPads.OnLinux)
                LinuxPads(all);
            if (all)
            {
                Debug.Log("[input] every input device is taken (-reflexAllInputDevices / REFLEX_ALL_INPUT_DEVICES)");
                return;
            }
            try
            {
                InputSystem.onFindLayoutForDevice += NoteUnused;
                InputSystem.settings.supportedDevices = new ReadOnlyArray<string>(s_used);
                Debug.Log("[input] devices taken: " + string.Join(", ", s_used) + " (wheels, pedals and other HID joysticks are left out; -reflexAllInputDevices takes them)");
            }
            catch (Exception e) { Debug.LogWarning("[input] could not limit the input devices: " + e.Message); }
        }

        /// Linux: pads come in as SDL joysticks and were already made as Joysticks when this runs (ReflexLinuxPads). Limiting the devices
        /// first drops them (they stay on the Input System's list of available devices); installing the pad builder then makes the Input
        /// System retry them, as gamepads. With every device asked for, the limit is lifted again afterwards (wheels come back as joysticks).
        static void LinuxPads(bool all)
        {
            try
            {
                InputSystem.settings.supportedDevices = new ReadOnlyArray<string>(s_used);
                ReflexLinuxPads.Install();
                if (all) InputSystem.settings.supportedDevices = new ReadOnlyArray<string>(Array.Empty<string>());
                foreach (var d in InputSystem.devices)
                    if (d is Gamepad) Debug.Log($"[input] pad: {d.displayName} ({d.layout})");
            }
            catch (Exception e) { Debug.LogWarning("[input] Linux pads: " + e.Message); }
        }

        /// A device the game leaves out gets a line, so a report shows what was plugged in (a used one gets "[input] device added").
        static string NoteUnused(ref InputDeviceDescription d, string matchedLayout, InputDeviceExecuteCommandDelegate execute)
        {
            try
            {
                if (!string.IsNullOrEmpty(matchedLayout) && !s_used.Any(u => InputSystem.IsFirstLayoutBasedOnSecond(matchedLayout, u)) &&
                    !(ReflexLinuxPads.OnLinux && ReflexLinuxPads.PadLayoutFor(d) != null))
                    Debug.Log($"[input] device not used: {matchedLayout} ({(string.IsNullOrEmpty(d.interfaceName) ? "-" : d.interfaceName)}, " +
                              $"{(string.IsNullOrEmpty(d.manufacturer) ? "" : d.manufacturer + " ")}{d.product})");
            }
            catch (Exception) { }
            return null;   // no layout chosen here
        }

        static bool AllDevicesAsked()
        {
            if (Environment.GetCommandLineArgs().Any(a => string.Equals(a, "-reflexAllInputDevices", StringComparison.OrdinalIgnoreCase))) return true;
            string env = Environment.GetEnvironmentVariable("REFLEX_ALL_INPUT_DEVICES");
            return !string.IsNullOrEmpty(env) && env != "0";
        }
    }
}
