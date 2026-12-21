// EXPANDED CAREER pages (spec 5), in the career kit's look (OuCareerKit, OuCareer.uss + OuCareerEx.uss):
//   ShowCareerModes      the hub's CAREER: REFLEX (the original career, untouched), COMBINED, FOCUSED, CUSTOM. Without a raceable Alive or
//                        Untamed track the last three are greyed (focusable, pressing plays the Locked sound) with the line to import them and
//                        a GAME LIBRARY button; coming back from the library looks again.
//   ShowCareerExFocused  FOCUSED's game and discipline picker (OpenShell.CareerEx.Pickers.cs), ShowCareerExCustom CUSTOM's track picker (same)
//   ShowCareerExHub      a variant's championships, rounds, standings, START / EDIT TRACKS / RESET (OpenShell.CareerEx.Hub.cs)
//   ShowCareerExRoundCard a settled round: place, points, prize, standings; the season's medal and bonus after its last round (same)
// Names (tests): careerex-modes, careerex-mode-{reflex|combined|focused|custom}, careerex-modes-locked-note, careerex-modes-library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Reflex.Port.Content;
using Reflex.Port.RxCore;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        static StyleSheet s_careerExSheet;
        static void CareerExSheet(VisualElement e)
        {
            if (!s_careerExSheet) s_careerExSheet = Resources.Load<StyleSheet>(OuUi.ResourceRoot + "OuCareerEx");
            if (s_careerExSheet && e != null && !e.styleSheets.Contains(s_careerExSheet)) e.styleSheets.Add(s_careerExSheet);
        }

        /// An expanded career page's frame: the career stage, the top row (eyebrow and title, a note, the credits), the page's root for the
        /// middle and the bottom row with the plaque. The backdrop (a track's picture) shows through a veil instead of the stage's vignette.
        VisualElement CareerExFrame(string pageName, string eyebrow, string title, string plaque, Texture2D backdrop, out Label titleLabel, out Label note, out VisualElement bottom)
        {
            Clear(Screen.Working, "career"); SetBackground(backdrop); MusicTier(2); CareerChrome();
            var stage = OcUi.Stage(_layer, true);
            stage.name = "careerex-stage";
            stage.EnableInClassList("cx-stage-photo", backdrop != null);
            var root = OuUi.Div("cx-page", _layer); root.name = pageName;
            CareerExSheet(root);
            CareerExSheet(stage);
            var top = OuUi.Div("oc-top cx-top", root);
            var head = OuUi.Div("cx-head", top); head.pickingMode = PickingMode.Ignore;
            OuUi.Text(eyebrow, "oc-eyebrow", head).enableRichText = false;
            titleLabel = OuUi.Text(title, "oc-big cx-title", head); titleLabel.enableRichText = false;
            note = OuUi.Text("", "oc-note", top); note.enableRichText = false;
            CareerExCreditsPill(top);
            OuUi.Div("cx-mid", root).name = pageName + "-mid";
            bottom = OuUi.Div("oc-bottom cx-bottom", root);
            OcUi.Plaque(bottom, plaque);
            return root.Q(pageName + "-mid");
        }

        /// The player's credits top right (the career hub's plate); "ALL UNLOCKED" on the unlocked profile.
        static void CareerExCreditsPill(VisualElement top)
        {
            var credits = OuUi.Div("p2-credits", top); credits.pickingMode = PickingMode.Ignore; credits.name = "careerex-credits";
            OuUi.Text("CREDITS", "p2-credits-label", credits).enableRichText = false;
            OuUi.Text(CareerExCreditsText(), "p2-credits-value", credits).enableRichText = false;
        }
        static string CareerExCreditsText()
        {
            try
            {
                if (ReflexProfile.Current == null) ReflexProfile.Open();
                return OpenGarageData.Unlocked ? "ALL UNLOCKED" : OpenGarageData.Balance;
            }
            catch (Exception e) { Debug.LogWarning("[CareerEx] credits: " + e.Message); return "-"; }
        }

        /// A row in the career hub's event style: optional slot, title and line under it, tags on the right. Navigable (hover / click).
        static VisualElement CareerExRow(VisualElement parent, string name, string title, string sub, Action submit, string cls = null)
        {
            var row = OuUi.Item(OuUi.Div("oc-event" + (string.IsNullOrEmpty(cls) ? "" : " " + cls), parent), submit);
            row.name = name;
            var copy = OuUi.Div("oc-event-copy", row); copy.pickingMode = PickingMode.Ignore;
            OuUi.Text(title ?? "", "oc-event-title", copy).enableRichText = false;
            if (!string.IsNullOrEmpty(sub)) OuUi.Text(sub, "oc-event-sub", copy).enableRichText = false;
            var tags = OuUi.Div("oc-event-tags", row); tags.pickingMode = PickingMode.Ignore;
            return row;
        }
        static VisualElement RowTags(VisualElement row) => row.Q(className: "oc-event-tags");

        /// A list panel (dark bar with the orange underline, a scrolling body); info: the bar's right side.
        static ScrollView CareerExListPanel(VisualElement parent, string title, string cls, out VisualElement panel, out Label info)
        {
            panel = OcUi.Panel(parent, title, out var body, out _, "cx-panel " + cls);
            info = OuUi.Text("", "cx-bar-info", panel.Q(className: "oc-panel-bar")); info.enableRichText = false;
            var list = new ScrollView(ScrollViewMode.Vertical); list.AddToClassList("cx-scroll");
            list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            body.Add(list);
            return list;
        }

        static string CareerExGameName(CareerExGame g) => CareerExIds.Name(g);

        /// A discipline's name in a game ("NATIONALS (INCL. SHORT TRACK)" for Alive's: its short tracks race as Nationals).
        static string CareerExDisciplineName(CareerExGame? g, CareerExDiscipline d) =>
            g == CareerExGame.Alive && d == CareerExDiscipline.Nationals ? "NATIONALS (INCL. SHORT TRACK)" : CareerExIds.Title(d);

        /// "2 GOLD · 1 SILVER" of the championships (null: no medal yet).
        static string CareerExMedals(IEnumerable<CareerExChamp> champs)
        {
            int g = 0, s = 0, b = 0;
            foreach (var c in champs.Where(x => x != null)) { g += c.golds; s += c.silvers; b += c.bronzes; }
            var parts = new List<string>();
            if (g > 0) parts.Add(g + " GOLD"); if (s > 0) parts.Add(s + " SILVER"); if (b > 0) parts.Add(b + " BRONZE");
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }

        /// Every FOCUSED save of the current mode (the files there: no file, no progress); unreadable: the variants whose file cannot be read
        /// now (CareerExStore.Load: null).
        static List<CareerExSave> CareerExFocusedSaves(HashSet<string> unreadable = null)
        {
            var list = new List<CareerExSave>();
            try
            {
                string dir = CareerExStore.Dir(CareerExStore.Mode);
                if (!Directory.Exists(dir)) return list;
                foreach (var f in Directory.GetFiles(dir, "focused-*.json"))
                {
                    string v = Path.GetFileNameWithoutExtension(f);
                    if (CareerExIds.VariantOf(v) != CareerExVariant.Focused) continue;
                    var s = CareerExStore.Load(v);
                    if (s != null) list.Add(s); else unreadable?.Add(v);
                }
            }
            catch (Exception e) { Debug.LogWarning("[CareerEx] focused saves: " + e.Message); }
            return list;
        }

        // ------------------------------------------------------------------------------------------------ the mode page

        /// The hub's CAREER: the four careers, each a patch button with its line (and its progress); the expansion's three greyed while
        /// no imported game (Alive, Untamed, Unleashed, MX Unleashed) has a raceable track. BACK: the hub (or PLAY).
        public void ShowCareerModes()
        {
            bool open = CareerExTracks.ExpansionAvailable;
            var body = CareerChoicePage("careerex-modes", "CAREER", "CHOOSE YOUR CAREER", "", out var note);
            var panel = body.parent; panel.AddToClassList("cx-modes");
            CareerExSheet(panel.parent);
            note.style.display = DisplayStyle.None;
            var buttons = new List<VisualElement>();
            VisualElement Mode(string id, string label, string line, Action act, bool locked, params (string text, string kind)[] tags)
            {
                var b = OcUi.Button("", "careerex-mode-" + id, () => { if (locked) { OuSound.Play("Locked"); return; } act(); }, body, "cx-mode" + (locked ? " oc-btn-locked" : ""));
                b.Q<Label>(className: "oc-btn-label")?.RemoveFromHierarchy();
                var copy = OuUi.Div("cx-mode-copy", b); copy.pickingMode = PickingMode.Ignore;
                OuUi.Text(label, "cx-mode-label", copy).enableRichText = false;
                OuUi.Text(line, "cx-mode-sub", copy).enableRichText = false;
                var t = OuUi.Div("cx-mode-tags", b); t.pickingMode = PickingMode.Ignore;
                foreach (var (text, kind) in tags) if (!string.IsNullOrEmpty(text)) OcUi.Tag(t, text, kind);
                buttons.Add(b);
                return b;
            }
            var reflex = Mode("reflex", "REFLEX", "THE ORIGINAL MX VS ATV REFLEX CAREER. YOUR PROGRESS AS IT IS.", () => { CareerExStore.LastVariant = "reflex"; ShowCoreCareer(); }, false);
            (string, string)[] lockedTag = { ("LOCKED", "warn") };
            (string, string)[] combinedTags = lockedTag, focusedTags = lockedTag, customTags = lockedTag;
            if (open)
            {
                try
                {
                    (string, string)[] unreadableTag = { ("PROGRESS NOT READ", "warn") };   // (CareerExStore.Load: null; the hub says why)
                    var combined = CareerExStore.Load(CareerExIds.Combined);
                    int n = combined == null ? 0 : CareerExTracks.Championships(combined).Count;
                    combinedTags = combined == null ? unreadableTag : new[] { (n + (n == 1 ? " CHAMPIONSHIP" : " CHAMPIONSHIPS"), (string)null), (CareerExMedals(combined.champs), "orange") };
                    int pairs = CareerExIds.Games.Sum(g => CareerExTracks.Disciplines(g).Count());
                    var unreadFocused = new HashSet<string>();
                    var focusedSaves = CareerExFocusedSaves(unreadFocused);
                    focusedTags = new[] { (pairs + (pairs == 1 ? " CHAMPIONSHIP" : " CHAMPIONSHIPS"), (string)null), (CareerExMedals(focusedSaves.SelectMany(x => x.champs)), "orange") };
                    if (unreadFocused.Count > 0) focusedTags = focusedTags.Concat(unreadableTag).ToArray();
                    var custom = CareerExStore.Load(CareerExIds.Custom);
                    int picked = custom == null ? 0 : custom.customTracks.Count(k => CareerExTracks.Find(k) != null);
                    customTags = custom == null ? unreadableTag : new[] { (picked == 0 ? "NO TRACKS YET" : picked + (picked == 1 ? " TRACK" : " TRACKS"), (string)null), (CareerExMedals(custom.champs), "orange") };
                }
                catch (Exception e) { Debug.LogWarning("[CareerEx] mode page progress: " + e.Message); }
            }
            var combinedB = Mode("combined", "COMBINED", "CHAMPIONSHIPS OVER " + CareerExIds.List(CareerExIds.Games.Where(g => !open || CareerExTracks.Imported(g)).ToList(), "AND") + " TRACKS, ONE PER DISCIPLINE.", () => ShowCareerExHub(CareerExIds.Combined), !open, combinedTags);
            var focusedB = Mode("focused", "FOCUSED", "ONE GAME, ONE DISCIPLINE: A CHAMPIONSHIP OF ONLY THOSE TRACKS.", ShowCareerExFocused, !open, focusedTags);
            var customB = Mode("custom", "CUSTOM", "PICK EVERY TRACK OF YOUR CHAMPIONSHIP.", OpenCareerExCustom, !open, customTags);
            if (!open)
            {
                var why = OuUi.Text("IMPORT A GAME (" + CareerExIds.List(CareerExIds.ImportedGames, "OR") + ") IN THE GAME LIBRARY TO UNLOCK THESE CAREERS.", "oc-text oc-text-light cx-locked-note", body);
                why.name = "careerex-modes-locked-note"; why.enableRichText = false;
                var library = OcUi.Button("GAME LIBRARY", "careerex-modes-library", () =>
                {   // DONE / BACK of the library come back here, and the careers are looked at again (an import may have just finished)
                    _libraryBack = () => { CareerExTracks.Reset(); ShowCareerModes(); };
                    ShowLibrary(true);
                }, body, "oc-btn-quiet cx-library");
                buttons.Add(library);
            }
            OuWidgets.LinkColumn(buttons);
            Action back = ShowHome;
            OcUi.Legend(_layer, (OuUi.KeySubmit, "SELECT", null), (OuUi.KeyCancel, "BACK", back));
            string last = CareerExStore.LastVariant;
            var kind = CareerExIds.VariantOf(last);
            var focus = !open || kind == null ? reflex : kind == CareerExVariant.Combined ? combinedB : kind == CareerExVariant.Focused ? focusedB : customB;
            if (!open && last != "reflex" && CareerExIds.VariantOf(last) != null) focus = buttons[buttons.Count - 1];   // (the expansion was in use: GAME LIBRARY)
            _nav.OnCancel = () => { back(); return true; }; _nav.DefaultItem = () => focus; _nav.Focus(focus);
            OuMotion.Enter(body, 0.05f, 0.04f);
        }

        /// CUSTOM from the mode page: the picker when no track is picked yet, else the championship.
        void OpenCareerExCustom()
        {
            var s = CareerExStore.Load(CareerExIds.Custom);
            if (s != null && s.customTracks.Length == 0 && !s.champs.Any(c => c != null && c.state != CareerExRules.Idle)) ShowCareerExCustom(false);
            else ShowCareerExHub(CareerExIds.Custom);   // (not readable now: the hub says so)
        }

        /// A variant whose progress cannot be read now (CareerExStore.Load: null, LoadError): the page says so; the file is left as it is
        /// and nothing is saved over it. TRY AGAIN (retry) or BACK.
        void ShowCareerExUnreadable(string variant, Action back, Action retry)
        {
            string name = CareerExVariantName(variant);
            var mid = CareerExFrame("careerex-unreadable", "CAREER  ·  " + name, "PROGRESS NOT READ", name, null, out _, out var note, out var bottom);
            note.text = (CareerExStore.LoadError ?? "THE FILE COULD NOT BE READ") + ".";
            var line = OuUi.Text("YOUR " + name + " PROGRESS COULD NOT BE READ: " + (CareerExStore.LoadError ?? "THE FILE COULD NOT BE READ")
                                 + ". IT IS LEFT AS IT IS AND NOTHING IS SAVED OVER IT. TRY AGAIN, OR COME BACK LATER (A NEWER FILE NEEDS THE NEWER GAME).", "cx-empty", mid);
            line.enableRichText = false; line.name = "careerex-unreadable-note";
            var actions = OuUi.Div("cx-actions", null); bottom.Insert(0, actions);
            var again = OcUi.Button("TRY AGAIN", "careerex-unreadable-retry", retry, actions);
            var backButton = OcUi.Button("BACK", "careerex-unreadable-back", back, actions, "oc-btn-quiet");
            OuWidgets.LinkRow(new List<VisualElement> { again, backButton });
            OcUi.Legend(_layer, (OuUi.KeySubmit, "SELECT", null), (OuUi.KeyCancel, "BACK", back));
            _nav.OnCancel = () => { back(); return true; }; _nav.DefaultItem = () => again; _nav.Focus(again);
        }
    }
}
