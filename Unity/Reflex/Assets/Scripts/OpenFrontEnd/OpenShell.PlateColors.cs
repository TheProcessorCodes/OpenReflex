// NAME COLOR / NUMBER COLOR in the OPEN REFLEX garage (GARAGE > RIDER > NAME & NUMBER): the jersey's (or chest protector's) name and number,
// each in a colour or a gradient of the player's own, with or without the gear's outline. The original draws both in grey (0.9 core on a
// 0.1 outline, or the other way round for gear with InvertTextColors: ReflexPlateRaster.Rider); a colour chosen here replaces the core's grey.
//   NAME & NUMBER lists NAME COLOR · GEAR and NUMBER COLOR · GEAR (a chip of the colour or gradient, STOCK when none); A opens the picker:
//     the colour in view (a big chip, its name and #RRGGBB; with a gradient: START or END, the one being edited),
//     STYLE: GRADIENT (OFF / TOP TO BOTTOM / LEFT TO RIGHT), EDITING (START COLOR / END COLOR, with a gradient), OUTLINE (ON / OFF),
//     PRESETS: the rim picker's 24 swatches (RimColors.Presets); A / click wears one,
//     RED / GREEN / BLUE: the rim picker's channel rows (OpenShell.RimPicker.cs: GarageColorChannelRow),
//     STOCK COLOR: back to the gear's own grey (the OUTLINE choice stays), one level up.
//   Every change is saved (ReflexPlateText.NameColorSetting / NumberColorSetting as Content.PlateInk text, the client save) and drawn on the
//   stage's rider at once.
// The race, the online look, the ghosts and the replays read them from the plates' text (ReflexPlateText.Own: not on a pro's gear).
// Names: garage-name-color / garage-number-color (the cards), garage-plate-gradient / -editing / -outline, garage-plate-swatch-<n>,
// garage-rim-r / -g / -b (the channel rows), garage-plate-stock.
using System;
using Reflex.Port.Content;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// Where the picker starts when the gear's own grey is worn (the original's light core).
        static readonly float[] PlateColorFallback = { 230 / 255f, 230 / 255f, 230 / 255f };
        bool plateColorRedrawPending;
        /// With a gradient: the picker edits its END colour (else its START).
        bool plateEditEnd;
        static readonly Texture2D[] s_plateInkChips = new Texture2D[2];

        /// 0: the name, 1: the number.
        static string PlateColorWhat(int which) => which == 1 ? "NUMBER COLOR" : "NAME COLOR";
        static string PlateSpec(int which) => which == 1 ? ReflexPlateText.NumberColorSetting : ReflexPlateText.NameColorSetting;
        static void PlateSpecSave(int which, string a, string b, bool horizontal, bool noOutline)
        {
            string spec = PlateInk.Make(a, b, horizontal, noOutline);
            if (which == 1) ReflexPlateText.NumberColorSetting = spec; else ReflexPlateText.NameColorSetting = spec;
        }
        static float[] HexRgb(string hex) => RimColors.TryParse(hex, out var rgb) ? rgb : null;
        static string ColorWords(string hex)
        {
            var rgb = HexRgb(hex); if (rgb == null) return "STOCK";
            string name = RimColors.Name(rgb);
            return name.StartsWith("#") ? name : name + " #" + hex;
        }
        static string GradientWords(bool horizontal) => horizontal ? "LEFT TO RIGHT" : "TOP TO BOTTOM";

        /// NAME COLOR · GEAR / NUMBER COLOR · GEAR in NAME & NUMBER: the colour or gradient worn (a chip) or STOCK; A opens its picker.
        void GaragePlateColorCard(int which)
        {
            string spec = PlateSpec(which), a = PlateInk.HexA(spec), b = PlateInk.HexB(spec);
            bool noLine = PlateInk.NoOutline(spec);
            string sub = a.Length == 0 ? "STOCK  ·  THE GEAR'S OWN" : b.Length == 0 ? ColorWords(a) : "#" + a + " → #" + b + "  ·  " + GradientWords(PlateInk.Horizontal(spec));
            sub += noLine ? "  ·  NO OUTLINE" : "";
            sub += a.Length == 0 && !noLine ? "  ·  PICK ANY COLOR" : b.Length == 0 ? "  ·  CHANGE IT" : "";   // (a gradient's line is long enough)
            var card = GarageCard(which == 1 ? "garage-number-color" : "garage-name-color", PlateColorWhat(which) + " · GEAR", sub, true, null, () => { plateEditEnd = false; GarageEnter(GKind.PlateColor, which); });
            var chip = OuUi.Div("ou-rim-cardchip", null); chip.pickingMode = PickingMode.Ignore;
            if (b.Length > 0) chip.style.backgroundImage = PlateInkChip(which, HexRgb(a), HexRgb(b), PlateInk.Horizontal(spec));
            else if (a.Length > 0) chip.style.backgroundColor = (Color)RimColors.ToColor32(HexRgb(a));
            else chip.AddToClassList("ou-rim-cardchip-any");
            card.Insert(0, chip);
            card.RegisterCallback<FocusInEvent>(_ => GarageEquippedPreview(OpenGarageStage.Shot.Torso, false));
        }

        /// A gradient card chip (one small texture per text, drawn again in place).
        static Texture2D PlateInkChip(int which, float[] a, float[] b, bool horizontal)
        {
            const int N = 32;
            var t = s_plateInkChips[which];
            if (!t) t = s_plateInkChips[which] = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = "plate ink " + which, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float k = horizontal ? x / (N - 1f) : 1f - y / (N - 1f);   // (texture row 0 is the bottom)
                    px[y * N + x] = RimColors.ToColor32(new[] { a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k, a[2] + (b[2] - a[2]) * k });
                }
            t.SetPixels32(px); t.Apply(false);
            return t;
        }

        /// The picker of the name's (which 0) or the number's (1) colour, gradient and outline.
        bool GaragePlateColorLevel(int which)
        {
            if (which != 0 && which != 1) return false;
            string what = PlateColorWhat(which), spec = PlateSpec(which);
            bool gradient = PlateInk.HexB(spec).Length > 0;
            if (!gradient) plateEditEnd = false;
            rimPick = (float[])(HexRgb(plateEditEnd ? PlateInk.HexB(spec) : PlateInk.HexA(spec)) ?? PlateColorFallback).Clone();
            GarageEquippedPreview(OpenGarageStage.Shot.Torso, false);

            // the colour in view
            var head = OuUi.Div("ou-rim-head", garageRows);
            rimChip = OuUi.Div("ou-rim-chip", head);
            var copy = OuUi.Div("ou-rim-head-copy", head);
            rimName = OuUi.Text("", "ou-rim-name", copy);
            rimHex = OuUi.Text("", "ou-rim-hex", copy);

            // the style
            OuTheme.Section(garageRows, "STYLE");
            var grad = OuUi.Spinner("GRADIENT", () => { string s = PlateSpec(which); return PlateInk.HexB(s).Length == 0 ? "OFF" : GradientWords(PlateInk.Horizontal(s)); }, d =>
            {
                string s = PlateSpec(which), a = PlateInk.HexA(s), b = PlateInk.HexB(s);
                int mode = b.Length == 0 ? 0 : PlateInk.Horizontal(s) ? 2 : 1;
                mode = ((mode + d) % 3 + 3) % 3;
                if (mode == 0) { b = ""; plateEditEnd = false; }
                else
                {
                    if (a.Length == 0) a = RimColors.Hex(PlateColorFallback);
                    if (b.Length == 0)
                    {   // (a first end: the start colour at a third of its brightness, so the gradient shows at once)
                        var ra = HexRgb(a); b = RimColors.Hex(new[] { ra[0] * 0.35f, ra[1] * 0.35f, ra[2] * 0.35f });
                    }
                }
                PlateSpecSave(which, a, b, mode == 2, PlateInk.NoOutline(s));
                GaragePlatesChanged();
                GarageStatus(what + "  ·  GRADIENT " + (mode == 0 ? "OFF" : GradientWords(mode == 2)));
                garageRows.schedule.Execute(() => RebuildGarageLevel("garage-plate-gradient"));   // (EDITING comes and goes)
            }, garageRows);
            grad.name = "garage-plate-gradient";
            grad.RegisterCallback<FocusInEvent>(_ => { GarageRowFocused(grad); GarageStatus("GRADIENT  ·  LEFT / RIGHT: OFF, TOP TO BOTTOM, LEFT TO RIGHT"); });
            if (gradient)
            {
                var edit = OuUi.Spinner("EDITING", () => plateEditEnd ? "END COLOR" : "START COLOR", _ =>
                {
                    plateEditEnd = !plateEditEnd;
                    string s = PlateSpec(which);
                    rimPick = (float[])(HexRgb(plateEditEnd ? PlateInk.HexB(s) : PlateInk.HexA(s)) ?? PlateColorFallback).Clone();
                    PlateColorDraw(which, -1);
                    GarageStatus("EDITING THE " + (plateEditEnd ? "END" : "START") + " COLOR  ·  PRESETS AND RED / GREEN / BLUE CHANGE IT");
                }, garageRows);
                edit.name = "garage-plate-editing";
                edit.RegisterCallback<FocusInEvent>(_ => { GarageRowFocused(edit); GarageStatus("EDITING  ·  WHICH END OF THE GRADIENT THE COLORS BELOW CHANGE"); });
            }
            var line = OuUi.Toggle("OUTLINE", () => !PlateInk.NoOutline(PlateSpec(which)), v =>
            {
                string s = PlateSpec(which);
                PlateSpecSave(which, PlateInk.HexA(s), PlateInk.HexB(s), PlateInk.Horizontal(s), !v);
                GaragePlatesChanged();
                GarageStatus(what + "  ·  OUTLINE " + (v ? "ON" : "OFF"));
            }, garageRows);
            line.name = "garage-plate-outline";
            line.RegisterCallback<FocusInEvent>(_ => { GarageRowFocused(line); GarageStatus("OUTLINE  ·  THE GEAR'S BORDER AROUND THE " + (which == 1 ? "DIGITS" : "LETTERS") + ", OR NONE"); });

            // the swatches
            OuTheme.Section(garageRows, "PRESETS");
            var grid = OuUi.Div("ou-rim-swatches", garageRows);
            rimSwatches.Clear();
            for (int i = 0; i < RimColors.Presets.Length; i++)
            {
                var (name, c) = RimColors.Presets[i];
                var sw = OuUi.Item(OuUi.Div("ou-rim-swatch", grid), () => PlateColorSet(which, RimColors.FromColor32(c), -1));
                sw.name = "garage-plate-swatch-" + i;
                sw.style.backgroundColor = (Color)c;
                OuUi.Div("ou-rim-swatch-on", sw).pickingMode = PickingMode.Ignore;
                sw.RegisterCallback<FocusInEvent>(_ => { GarageRowFocused(sw); GarageStatus("SWATCH  ·  " + name + "  ·  " + OuGlyphs.Retarget(OuUi.KeySubmit).ToUpperInvariant() + " TO USE IT"); });
                rimSwatches.Add((sw, c));
            }

            // the channels
            OuTheme.Section(garageRows, "RED  ·  GREEN  ·  BLUE");
            for (int ch = 0; ch < 3; ch++) GarageColorChannelRow(ch, (c, typing) => PlateColorSet(which, c, typing));

            // back to the gear's own grey
            OuTheme.Section(garageRows, "STOCK");
            var stock = GarageCard("garage-plate-stock", "STOCK COLOR", "BACK TO THE GEAR'S OWN GREY  ·  NO GRADIENT", () =>
            {
                PlateSpecSave(which, "", "", false, PlateInk.NoOutline(PlateSpec(which)));
                plateEditEnd = false;
                GaragePlatesChanged();
                GarageStatus(what + "  ·  STOCK");
                GarageUp();
            });
            stock.RegisterCallback<FocusInEvent>(_ => GarageStatus("STOCK COLOR  ·  THE CUSTOM COLOR AND GRADIENT ARE DROPPED (THE OUTLINE CHOICE STAYS)"));

            GarageNote("Every change is saved and drawn at once. GRADIENT runs from the START color to the END color over the " + (which == 1 ? "number" : "name")
                       + " (EDITING picks which one the colors below change). OUTLINE OFF leaves the gear's border off the " + (which == 1 ? "digits" : "letters") + "."
                       + " LEFT / RIGHT on a color row steps it (hold to go faster); type a number from 0 to 255 in its box, or " + OuGlyphs.Retarget(OuUi.KeySubmit).ToUpperInvariant() + " for the number pad."
                       + " Riding as a pro rider, his gear keeps its own colors.");
            PlateColorDraw(which, -1);
            return true;
        }

        /// The colour in view drawn (RimDraw), with a gradient marked START or END.
        void PlateColorDraw(int which, int typing)
        {
            RimDraw(typing);
            if (rimName != null && PlateInk.HexB(PlateSpec(which)).Length > 0) rimName.text = (plateEditEnd ? "END  ·  " : "START  ·  ") + rimName.text;
        }

        /// The picker's colour changed (typing: the channel whose box is being typed in): saved (the gradient's START or END as EDITING says),
        /// the stage's plates made again (once a frame at most: a dragged slider steps it often), drawn.
        void PlateColorSet(int which, float[] rgb, int typing)
        {
            rimPick = (float[])rgb.Clone();
            string s = PlateSpec(which), a = PlateInk.HexA(s), b = PlateInk.HexB(s), hex = RimColors.Hex(rimPick);
            if (b.Length > 0 && plateEditEnd) b = hex; else a = hex;
            PlateSpecSave(which, a, b, PlateInk.Horizontal(s), PlateInk.NoOutline(s));
            PlateColorDraw(which, typing);
            GarageStatus(PlateColorWhat(which) + (b.Length > 0 ? (plateEditEnd ? "  ·  END" : "  ·  START") : "") + "  ·  " + RimColors.Name(rimPick) + "  ·  SAVED");
            if (plateColorRedrawPending || garageRows == null) { if (garageRows == null) GaragePlatesChanged(); return; }
            plateColorRedrawPending = true;
            garageRows.schedule.Execute(() => { plateColorRedrawPending = false; GaragePlatesChanged(); });
        }
    }
}
