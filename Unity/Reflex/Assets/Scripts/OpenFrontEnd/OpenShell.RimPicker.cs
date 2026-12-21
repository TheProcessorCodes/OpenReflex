// CUSTOM rim colours (issue #50) in the OPEN REFLEX garage:
//   GARAGE > VEHICLE > WHEELS (the wheel set's part type, OpenGarageData.IsRimType) lists CUSTOM first, above the game's black / silver /
//   gold wheel sets (and first in a wheel line's list); an imported Alive bike's RIM COLOR slot lists it first too (RxParts.TakesCustom).
//   A on CUSTOM wears the colour (the one in use, or the one the rims show now) and opens its picker one level down:
//     the colour in view (a big chip, its name and #RRGGBB),
//     PRESETS: 24 swatches (RimColors.Presets); A / click wears one,
//     RED / GREEN / BLUE: a slider each (left / right step it, held faster; drag or click on the bar) and its number in a box: typed with the
//     keyboard (digits, clamped to 0..255, the slider follows while typing), the pad's A opens the on-screen number pad,
//     STOCK COLOR: back to the wheel set's own colour (or the Alive slot's default), one level up.
//   Every change is worn and saved at once (the client save: RimColors / RxParts). On an original bike the stage's rims follow every step live
//   (FeGarage.TintRims: the materials' colour, nothing built again); an Alive bike's rims are a baked map, so its stage is built again once the
//   colour holds still for a moment.
// Names: garage-rim-custom (the CUSTOM card), garage-rim-swatch-<n>, garage-rim-r / -g / -b (the channel rows), garage-rim-stock.
using System;
using System.Linq;
using Reflex.Port.Content;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// The colour the picker shows (0..1).
        float[] rimPick;
        /// The picker's drawn parts (updated by every change).
        VisualElement rimChip; Label rimName, rimHex;
        readonly VisualElement[] rimThumbs = new VisualElement[3], rimTracks = new VisualElement[3];
        readonly TextField[] rimFields = new TextField[3];
        readonly System.Collections.Generic.List<(VisualElement swatch, Color32 c)> rimSwatches = new System.Collections.Generic.List<(VisualElement, Color32)>();
        static readonly Texture2D[] s_rimRamps = new Texture2D[3];
        int rimAliveTicket;   // (an Alive bike's rebuild waits for the colour to hold still: the newest change's ticket wins)

        static readonly float[] RimFallback = { 190 / 255f, 192 / 255f, 196 / 255f };   // (silver: when nothing tells the rims' colour)
        static readonly string[] RimChannelNames = { "RED", "GREEN", "BLUE" };

        // ------------------------------------------------------------------------------------------------ the CUSTOM card

        /// CUSTOM, first in the wheel set's list: an original bike's (type: its part type) or an Alive bike's rim colour slot (type: RxSlotBase +
        /// the slot's index; bike / slot given).
        void GarageRimCustomCard(int type, string section, string factory, RxModBike bike = null, RxPartSlot slot = null)
        {
            int model = OpenGarageData.EquippedModel;
            float[] worn = slot != null ? (RxParts.Chosen(bike, slot) is RxPartOption o && o.custom ? o.rgb : null) : RimColors.Get(model);
            string sub = worn != null ? RimColors.Name(worn) + (RimColors.Name(worn).StartsWith("#") ? "" : "  ·  #" + RimColors.Hex(worn)) + "  ·  CHANGE IT"
                                      : "ANY COLOR  ·  24 SWATCHES OR RED / GREEN / BLUE";
            var card = GarageCard("garage-rim-custom", "CUSTOM", sub, true, null, () =>
            {
                if (OpenGarageData.Pro) return;
                if (worn == null) RimWear(type, RimStart(bike, slot), true);   // (CUSTOM is worn from the moment it is chosen: the colour the rims show now)
                GarageEnter(GKind.RimPicker, type);
            }, worn != null ? ("EQUIPPED", "good") : default);
            var chip = OuUi.Div("ou-rim-cardchip", null); chip.pickingMode = PickingMode.Ignore;
            if (worn != null) chip.style.backgroundColor = (Color)RimColors.ToColor32(worn); else chip.AddToClassList("ou-rim-cardchip-any");
            card.Insert(0, chip);
            card.RegisterCallback<FocusInEvent>(_ =>
            {
                GaragePartEquippedPreview(factory, false);
                GarageRimSubject(section, worn, worn != null);
            });
        }

        /// The colour CUSTOM starts from: the Alive slot's colour worn, else the colour the stage's rims show, else silver.
        float[] RimStart(RxModBike bike, RxPartSlot slot)
        {
            if (slot != null && RxParts.Chosen(bike, slot)?.rgb is float[] a) return (float[])a.Clone();
            var shown = garagePreview?.RimColorShown();
            return shown ?? (float[])RimFallback.Clone();
        }

        /// The stage's title block for the custom colour.
        void GarageRimSubject(string section, float[] rgb, bool equipped)
        {
            if (garageMake == null) return;
            GarageSubject(OpenGarageData.EquippedModel, OpenGarageData.Equipped);
            garageBadges.Clear();
            garageMake.text = "CUSTOM RIMS";
            garageModelName.text = rgb != null ? RimColors.Name(rgb) : "ANY COLOR";
            OuUi.Text(section, "ou-badge", garageBadges);
            if (equipped) OuUi.Text("EQUIPPED", "ou-badge ou-badge-dark", garageBadges);
            if (rgb != null) OuUi.Text("#" + RimColors.Hex(rgb), "ou-badge", garageBadges);
        }

        // ------------------------------------------------------------------------------------------------ the picker level

        bool GarageRimPickerLevel(int type)
        {
            if (OpenGarageData.Pro) return false;
            int model = OpenGarageData.EquippedModel, vehicle = OpenGarageData.Equipped;
            RxModBike bike = null; RxPartSlot slot = null; string section, factory;
            if (type >= RxSlotBase)
            {
                bike = GarageRxBike(model); int index = type - RxSlotBase;
                if (bike == null || index < 0 || index >= bike.slots.Count || !RxParts.TakesCustom(bike.slots[index])) return false;
                slot = bike.slots[index]; section = slot.name; factory = slot.id;
            }
            else
            {
                if (!OpenGarageData.IsRimType(type)) return false;
                var ty = GarageListedPartTypes(vehicle, model).FirstOrDefault(t => t.id == type);
                if (ty.name == null) return false;
                section = ty.name; factory = ty.factory;
            }
            var worn = slot != null ? (RxParts.Chosen(bike, slot) is RxPartOption o && o.custom ? o.rgb : null) : RimColors.Get(model);
            rimPick = (float[])(worn ?? RimStart(bike, slot)).Clone();
            if (worn == null) RimWear(type, rimPick, true);   // (the level reached another way than the card: CUSTOM is worn here too)

            // the stage: the bike as it is worn, the wheels framed
            if (slot != null) GarageRimAliveStage(model, vehicle, factory);
            else GaragePartEquippedPreview(factory, true);
            GarageRimSubject(section, rimPick, true);

            // the colour in view
            var head = OuUi.Div("ou-rim-head", garageRows);
            rimChip = OuUi.Div("ou-rim-chip", head);
            var copy = OuUi.Div("ou-rim-head-copy", head);
            rimName = OuUi.Text("", "ou-rim-name", copy);
            rimHex = OuUi.Text("", "ou-rim-hex", copy);

            // the swatches
            OuTheme.Section(garageRows, "PRESETS");
            var grid = OuUi.Div("ou-rim-swatches", garageRows);
            rimSwatches.Clear();
            for (int i = 0; i < RimColors.Presets.Length; i++)
            {
                var (name, c) = RimColors.Presets[i];
                var sw = OuUi.Item(OuUi.Div("ou-rim-swatch", grid), () => RimSet(type, RimColors.FromColor32(c), -1));
                sw.name = "garage-rim-swatch-" + i;
                sw.style.backgroundColor = (Color)c;
                OuUi.Div("ou-rim-swatch-on", sw).pickingMode = PickingMode.Ignore;
                sw.RegisterCallback<FocusInEvent>(_ => { GarageRowFocused(sw); GarageStatus("SWATCH  ·  " + name + "  ·  " + OuGlyphs.Retarget(OuUi.KeySubmit).ToUpperInvariant() + " TO USE IT"); });
                rimSwatches.Add((sw, c));
            }

            // the channels
            OuTheme.Section(garageRows, "RED  ·  GREEN  ·  BLUE");
            for (int ch = 0; ch < 3; ch++) GarageColorChannelRow(ch, (c, typing) => RimSet(type, c, typing));

            // back to the wheel set's own colour
            OuTheme.Section(garageRows, "STOCK");
            string stockName = slot != null ? (slot.Default?.Title ?? "STOCK").ToUpperInvariant() : GarageItemName(OpenGarageData.PartItems(model, vehicle, type).FirstOrDefault(i => i.id == OpenGarageData.EquippedPart(vehicle, type)));
            var stock = GarageCard("garage-rim-stock", "STOCK COLOR", "BACK TO THE WHEELS' OWN COLOR  ·  " + stockName, () =>
            {
                if (slot != null) { if (slot.Default != null) RxParts.Set(bike, slot.Default); }
                else RimColors.Clear(model);
                garageShownKey = null;
                GarageStatus("RIMS  ·  STOCK COLOR");
                GarageUp();
            });
            stock.RegisterCallback<FocusInEvent>(_ => GarageStatus("STOCK COLOR  ·  THE CUSTOM COLOR IS DROPPED"));

            GarageNote("Every change is worn and saved at once" + (slot != null ? " (the bike is drawn again when the color holds still)." : ".")
                       + " LEFT / RIGHT on a color row steps it (hold to go faster); type a number from 0 to 255 in its box, or " + OuGlyphs.Retarget(OuUi.KeySubmit).ToUpperInvariant() + " for the number pad."
                       + (slot == null ? " Picking a black, silver or gold wheel set in the list above goes back to its own color." : ""));
            RimDraw(-1);
            return true;
        }

        /// One channel's row: its name, ‹ the bar (the channel's ramp with the other two as they are, a thumb where it sits) ›, its number box.
        /// set: the picker's colour changed (rimPick with this channel stepped; typing: the channel whose box is being typed in, else -1). Shared
        /// by the rim picker and the jersey's NAME / NUMBER COLOR (OpenShell.PlateColors.cs).
        void GarageColorChannelRow(int ch, Action<float[], int> set)
        {
            var row = OuUi.Div("mxa-row ou-rimc-row", garageRows);
            row.name = "garage-rim-" + "rgb"[ch];
            OuUi.Text(RimChannelNames[ch], "mxa-row-label ou-rimc-label", row);
            var right = OuUi.Div("mxa-row-value ou-rimc-value", row);
            var prev = OuUi.Text("‹", "mxa-arrow", right);
            var track = OuUi.Div("ou-rimc-track", right);
            var thumb = OuUi.Div("ou-rimc-thumb", track); thumb.pickingMode = PickingMode.Ignore;
            var next = OuUi.Text("›", "mxa-arrow", right);
            var field = new TextField { value = "0", maxLength = 3 };
            field.AddToClassList("mxa-path"); field.AddToClassList("mxa-rider-name"); field.AddToClassList("ou-gnumber"); field.AddToClassList("ou-rimc-field");
            right.Add(field);
            rimTracks[ch] = track; rimThumbs[ch] = thumb; rimFields[ch] = field;
            field.RegisterCallback<ClickEvent>(e => e.StopPropagation());   // (a click in the box is the box's: the row's click would take the focus from it)
            bool typing = false; float last = -10f; int streak = 0;

            int Value() => Ch(RimColors.ToColor32(rimPick), ch);
            void SetValue(int v)
            {
                v = Mathf.Clamp(v, 0, 255);
                var c = (float[])rimPick.Clone(); c[ch] = v / 255f;
                set(c, typing ? ch : -1);
            }
            void Step(int d)
            {
                // holding left / right speeds up: 1, then 5 after a dozen steps, then 15
                float now = Time.unscaledTime; streak = now - last < 0.45f ? streak + 1 : 0; last = now;
                int step = streak > 30 ? 15 : streak > 12 ? 5 : 1;
                SetValue(Value() + d * step);
            }
            void End(bool keep, bool refocus)
            {
                if (!typing) return;
                typing = false; garageTyping = null; garageTypeCancel = null; garageTypeEnded = Time.frameCount;
                if (keep && ParseChannel(field.value) is int n && n != Value()) SetValue(n);
                field.SetValueWithoutNotify(Value().ToString());   // (clamped / emptied / dropped: the box shows the number that holds)
                GarageHints();
                if (refocus) row.Focus();
            }
            // digits only; the slider and the rims follow while typing (clamped to 0..255)
            field.RegisterValueChangedCallback(e =>
            {
                string digits = new string((e.newValue ?? "").Where(char.IsDigit).ToArray());
                if (digits != e.newValue) field.SetValueWithoutNotify(digits);
                if (typing && ParseChannel(digits) is int n && n != Value()) SetValue(n);
            });
            field.RegisterCallback<FocusInEvent>(_ =>
            {
                if (typing) return;
                typing = true; garageTyping = row; garageTypeCancel = () => End(false, true);
                Hints((OuUi.KeySubmit, "KEEP"), (OuUi.KeyCancel, "CANCEL"));
                field.schedule.Execute(() => { if (typing) field.SelectAll(); }).ExecuteLater(1);
            });
            field.RegisterCallback<FocusOutEvent>(_ => End(true, false));
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { End(true, true); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.Escape) { End(false, true); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            prev.pickingMode = next.pickingMode = PickingMode.Position;
            prev.RegisterCallback<ClickEvent>(e => { OuSound.Play("LeftRight"); Step(-1); e.StopPropagation(); });
            next.RegisterCallback<ClickEvent>(e => { OuSound.Play("LeftRight"); Step(+1); e.StopPropagation(); });
            // the bar: a click or a drag sets the number where the pointer is
            track.pickingMode = PickingMode.Position;
            bool dragging = false;
            void FromPointer(Vector2 local) { float w = track.resolvedStyle.width; if (w > 1f) SetValue(Mathf.RoundToInt(Mathf.Clamp01(local.x / w) * 255f)); }
            track.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; End(true, false); row.Focus(); dragging = true; track.CapturePointer(e.pointerId); FromPointer(e.localPosition); e.StopPropagation(); });
            track.RegisterCallback<PointerMoveEvent>(e => { if (dragging && track.HasPointerCapture(e.pointerId)) FromPointer(e.localPosition); });
            track.RegisterCallback<PointerUpEvent>(e => { if (!dragging) return; dragging = false; if (track.HasPointerCapture(e.pointerId)) track.ReleasePointer(e.pointerId); e.StopPropagation(); });
            track.RegisterCallback<ClickEvent>(e => e.StopPropagation());
            // the pad's A: the on-screen number pad (left / right still step the number); Enter / a click: the box
            void PadType()
            {
                End(true, false);
                OpenKeyboard(RimChannelNames[ch], "0 TO 255", Value().ToString(), 3, true, false, row, text =>
                {
                    if (ParseChannel(text) is int n && n != Value()) SetValue(n);
                    field.SetValueWithoutNotify(Value().ToString());
                    GarageHints();
                }, () => GarageHints());
            }
            row.RegisterCallback<ClickEvent>(_ => garageClickFrame = Time.frameCount, TrickleDown.TrickleDown);
            OuUi.Item(row, () =>
            {
                if (Time.frameCount - garageTypeEnded <= 1) return;
                if (OuMenuInput.GamepadLast && garageClickFrame != Time.frameCount) PadType(); else field.Q("unity-text-input")?.Focus();
            }, Step);
            row.RegisterCallback<FocusInEvent>(_ => { GarageRowFocused(row); GarageStatus(RimChannelNames[ch] + "  ·  LEFT / RIGHT TO STEP  ·  TYPE 0 TO 255"); });
        }

        static int Ch(Color32 c, int ch) => ch == 0 ? c.r : ch == 1 ? c.g : c.b;

        /// A typed channel: digits only, clamped to 0..255 (null: no digit).
        internal static int? ParseChannel(string text)
        {
            string digits = new string((text ?? "").Where(char.IsDigit).ToArray());
            if (digits.Length == 0) return null;
            return digits.Length > 3 ? 255 : Mathf.Clamp(int.Parse(digits), 0, 255);
        }

        // ------------------------------------------------------------------------------------------------ a change

        /// The picker's colour changed (typing: the channel whose box is being typed in, its text is left alone): worn, saved, drawn.
        void RimSet(int type, float[] rgb, int typing)
        {
            rimPick = (float[])rgb.Clone();
            RimWear(type, rimPick, false);
            RimDraw(typing);
            GarageStatus("RIMS  ·  " + RimColors.Name(rimPick) + "  ·  SAVED");
        }

        /// Wears a colour: an original bike's model (RimColors, the stage's rims at once) or an Alive bike's slot (RxParts, its stage built
        /// again once the colour holds still; at once: now).
        void RimWear(int type, float[] rgb, bool now)
        {
            int model = OpenGarageData.EquippedModel;
            if (type < RxSlotBase)
            {
                RimColors.Set(model, rgb);
                garagePreview?.TintRims(rgb);
                return;
            }
            var bike = GarageRxBike(model); int index = type - RxSlotBase;
            if (bike == null || index < 0 || index >= bike.slots.Count) return;
            var slot = bike.slots[index]; var c = (float[])rgb.Clone();
            int ticket = ++rimAliveTicket;
            void Apply()
            {
                if (ticket != rimAliveTicket || GarageRxBike(OpenGarageData.EquippedModel) != bike) return;
                RxParts.SetCustom(bike, slot, c);
                if (GTop?.kind == GKind.RimPicker) GarageRimAliveStage(model, OpenGarageData.Equipped, slot.id);
            }
            if (now || garageRows == null) Apply(); else garageRows.schedule.Execute(Apply).ExecuteLater(300);
        }

        /// An Alive bike's stage as its parts are worn now (the rim slot's custom colour baked in).
        void GarageRimAliveStage(int model, int vehicle, string slotId)
        {
            var parts = OpenGarageData.EquippedPartIds(vehicle);
            var bike = GarageRxBike(model);
            GarageShow("rxpart:" + model + ":" + string.Join(",", parts) + ":" + RxParts.Signature(RxParts.Chosen(bike)), () => (OpenGarageData.BikeWithPart(model, parts, -1), null, false), PartShot(slotId), false);
        }

        /// The picker's parts in the colour now (skip: a channel's box being typed in keeps its text).
        void RimDraw(int skip)
        {
            if (rimPick == null) return;
            var c = RimColors.ToColor32(rimPick);
            if (rimChip != null) rimChip.style.backgroundColor = (Color)c;
            if (rimName != null) rimName.text = RimColors.Name(rimPick);
            if (rimHex != null) rimHex.text = "#" + RimColors.Hex(c) + "   R " + c.r + "  G " + c.g + "  B " + c.b;
            foreach (var (sw, sc) in rimSwatches) sw.EnableInClassList("ou-rim-swatch-picked", sc.r == c.r && sc.g == c.g && sc.b == c.b);
            for (int ch = 0; ch < 3; ch++)
            {
                if (rimThumbs[ch] != null) rimThumbs[ch].style.left = Length.Percent(Ch(c, ch) / 255f * 100f);
                if (rimFields[ch] != null && ch != skip) rimFields[ch].SetValueWithoutNotify(Ch(c, ch).ToString());
                if (rimTracks[ch] != null) rimTracks[ch].style.backgroundImage = RimRamp(ch, c);
            }
        }

        /// The bar of a channel: from 0 to 255 in that channel, the other two as they are (one texture per channel, redrawn in place).
        static Texture2D RimRamp(int ch, Color32 c)
        {
            var t = s_rimRamps[ch];
            if (!t) t = s_rimRamps[ch] = new Texture2D(256, 1, TextureFormat.RGBA32, false) { name = "rim ramp " + ch, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            var px = new Color32[256];
            for (int i = 0; i < 256; i++) px[i] = new Color32(ch == 0 ? (byte)i : c.r, ch == 1 ? (byte)i : c.g, ch == 2 ? (byte)i : c.b, 255);
            t.SetPixels32(px); t.Apply(false);
            return t;
        }
    }
}
