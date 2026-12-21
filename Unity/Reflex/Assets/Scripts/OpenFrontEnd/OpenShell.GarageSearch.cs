// The garage's search bars, the track browser's box (OpenShell.Browser.cs: .ou-search) over a list:
//   RIDER        searches every gear type at once: a type's name ("BOOTS") lists all of it, else the brands / models and pieces that match,
//                under their type's heading; a line leads to its styles, a single piece equips / buys from here.
//   a gear type  (HELMET, JERSEY, BOOTS, GOGGLES ...) its brands / models, after the game chips.
//   MY RIDES list the vehicles, with the game / class chips (their counts follow the search).
// Every word typed must be in the card's text (name, brand, styles, author, class, game), case ignored. The text is the level's (GLevel.query):
// it holds while the level is built again (a chip, a buy) and starting a level starts empty. Typing filters at once; Enter / Down goes to the
// first card, Esc clears (then leaves the box), the pad's A on the bar opens the on-screen keyboard, the find key (OuUi.KeyFind) jumps to the bar.
// Test hooks: garage-search (the bar); GarageSetSearch / GarageSearchText.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        public const int GarageSearchMax = 40;
        VisualElement garageSearchRow;
        TextField garageSearchField;

        /// Tests: the search text of the level on show.
        public string GarageSearchText => GTop?.query ?? "";

        /// Tests: types into the level's search bar (as a keyboard would).
        public void GarageSetSearch(string q) { if (garageSearchField != null) garageSearchField.value = q ?? ""; }

        /// The words of a search (lower case); none: no search.
        static string[] GarageSearchWords(string q) => (q ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        /// Every word is in one of the texts.
        static bool GarageSearchHit(string[] words, IEnumerable<string> texts)
        {
            if (words.Length == 0) return true;
            string all = string.Join(" ", texts.Where(t => !string.IsNullOrEmpty(t))).ToLowerInvariant();
            return words.All(w => all.Contains(w));
        }

        /// A gear group's text: the type, the line, its pieces (names, styles) and the game they come from.
        static IEnumerable<string> GarageGroupTexts(GarageGroup g, string typeName)
        {
            yield return typeName; yield return g.title;
            foreach (var i in g.items) { yield return i.title; yield return i.line; yield return GarageGameLabel(GarageGearGame(i)); }
        }

        /// The groups the search leaves.
        List<GarageGroup> GarageSearchGroups(List<GarageGroup> groups, string typeName)
        {
            var words = GarageSearchWords(GTop?.query);
            return words.Length == 0 ? groups : groups.Where(g => GarageSearchHit(words, GarageGroupTexts(g, typeName))).ToList();
        }

        /// The bar, as parent's next row; refill: the list again for the text (the bar itself and the chips stay, the focus in the box with them).
        void GarageSearchBar(VisualElement parent, string placeholder, Action refill)
        {
            var level = GTop;
            var row = OuUi.Div("ou-search ou-gsearch", parent);
            row.name = "garage-search";
            var icon = OuUi.Div("ou-search-icon", row);
            OuUi.Div("ou-search-lens", icon);
            OuUi.Div("ou-search-handle", icon);
            var field = new TextField { maxLength = GarageSearchMax, value = level?.query ?? "" };
            field.AddToClassList("mxa-path");
            field.AddToClassList("ou-search-field");
            field.textEdition.placeholder = placeholder;
            field.textEdition.hidePlaceholderOnFocus = true;
            row.Add(field);
            OuUi.Text(OuUi.KeyFind, "mxa-key ou-search-key" + OuGlyphs.PsFaceClass(OuUi.KeyFind), row);
            garageSearchRow = row; garageSearchField = field;

            field.RegisterValueChangedCallback(e =>
            {
                if (level == null || GTop != level) return;
                level.query = e.newValue ?? "";
                level.focus = null;
                if (garageScroll != null) garageScroll.scrollOffset = Vector2.zero;
                refill();
            });
            field.RegisterCallback<FocusInEvent>(_ => { garageTypeCancel = () => { garageTypeCancel = null; row.Focus(); }; });   // (the pad's B in the box: out of it, not up a level)
            field.RegisterCallback<FocusOutEvent>(_ => garageTypeCancel = null);
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.DownArrow)
                {
                    var first = GarageSearchFirstCard();
                    if (first != null) _nav.Focus(first); else row.Focus();
                    garageTypeEnded = Time.frameCount;
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Escape)
                {
                    if (!string.IsNullOrEmpty(field.value)) field.value = ""; else row.Focus();
                    garageTypeEnded = Time.frameCount;
                    e.StopPropagation();
                }
            }, TrickleDown.TrickleDown);
            field.RegisterCallback<ClickEvent>(e => e.StopPropagation());   // (a click in the box is the box's: the caret stays)
            row.RegisterCallback<ClickEvent>(_ => garageClickFrame = Time.frameCount, TrickleDown.TrickleDown);
            OuUi.Item(row, () =>
            {
                if (Time.frameCount - garageTypeEnded <= 1) return;
                if (OuMenuInput.GamepadLast && garageClickFrame != Time.frameCount)
                    OpenKeyboard("SEARCH", "LETTERS, DIGITS AND SPACES", field.value ?? "", GarageSearchMax, false, true, row, text => field.value = text ?? "", () => GarageHints());
                else field.Q("unity-text-input")?.Focus();
            });
            row.RegisterCallback<FocusInEvent>(_ => { if (garageScroll != null && !OuUi.HoverFocusing) garageScroll.scrollOffset = Vector2.zero; GarageLevelIdle(); });
        }

        /// The find key: into the box.
        void GarageSearchFocus()
        {
            if (garageSearchRow == null || garageSearchRow.panel == null || garageDialog != null || osk != null) return;
            garageSearchRow.Focus();
            if (OuMenuInput.GamepadLast) return;   // (the pad types through A on the bar: the on-screen keyboard)
            garageSearchField?.Q("unity-text-input")?.Focus();
        }

        /// The list's first card under the bar and the chips.
        VisualElement GarageSearchFirstCard()
        {
            if (garageRows == null) return null;
            return garageRows.Query<VisualElement>(className: "mxa-item").ToList()
                .FirstOrDefault(e => e.userData is OuNavItem && e != garageSearchRow && (garageFilters == null || !garageFilters.Contains(e)));
        }

        /// The list made again for the search: every row but the bar and the chips goes, body adds them back.
        void GarageSearchRefill(Action body)
        {
            if (garageRows == null) return;
            for (int i = garageRows.childCount - 1; i >= 0; i--)
                if (garageRows[i] != garageSearchRow && garageRows[i] != garageFilters) garageRows.RemoveAt(i);
            body();
        }

        /// Nothing matches: the text, and the way back to the whole list.
        void GarageSearchEmpty()
        {
            var box = OuUi.Div("ou-gempty", garageRows); box.name = "garage-search-empty";
            OuUi.Text("NO MATCHES", "ou-gempty-title", box);
            OuUi.Text("Nothing here matches “" + (GTop?.query ?? "").Trim() + "”. Try another name, or clear the search.", "mxa-note ou-garage-note ou-gempty-text", box);
            var clear = OuUi.Button("CLEAR SEARCH", "mxa-main-button ou-gempty-clear", () => { if (garageSearchField != null) garageSearchField.value = ""; garageSearchRow?.Focus(); }, box);
            clear.name = "garage-search-clear";
            clear.RegisterCallback<FocusInEvent>(_ => GarageLevelIdle());
        }

        /// RIDER with a search: the gear of every type that matches, under its type's heading.
        void GarageRiderSearchResults()
        {
            var words = GarageSearchWords(GTop?.query);
            int shown = 0;
            foreach (var ty in OpenGarageData.GearTypes())
            {
                var type = ty;
                var groups = OpenGarageData.Groups(OpenGarageData.GearItems(type.id));
                bool all = GarageSearchHit(words, new[] { type.name });
                var hits = all ? groups : groups.Where(g => GarageSearchHit(words, GarageGroupTexts(g, type.name))).ToList();
                if (hits.Count == 0) continue;
                OuTheme.Section(garageRows, type.name.ToUpperInvariant() + "  ·  " + hits.Count);
                GarageGearGroupCards(type.id, type.name, type.factory, hits);
                shown += hits.Count;
            }
            if (shown == 0) GarageSearchEmpty();
        }
    }
}
