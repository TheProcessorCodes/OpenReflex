// The five tunes under the sliders of VEHICLE TUNING (the garage's page and the race pause's; TuningSlots.cs keeps them):
//
//   [ ALL VEHICLES ] [ KTM 450 ONLY ]   two tabs, the set ridden lit: the five every vehicle shares, or the five only the vehicle at hand
//                                        rides (TuningSlots.Own / SetOwn). A tab switches only when it is pressed (Enter / the pad's A /
//                                        a click), never when the pad, the keys or the mouse only move onto it. No vehicle at hand: no tabs.
//   [ 1 ] [ 2 ] [ 3 ] [ 4 ] [ 5 ]  FIVE TUNES ONLY        five square chips, exactly one of them on: the tune ridden (of the set lit
//                                   THE KTM 450 RIDES     above); beside them a line that always says which five these are (the race pause
//                                                         has no status line). Beside, not under: under, it pushed the garage's TUNE head
//                                                         out of view on opening (the page opens on the first slider).
//   NAME   [ TUNE 2            ]        the selected tune's name: typed in the box (Enter keeps it, Esc drops it), 20 characters
//
// The pad and the keyboard select a tune by moving onto its chip (left / right walk the five; from the name box, up comes back to the
// selected one, so passing through never changes the tune). The mouse only looks when it hovers: it selects with a click. Selecting
// calls picked and the page puts that tune on the vehicle. Down from a tab: the selected chip; up from a chip: the lit tab; up from a tab:
// Above (the page's item over the widget, if any). Pressing a tab calls ownPicked and the page switches the set (SetOwn) and puts its
// selected tune on the vehicle. The page owns the rest: what selecting does and the pad's way to type (padType: the garage's on-screen
// keyboard).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed class OuTuneSlots
    {
        public readonly VisualElement root, nameRow;
        public readonly List<VisualElement> chips = new List<VisualElement>();
        /// The two tabs over the chips (sharedTab: ALL VEHICLES, ownTab: "<label> ONLY") and their row (hidden: no vehicle at hand).
        public readonly VisualElement tabs, sharedTab, ownTab;
        readonly Label ownText, setLine;
        readonly TextField field;
        bool typing;

        /// A tune was chosen (0 .. 4): a chip the pad / the keys moved onto (never the selected one), or one pressed (the selected one too).
        public Action<int> picked;
        /// A tab was pressed (true: the vehicle's own five, false: the shared five; the lit one too): the page switches the set (SetOwn).
        public Action<bool> ownPicked;
        /// The page's item over the widget (up from a tab; up from a chip when there are no tabs). Null: none (the nearest item).
        public VisualElement Above { get => above; set { above = value; Draw(); } }
        VisualElement above;
        /// The pad pressed the name row: it has no keys (null: the box takes the focus as for the keyboard).
        public Action padType;
        /// The name changed.
        public Action renamed;
        /// The frame typing in the box ended: the Enter / Esc that ended it must not also press the row / leave the page.
        public int EndedFrame { get; private set; } = -10;
        public bool Typing => typing;
        /// The selected tune's chip.
        public VisualElement ActiveChip => chips[TuningSlots.Active];
        /// The lit tab (the set ridden); null when there are no tabs (no vehicle at hand). The item the page's Above goes down to.
        public VisualElement ActiveTab => TuningSlots.Key == null ? null : TuningSlots.Own ? ownTab : sharedTab;
        /// Where down from the page's item over the widget goes: the lit tab, else the selected chip.
        public VisualElement Top => ActiveTab ?? ActiveChip;

        /// prefix: the elements' names (prefix + "1" .. "5", prefix + "name").
        public OuTuneSlots(VisualElement parent, string prefix)
        {
            root = OuUi.Div("ou-tslots", parent);
            var sheet = Resources.Load<StyleSheet>(OuUi.ResourceRoot + "OuTune");
            if (sheet) root.styleSheets.Add(sheet);
            // the two tabs: pressed only (no FocusIn choice as the chips have: the pad passing over a tab must not switch the set)
            tabs = OuUi.Div("ou-tslots-tabs", root);
            sharedTab = OuUi.Button("ALL VEHICLES", "ou-chip ou-tslot-tab", () => ownPicked?.Invoke(false), tabs);
            ownTab = OuUi.Button("", "ou-chip ou-tslot-tab ou-tslot-tab-own", () => ownPicked?.Invoke(true), tabs);
            sharedTab.name = prefix + "shared"; ownTab.name = prefix + "own";
            ownText = ownTab.Q<Label>();
            ((OuNavItem)sharedTab.userData).right = ownTab;
            ((OuNavItem)ownTab.userData).left = sharedTab;
            var line = OuUi.Div("ou-tslots-chips", root);
            for (int i = 0; i < TuningSlots.Count; i++)
            {
                int index = i;
                var chip = OuUi.Button((i + 1).ToString(), "ou-chip ou-tslot", () => picked?.Invoke(index), line);
                chip.name = prefix + (i + 1);
                // the pad / the keys moving onto a chip choose it; the mouse passing over it does not (it clicks)
                chip.RegisterCallback<FocusInEvent>(_ => { if (index != TuningSlots.Active && !OuUi.FocusFromHover(chip)) picked?.Invoke(index); });
                chips.Add(chip);
            }
            setLine = OuUi.Text("", "ou-tslots-set", line);   // (the room right of the five: no height of its own)
            for (int i = 0; i < chips.Count; i++)
            {   // left / right walk the five and stop at the ends
                var it = (OuNavItem)chips[i].userData;
                if (i > 0) it.left = chips[i - 1];
                if (i + 1 < chips.Count) it.right = chips[i + 1];
            }

            nameRow = OuUi.Div("mxa-row ou-tslots-name", root);
            nameRow.name = prefix + "name";
            OuUi.Text("NAME", "mxa-row-label", nameRow);
            field = new TextField { maxLength = TuningSlots.MaxName, isDelayed = true };
            field.AddToClassList("mxa-path"); field.AddToClassList("mxa-rider-name"); field.AddToClassList("ou-tslots-field");
            nameRow.Add(field);
            field.RegisterCallback<FocusInEvent>(_ => typing = true);
            field.RegisterCallback<FocusOutEvent>(_ => End(true, false));
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { End(true, true); e.StopPropagation(); }
                else if (e.keyCode == KeyCode.Escape) { End(false, true); e.StopPropagation(); }
            }, TrickleDown.TrickleDown);
            field.RegisterCallback<ClickEvent>(e => e.StopPropagation());   // (a click in the box places the caret: not the row's press)
            OuUi.Item(nameRow, () =>
            {
                if (Time.frameCount - EndedFrame <= 1) return;
                if (OuMenuInput.GamepadLast && padType != null) padType(); else field.Q("unity-text-input")?.Focus();
            });
            Draw();
        }

        void End(bool keep, bool refocus)
        {
            if (!typing) return;
            typing = false; EndedFrame = Time.frameCount;
            if (keep) SetName(field.text);
            else field.SetValueWithoutNotify(TuningSlots.Name(TuningSlots.Active));
            if (refocus) nameRow.Focus();
        }

        /// Names the selected tune (cleaned: letters, digits, spaces, - and _, upper case; an empty name keeps the old one).
        public void SetName(string text)
        {
            int at = TuningSlots.Active; string before = TuningSlots.Name(at);
            TuningSlots.Rename(at, text);
            Draw();
            if (TuningSlots.Name(at) != before) renamed?.Invoke();
        }

        /// The lit tab and the line, the chip that is on and the name in the box, from the vehicle at hand and its selected tune.
        public void Draw()
        {
            int at = TuningSlots.Active;
            bool any = TuningSlots.Key != null, own = any && TuningSlots.Own;
            string label = TuningSlots.Label.Length > 0 ? TuningSlots.Label : "THIS VEHICLE";
            tabs.style.display = setLine.style.display = any ? DisplayStyle.Flex : DisplayStyle.None;
            ownText.text = label + " ONLY"; ownTab.tooltip = ownText.text;
            sharedTab.EnableInClassList("ou-tslot-on", any && !own); ownTab.EnableInClassList("ou-tslot-on", own);
            setLine.text = own ? "FIVE TUNES ONLY THE " + label + " RIDES" : "THE FIVE TUNES EVERY VEHICLE SHARES";
            foreach (var t in new[] { sharedTab, ownTab })
            {   // down: the selected chip (landing on another would choose it); up: the page's item over the widget
                var it = (OuNavItem)t.userData; it.down = ActiveChip; it.up = Above;
            }
            for (int i = 0; i < chips.Count; i++)
            {
                chips[i].EnableInClassList("ou-tslot-on", i == at); chips[i].tooltip = TuningSlots.Name(i);
                var it = (OuNavItem)chips[i].userData; it.down = nameRow; it.up = any ? ActiveTab : Above;
            }
            ((OuNavItem)nameRow.userData).up = chips[at];   // (up from the name: the selected chip, not the nearest one)
            if (!typing) field.SetValueWithoutNotify(TuningSlots.Name(at));
        }
    }
}
