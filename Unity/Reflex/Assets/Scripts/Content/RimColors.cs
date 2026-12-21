// CUSTOM rim colours (issue #50: more than the game's black / silver / gold rims). GARAGE > VEHICLE > WHEELS lists CUSTOM first; its picker
// (OpenFrontEnd/OpenShell.RimPicker.cs) sets any colour on the rims of the wheel set the bike wears.
//
// How the colour reaches the rims: a custom colour is BikeSpec.rimColor, which ReflexBikeModel puts on every rim material it builds:
//   * the motocross rims (every MX wheel set: MX_Wheels / HR_MX_Wheels, MX_Rim_Stock, MX_Rim_Excel_Black_Silver ...) are drawn by
//     Template_MX_Wheel_Fnl, which has NO colour constant: the colour is painted into the wheel set's diffuse map (albedo = the map, then
//     mud). So the map is repainted: VehicleCatalog.RimTinted keeps the rim profile's shading (each texel's brightness against the
//     profile's mean) in the custom colour; the hub half of the map stays the wheel set's;
//   * Template_Vehicle_Wheel_FNL (and its garage twin _UI_FNL) colours its rim with the constant usr_wheel_color (albedo = x^2 c + y (1 - x)
//     of the combo map's x / y): that constant is set.
// An imported MX vs ATV Alive bike colours its rims with its RIM COLOR slot instead (Content/RxParts.cs: a "custom:RRGGBB" option of that slot).
//
// The choice: per vehicle model in the client save (save.json), "RimColor.<VehicleModelId>" = "RRGGBB" (hex, sRGB 0..255 per channel; ""
// or no key: the wheel set's own colour). Equipping any stock wheel set clears it (OpenGarageData.EquipPart). An old save has no key: stock.
// The player's own bike gets it through BikeMods.ForPlayer (the garage, the menu world's hero, the race); a pro rider's bike never does.
// Online: the look carries it as "rim": "RRGGBB" (optional; an older game drops it and draws the wheel set's own colour).
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Reflex.Port.Content
{
    public static class RimColors
    {
        public const string KeyPrefix = "RimColor.";
        /// The material constant the rim programs colour the rim with.
        public const string Constant = "usr_wheel_color";
        /// Bumped by every change (the garage's preview keys).
        public static int Version { get; private set; }

        /// The picker's swatches (sRGB 0..255).
        public static readonly (string name, Color32 c)[] Presets =
        {
            ("BLACK", new Color32(18, 18, 20, 255)), ("GUNMETAL", new Color32(70, 74, 80, 255)), ("SILVER", new Color32(190, 192, 196, 255)), ("WHITE", new Color32(245, 245, 245, 255)),
            ("GOLD", new Color32(212, 170, 60, 255)), ("BRONZE", new Color32(170, 110, 50, 255)), ("COPPER", new Color32(184, 115, 70, 255)), ("BROWN", new Color32(100, 65, 35, 255)),
            ("RED", new Color32(200, 30, 30, 255)), ("DARK RED", new Color32(120, 15, 20, 255)), ("ORANGE", new Color32(245, 120, 20, 255)), ("YELLOW", new Color32(245, 210, 30, 255)),
            ("LIME", new Color32(150, 220, 40, 255)), ("GREEN", new Color32(30, 150, 60, 255)), ("DARK GREEN", new Color32(20, 80, 40, 255)), ("TEAL", new Color32(0, 150, 140, 255)),
            ("CYAN", new Color32(40, 200, 230, 255)), ("SKY BLUE", new Color32(90, 160, 240, 255)), ("BLUE", new Color32(30, 80, 210, 255)), ("NAVY", new Color32(20, 30, 90, 255)),
            ("PURPLE", new Color32(120, 50, 180, 255)), ("MAGENTA", new Color32(210, 40, 160, 255)), ("PINK", new Color32(245, 130, 180, 255)), ("TAN", new Color32(200, 170, 120, 255)),
        };

        // ------------------------------------------------------------------------------------------------ the colour as text

        /// "RRGGBB" of a colour (0..1 per channel).
        public static string Hex(float[] rgb) => rgb == null || rgb.Length < 3 ? "" : Hex(ToColor32(rgb));
        public static string Hex(Color32 c) => c.r.ToString("X2") + c.g.ToString("X2") + c.b.ToString("X2");

        /// "RRGGBB" (a leading '#' allowed) to 0..1 per channel; false for anything else.
        public static bool TryParse(string s, out float[] rgb)
        {
            rgb = null;
            if (string.IsNullOrEmpty(s)) return false;
            s = s.Trim(); if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
            rgb = new[] { ((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f };
            return true;
        }

        public static Color32 ToColor32(float[] rgb) => rgb == null || rgb.Length < 3 ? new Color32(0, 0, 0, 255)
            : new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(rgb[0] * 255f), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(rgb[1] * 255f), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(rgb[2] * 255f), 0, 255), 255);
        public static float[] FromColor32(Color32 c) => new[] { c.r / 255f, c.g / 255f, c.b / 255f };

        /// The name of a swatch of this exact colour, else "#RRGGBB".
        public static string Name(float[] rgb)
        {
            var c = ToColor32(rgb);
            foreach (var p in Presets) if (p.c.r == c.r && p.c.g == c.g && p.c.b == c.b) return p.name;
            return "#" + Hex(c);
        }

        // ------------------------------------------------------------------------------------------------ the choice

        static string Key(int vehicleModelId) => KeyPrefix + vehicleModelId;

        /// The custom rim colour chosen for a vehicle model (0..1), null: the wheel set's own.
        public static float[] Get(int vehicleModelId)
        {
            if (vehicleModelId < 0) return null;
            return TryParse(Options.ReflexSave.GetString(Key(vehicleModelId), ""), out var rgb) ? rgb : null;
        }
        public static bool Has(int vehicleModelId) => Get(vehicleModelId) != null;

        /// Sets the model's custom rim colour (written to the save within a second: ReflexSave's own flush; Flush() at once).
        public static void Set(int vehicleModelId, float[] rgb)
        {
            if (vehicleModelId < 0 || rgb == null || rgb.Length < 3) return;
            string hex = Hex(rgb);
            if (Options.ReflexSave.GetString(Key(vehicleModelId), "") == hex) return;
            Options.ReflexSave.SetString(Key(vehicleModelId), hex);
            Version++;
        }

        /// Back to the wheel set's own colour.
        public static void Clear(int vehicleModelId)
        {
            if (vehicleModelId < 0 || Options.ReflexSave.GetString(Key(vehicleModelId), "").Length == 0) return;
            Options.ReflexSave.SetString(Key(vehicleModelId), ""); Options.ReflexSave.Save();
            Version++;
        }

        /// Writes the save file now (the picker closing).
        public static void Flush() => Options.ReflexSave.Save();

        /// Whether the player rides as a pro rider now (his bike is the pro's own: no custom colour).
        static bool RidingPro => (ReflexProfile.Current?.T("PlayerRider").Int("LastRiderId", 0, 0) ?? 0) > 0;

        /// The player's own bike with the custom rim colour chosen for its model (the spec itself when none, or a pro rides).
        public static BikeSpec Over(BikeSpec spec)
        {
            if (spec == null || spec.rimColor != null || spec.vehicleModelId < 0 || RidingPro) return spec;
            var rgb = Get(spec.vehicleModelId); if (rgb == null) return spec;
            var s = spec.Clone(); s.rimColor = rgb;
            return s;
        }

        /// The look's "rim" value for the player's own vehicle of a model ("RRGGBB"), null: none (no custom colour, or a pro rides).
        public static string LookValue(int vehicleModelId)
        {
            if (RidingPro) return null;
            var rgb = Get(vehicleModelId);
            return rgb == null ? null : Hex(rgb);
        }

        /// Another rider's look: its "rim" over the bike built from its ids (the spec itself without one).
        public static BikeSpec FromLook(BikeSpec spec, string rim)
        {
            if (spec == null || !TryParse(rim, out var rgb)) return spec;
            var s = spec.Clone(); s.rimColor = rgb;
            return s;
        }

        // ------------------------------------------------------------------------------------------------ on the materials

        /// The colour on a built material when it is a rim's: a motocross rim's diffuse map repainted (VehicleCatalog.RimTinted), else the
        /// constant usr_wheel_color of a program that declares it (its w stays). live: the garage picker's step (the repainted map is the
        /// material's own, the previous step's is freed); else a bike's build (the map is cached for every bike in that colour).
        public static void Apply(Material m, float[] rgb, bool live = false)
        {
            if (!m || rgb == null || rgb.Length < 3) return;
            var rim = VehicleCatalog.RimOf(m);
            if (rim != null)
            {
                var tex = rim.catalog.RimTinted(rim.tex, rgb, !live);
                if (!tex) return;
                m.SetTexture("_Tex" + rim.slot, tex);
                if (rim.live && rim.live != tex) UnityEngine.Object.Destroy(rim.live);
                rim.live = live ? tex : null;
                return;
            }
            if (!ReflexObjectShading.Declares(m, Constant)) return;
            var v = m.GetVector(Constant);
            m.SetVector(Constant, new Vector4(rgb[0], rgb[1], rgb[2], v.w));
        }

        /// The colour on every rim material of a built bike (the garage's live preview while the picker moves).
        public static void Apply(ReflexBikeModel bike, float[] rgb)
        {
            if (bike == null || rgb == null) return;
            foreach (var m in Materials(bike)) Apply(m, rgb, true);
        }

        /// Whether a built bike has a rim the colour can reach (a motocross rim map or usr_wheel_color).
        public static bool HasRims(ReflexBikeModel bike)
        {
            if (bike == null) return false;
            foreach (var m in Materials(bike)) if (VehicleCatalog.RimOf(m) != null || ReflexObjectShading.Declares(m, Constant)) return true;
            return false;
        }

        /// The rim colour a built bike shows (a motocross rim map's profile, mean; else the first usr_wheel_color), null: it has no rim material.
        public static float[] Current(ReflexBikeModel bike)
        {
            if (bike == null) return null;
            foreach (var m in Materials(bike))
            {
                var rim = VehicleCatalog.RimOf(m);
                if (rim != null && rim.catalog.RimMean(rim.tex) is float[] mean) return mean;
                if (ReflexObjectShading.Declares(m, Constant)) { var v = m.GetVector(Constant); return new[] { Mathf.Clamp01(v.x), Mathf.Clamp01(v.y), Mathf.Clamp01(v.z) }; }
            }
            return null;
        }

        static IEnumerable<Material> Materials(ReflexBikeModel bike)
        {
            var seen = new HashSet<Material>();
            foreach (var root in new[] { bike.chassis ? bike.chassis.transform : null, bike.frontWheel, bike.rearWheel })
            {
                if (!root) continue;
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                        if (m && seen.Add(m)) yield return m;
            }
        }
    }
}
