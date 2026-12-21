// The track browser: RACE / FREE RIDE's first screen (Resources/OpenFrontEnd/FrontEnd/Browser.uxml), after Open Unleashed's
// MxaMainMenu.Browser.cs, over Reflex's events (OpenContent: ReflexEvents with the original's names and pictures):
//   header    the screen title, the RACE / FREE RIDE switch and the search field (/ or Tab, Square / X): every word typed must appear in
//             the location's name or file name, the event type, the event key or "dlc"
//   filters   (left) ALL EVENTS, FAVORITES (the starred locations' events), RECENT (the events started last), then the games in release
//             order (OpenContent.Game: MX Unleashed, MX vs ATV Unleashed, Untamed, Reflex, Alive; each when it has events), then CUSTOM TRACKS (Mods/Tracks:
//             Content/TrackMods.cs; always listed, empty it says how to install one, OPEN MODS FOLDER), with their counts. No event-type
//             filters: a game's events are listed under a heading per event type (its DLC and Reflex's restored levels included, badged), with
//             jump chips over the list (SectionOf). L1 / R1 (Q / E) step through every filter of the list, wrapping.
//   cards     (middle) the filter's events with their location pictures (PreviewIconId, loaded as they scroll into view, a few a
//             frame), GRID or LIST, sorted in GAME ORDER, A-Z or FAVORITES FIRST inside each section (MX vs ATV Untamed: A-Z or FAVORITES
//             ONLY); ALL EVENTS and FAVORITES under a heading per game. Focus selects a card (the keys / pad, or the mouse
//             passing over it); Cross / Enter goes to the setup page; Triangle / Y (F) stars the location.
//   preview   (right) the location's picture with its track map (MapIconId) in the corner, the event type and the location, the
//             location's description, what the setup comes to and whether its world is built, SET UP EVENT (OpenShell.Setup.cs).
// PRACTICE (OpenBrowse.Practice, w-lb-practice): the same page over the lap races only (National, Supercross,
// Terracross, Powercross, UTV Moto; installed or custom), headed PRACTICE, without the RACE / FREE RIDE switch; a card's setup is the practice
// setup (OpenShell.Setup.cs: no duration, no AI), START launches the event as an endless lap race for one rider.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Reflex.Port.Content;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    /// The track browser's modes: RACE, FREE RIDE and PRACTICE (the lap races, w-lb-practice).
    public enum OpenBrowse { Race, FreeRide, Practice }

    public sealed partial class OpenShell
    {
        const string BrowseAll = "*all", BrowseFavourites = "*fav", BrowseRecent = "*recent", BrowseCustom = OpenContent.CustomGroup, BrowseUntamed = OpenContent.UntamedGroup;
        static readonly string[] SortNames = { "GAME ORDER", "A – Z", "FAVORITES FIRST" };
        /// The MX vs ATV Untamed filter's sorts (OpenHistory.UntamedSort): A – Z inside each section, or only the favourites (A – Z too).
        static readonly string[] UntamedSortNames = { "A – Z", "FAVORITES ONLY" };

        sealed class BrowserCard
        {
            public OpenEvent ev;
            public VisualElement row, thumb, star;
            public bool thumbDone, visible = true;
            /// The section heading the card is listed under (SectionOf), null in RECENT.
            public VisualElement head;
            public string section;
        }
        /// A section of the card list: its key (kept as the filter's last chip), heading, jump chip and place in the list.
        struct CardSectionInfo
        {
            public string key, name, chip; public int rank;
            public CardSectionInfo(string key, string name, string chip, int rank) { this.key = key; this.name = name; this.chip = chip; this.rank = rank; }
        }
        /// The headings of the cards' sections, in list order.
        readonly List<VisualElement> _cardHeads = new List<VisualElement>();
        /// The jump chips under the toolbar, one per section heading (a web page's "#" links): outside the scroll view, so always in sight.
        VisualElement _jumpRow;
        readonly Dictionary<VisualElement, VisualElement> _jumpChips = new Dictionary<VisualElement, VisualElement>();
        /// The section key of each heading (the chip the player was last on is kept by section: OpenHistory.ChipOf).
        readonly Dictionary<VisualElement, string> _headSections = new Dictionary<VisualElement, string>();
        VisualElement _jumpOn;
        /// A chip chosen (or restored) holds while the list stays where it scrolled it: a list too short to scroll a later section's heading to
        /// the top would otherwise light the scroll spy's own pick.
        VisualElement _jumpPin; float _jumpPinTop;
        /// The remembered chip to restore once the list is laid out (FillCards), re-applied for a few frames while the cards settle; nothing is
        /// saved meanwhile.
        VisualElement _jumpPending; int _jumpPendingFrames;
        /// The page was just entered from outside the browser (FillCards restores the remembered chip then, and on a change of filter).
        bool _browserEntering;

        bool _freeRide;
        bool _practice;   // PRACTICE: the lap races, launched as practice sessions (OpenBrowse.Practice)
        string _browse;   // the filter: an activity, or BrowseAll / Favourites / Recent / Dlc
        string _query = "";
        OpenEvent _browseEvent;   // the selected card's event
        OpenSetup _setup;         // its setup
        readonly List<BrowserCard> _cards = new List<BrowserCard>();
        readonly Dictionary<string, VisualElement> _filterItems = new Dictionary<string, VisualElement>();
        readonly Dictionary<string, Label> _filterCounts = new Dictionary<string, Label>();
        VisualElement _modsChip;   // OPEN MODS FOLDER (the CUSTOM TRACKS filter)
        VisualElement _challengesChip;   // CHALLENGES (Free Ride; not on the MX vs ATV Untamed filter)
        VisualElement _filterList, _tools, _empty, _searchRow, _favToggle, _sortChip, _viewChip, _trackList, _preview, _previewMap, _previewBody, _setupNext, _lastTrackItem;
        ScrollView _gridScroll, _filterScroll;
        TextField _search;
        Label _count, _eventBadge, _trackTitle, _trackSub;
        float _gridWidth;

        /// The browser's state (tests).
        public OpenEvent SelectedEvent => _browseEvent;
        public OpenSetup Setup => _setup;
        public bool FreeRide => _freeRide;
        public bool Practice => _practice;
        /// The browser's mode now (RACE, FREE RIDE or PRACTICE).
        public OpenBrowse BrowseMode => _practice ? OpenBrowse.Practice : _freeRide ? OpenBrowse.FreeRide : OpenBrowse.Race;
        /// PRACTICE lists an event: a lap race (RxPracticeMode.LapRace: National, Supercross, Terracross, Powercross, UTV Moto) or (waypoint-practice)
        /// a waypoint race (RxPracticeMode.Waypoint: its run, restarted in place), not a challenge.
        public static bool PracticeEvent(OpenEvent e) => e?.ev != null && !e.freeRide && Reflex.Port.RxCore.RxPracticeMode.Practiced(e.activity) && string.IsNullOrEmpty(e.ev.spec.activation);
        public int VisibleCards => _cards.Count(c => c.visible);
        public IEnumerable<OpenEvent> CardEvents => _cards.Where(c => c.visible).Select(c => c.ev);

        IEnumerable<OpenEvent> ModeEvents => OpenContent.Events.Where(e => e.freeRide == _freeRide && (!_practice || PracticeEvent(e)));
        bool InMode(OpenEvent e) => e != null && e.freeRide == _freeRide && (!_practice || PracticeEvent(e));
        /// The codes of every filter in the left list (ALL EVENTS, FAVORITES, RECENT, the games, CUSTOM TRACKS), top to bottom: L1 / R1 step through them.
        readonly List<string> _filterOrder = new List<string>();

        public void ShowBrowser(bool freeRide) => ShowBrowser(freeRide ? OpenBrowse.FreeRide : OpenBrowse.Race);

        /// RACE, FREE RIDE or PRACTICE's browser.
        public void ShowBrowser(OpenBrowse mode)
        {
            bool practice = mode == OpenBrowse.Practice;
            if (_practice != practice) { _browse = null; _browseEvent = null; _setup = null; }
            _practice = practice;
            ShowBrowserPage(mode == OpenBrowse.FreeRide);
        }

        void ShowBrowserPage(bool freeRide)
        {
            bool fromOutside = Current != Screen.Browser && Current != Screen.Setup;
            _browserEntering = fromOutside;
            // (a new mode forgets the event; a first visit of this shell keeps the one it was given: back from a ride, the setup page's CHANGE TRACK
            // lands on that track and its game. PRACTICE is never a RECENT race, so the fallback below found an older race instead)
            if (_freeRide != freeRide) { _browse = null; _browseEvent = null; }
            _freeRide = freeRide;
            if (fromOutside) _query = "";
            if (fromOutside) TrackMods.Refresh();   // MODS/TRACKS: tracks dropped into Mods/Tracks since the last visit
            if (_browseEvent != null && !InMode(_browseEvent)) _browseEvent = null;
            if (_browseEvent == null)
            {   // the last started event of the mode, else its first
                var last = OpenHistory.Recent().Select(r => OpenContent.Find(r.eventKey)).FirstOrDefault(e => e != null && InMode(e));
                _browseEvent = last ?? ModeEvents.FirstOrDefault();
            }
            if (_browse == null || (_browse[0] != '*' && !ModeEvents.Any(e => e.Group == _browse))
                || (OpenContent.GameOfCode(_browse) is OpenContent.Game bg && bg != OpenContent.Game.Custom && !ModeEvents.Any(e => e.Game == bg))) _browse = _browseEvent == null ? BrowseAll : OpenContent.GameCode(_browseEvent.Game);
            Clear(Screen.Browser);
            _layer.AddToClassList("mxa-dim");
            MusicTier(_freeRide ? 5 : 3);   // EventSelect:Start (tier 3); free ride goes straight to its locations (LocationSelect: 5)

            var right = OuTheme.Header(_layer, _practice ? "PRACTICE" : freeRide ? "FREE RIDE" : "RACE",
                _practice ? "PICK A TRACK  ·  UNLIMITED LAPS OR RUNS, YOU ALONE, YOUR TIMES" : freeRide ? "PICK A LOCATION  ·  THE WHOLE MAP, NO LAPS, NO RIVALS" : "PICK AN EVENT AND A LOCATION");
            if (!_practice)
            {
                var seg = OuUi.Div("ou-seg", right);
                SegItem(seg, "RACE", !freeRide, () => SwitchMode(false));
                SegItem(seg, "FREE RIDE", freeRide, () => SwitchMode(true));
            }
            BuildSearch(right);

            var browser = OuTheme.Clone("Browser", _layer) ?? OuUi.Div("ou-browser", _layer);
            _filterScroll = browser.Q<ScrollView>("browser-filters") ?? AddScroll(OuTheme.Part(browser, "browser-sidebar", "ou-panel ou-sidebar"), "ou-filter-scroll");
            _filterScroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _filterScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _filterList = _filterScroll.contentContainer;
            _count = browser.Q<Label>("browser-count") ?? OuUi.Text("", "ou-count", browser);
            _tools = OuTheme.Part(browser, "browser-tools", "ou-tools");
            _gridScroll = browser.Q<ScrollView>("browser-scroll") ?? AddScroll(OuTheme.Part(browser, "browser-results", "ou-results"), "ou-grid-scroll");
            _gridScroll.verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible;
            _gridScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _trackList = _gridScroll.contentContainer;
            _trackList.AddToClassList("ou-grid");
            _jumpRow = OuUi.Div("ou-jump");   // (between the toolbar and the cards; filled by FillCards when the list has sections)
            _jumpRow.name = "ou-jump";
            if (_gridScroll.parent != null) _gridScroll.parent.Insert(_gridScroll.parent.IndexOf(_gridScroll), _jumpRow);
            _trackList.RegisterCallback<GeometryChangedEvent>(_ => { if (Mathf.Abs(_trackList.contentRect.width - 1f - _gridWidth) > 0.5f) LayoutCards(); });
            _empty = OuTheme.Part(browser, "browser-empty", "ou-empty");

            _sortChip = OuUi.Button(SortLabel, "ou-chip", CycleSort, _tools);
            _sortChip.name = "ou-sort";
            _viewChip = OuUi.Button(OpenHistory.View == 0 ? "GRID" : "LIST", "ou-chip", () => { OpenHistory.View = 1 - OpenHistory.View; ApplyView(); _nav.Focus(_viewChip); }, _tools);
            _viewChip.name = "ou-view";
            _modsChip = OuUi.Button("OPEN MODS FOLDER", "ou-chip", OpenTracksFolder, _tools);   // (shown on CUSTOM TRACKS)
            _modsChip.name = "ou-open-mods";
            _challengesChip = freeRide ? BrowserChallengesChip(_tools) : null;   // the Race & Ride challenges page (OpenShell.Challenges.cs; hidden on MX vs ATV Untamed)

            _preview = OuTheme.Part(browser, "detail-shot", "ou-detail-shot");
            _previewMap = _preview.Q<VisualElement>("detail-map") ?? OuUi.Div("ou-detail-map", _preview);
            var caption = OuTheme.Part(browser, "detail-caption", "ou-detail-caption");
            var badges = OuUi.Div("ou-detail-badges", caption);
            _eventBadge = OuUi.Text("", "ou-badge", badges);
            OuUi.Div("ou-spacer", badges);
            _favToggle = OuUi.Button("FAVORITE", "ou-chip ou-fav-toggle", ToggleFavourite, badges);
            _favToggle.name = "ou-fav-toggle";
            var favStar = new OuStar(); favStar.AddToClassList("ou-fav-star"); _favToggle.Insert(0, favStar);
            _trackTitle = OuUi.Text("", "mxa-track-title ou-detail-title", caption);
            _trackSub = OuUi.Text("", "mxa-track-sub ou-detail-sub", caption);
            var body = browser.Q<ScrollView>("detail-body") ?? AddScroll(OuTheme.Part(browser, "browser-detail", "ou-panel ou-detail"), "ou-detail-body");
            body.verticalScrollerVisibility = ScrollerVisibility.Auto;
            body.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _previewBody = body.contentContainer;
            _setupNext = OuUi.Button(_practice ? "SET UP PRACTICE  ›" : freeRide ? "SET UP RIDE  ›" : "SET UP EVENT  ›", "mxa-start ou-cta", ShowSetupPage, OuTheme.Part(browser, "detail-actions", "ou-detail-actions"));
            _setupNext.name = "ou-setup-next";
            OuTheme.Backdrop(_setupNext);

            BuildFilters();
            FillCards();
            _nav.OnTab = d =>
            {
                var codes = _filterOrder.ToList();   // (a copy: SelectBrowse may rebuild the list)
                if (codes.Count == 0) return;
                int i = codes.IndexOf(_browse);
                SelectBrowse(codes[((i < 0 ? (d > 0 ? -1 : 0) : i) + d + codes.Count) % codes.Count]);
            };
            _nav.OnCancel = () =>
            {
                var f = _nav.Focused;
                if (f != null && !_trackList.Contains(f) && _lastTrackItem != null && _lastTrackItem.panel != null) { _nav.Focus(_lastTrackItem); return true; }
                ShowHome();
                return true;
            };
            _nav.OnAlt = ToggleFavourite;
            _nav.OnFind = FocusSearch;
            _nav.DefaultItem = () => _lastTrackItem;
            Hints((OuUi.KeySubmit, "SELECT"), (OuUi.KeyCancel, "BACK"), (OuUi.KeyTabs, "FILTER"), (OuUi.KeyAlt, "FAVORITE"), (OuUi.KeyFind, "SEARCH"));
        }

        static ScrollView AddScroll(VisualElement parent, string cls)
        {
            var sv = new ScrollView(ScrollViewMode.Vertical);
            foreach (var c in cls.Split(' ')) sv.AddToClassList(c);
            parent.Add(sv);
            return sv;
        }

        void ReleaseBrowser()
        {
            _previewWant = null;
            _previewBody = null; _setupNext = null; _gridScroll = null; _filterScroll = null; _search = null; _gridWidth = 0;
            _jumpRow = null; ClearJump();
            _cards.Clear(); _filterItems.Clear(); _filterCounts.Clear(); _filterOrder.Clear();
            ReleaseSetupPage();
        }

        void SwitchMode(bool freeRide)
        {
            if (_freeRide == freeRide) return;
            ShowBrowser(freeRide);
            var seg = _layer.Query<VisualElement>(className: "ou-seg-item").ToList();
            if (seg.Count == 2) _nav.Focus(seg[freeRide ? 1 : 0]);
        }

        void SegItem(VisualElement seg, string label, bool on, Action submit)
        {
            var b = OuUi.Button(label, "ou-seg-item", submit, seg);
            b.name = "ou-seg-" + (label == "RACE" ? "race" : "freeride");
            b.EnableInClassList("ou-seg-on", on);
        }

        // ------------------------------------------------------------------------------------------------ search

        void BuildSearch(VisualElement parent)
        {
            _searchRow = OuUi.Div("ou-search", parent);
            _searchRow.name = "ou-search";
            var icon = OuUi.Div("ou-search-icon", _searchRow);
            OuUi.Div("ou-search-lens", icon);
            OuUi.Div("ou-search-handle", icon);
            _search = new TextField { maxLength = 48, value = _query };
            _search.AddToClassList("mxa-path");
            _search.AddToClassList("ou-search-field");
            _search.textEdition.placeholder = "SEARCH EVENTS";
            _search.textEdition.hidePlaceholderOnFocus = true;
            _searchRow.Add(_search);
            OuUi.Text(OuUi.KeyFind, "mxa-key ou-search-key" + OuGlyphs.PsFaceClass(OuUi.KeyFind), _searchRow);
            _search.RegisterValueChangedCallback(e => { _query = e.newValue ?? ""; ApplyFilter(); });
            _search.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter || e.keyCode == KeyCode.DownArrow)
                {
                    var first = _cards.Find(c => c.visible);
                    if (first != null) _nav.Focus(first.row); else _searchRow.Focus();
                    e.StopPropagation();
                }
                else if (e.keyCode == KeyCode.Escape)
                {
                    if (!string.IsNullOrEmpty(_search.value)) _search.value = "";
                    else _searchRow.Focus();
                    e.StopPropagation();
                }
            }, TrickleDown.TrickleDown);
            OuUi.Item(_searchRow, FocusSearch);
        }

        void FocusSearch()
        {
            if (_search == null) return;
            _searchRow.Focus();
            _search.Q("unity-text-input")?.Focus();
        }

        /// The search text (tests: as typed).
        public void SetQuery(string q) { if (_search != null) _search.value = q ?? ""; else { _query = q ?? ""; ApplyFilter(); } }

        // ------------------------------------------------------------------------------------------------ filters

        void BuildFilters()
        {
            _filterList.Clear(); _filterItems.Clear(); _filterCounts.Clear(); _filterOrder.Clear();
            FilterItem(BrowseAll, "ALL EVENTS");
            FilterItem(BrowseFavourites, "FAVORITES");
            FilterItem(BrowseRecent, "RECENT");
            // the games in release order under a "MX vs ATV" heading (each when the mode has events of it: Unleashed / Alive / Untamed once
            // imported; short names, the full ones did not fit), then CUSTOM TRACKS under MODS: MODS/TRACKS is always there (empty: how to
            // install one)
            var games = new HashSet<OpenContent.Game>(ModeEvents.Select(e => e.Game));
            bool headed = false;
            foreach (var g in OpenContent.Games)
            {
                if (g == OpenContent.Game.Custom || !games.Contains(g)) continue;
                if (!headed) { OuUi.Text("MX vs ATV", "ou-filter-group", _filterList); headed = true; }
                FilterItem(OpenContent.GameCode(g), OpenContent.GameChip(g));
            }
            OuUi.Text("MODS", "ou-filter-group", _filterList);
            FilterItem(BrowseCustom, "CUSTOM TRACKS");
            RefreshCounts();
            HighlightFilter();
        }

        void FilterItem(string code, string name)
        {
            var it = OuUi.Button(name, "ou-filter", () => SelectBrowse(code), _filterList);
            it.name = "ou-filter-" + code.TrimStart('*').ToLowerInvariant();
            _filterCounts[code] = OuUi.Text("", "ou-filter-count", it);
            _filterItems[code] = it;
            _filterOrder.Add(code);
        }

        void RefreshCounts()
        {
            foreach (var kv in _filterCounts) kv.Value.text = Entries(kv.Key).Count.ToString();
        }

        void HighlightFilter() { foreach (var kv in _filterItems) kv.Value.EnableInClassList("ou-filter-on", kv.Key == _browse); }

        /// A filter (tests too).
        public void SelectBrowse(string code)
        {
            if ((code == BrowseCustom || code == BrowseUntamed) && TrackMods.Refresh()) { _browse = code; BuildFilters(); }   // a rescan of Mods/Tracks (cheap: only a change re-reads)
            _browse = code;
            HighlightFilter();
            FillCards();
            if (_filterItems.TryGetValue(code, out var item)) _filterScroll?.ScrollTo(item);
        }
        public string Browse => _browse;

        // ------------------------------------------------------------------------------------------------ cards

        List<OpenEvent> Entries(string code)
        {
            var mode = ModeEvents.ToList();
            switch (code)
            {
                case BrowseAll: return mode;
                case BrowseFavourites: return mode.Where(e => OpenHistory.IsFavourite(e.Location)).ToList();
                case BrowseRecent:
                    return OpenHistory.Recent().Select(r => OpenContent.Find(r.eventKey)).Where(e => e != null && InMode(e)).ToList();
                default:
                    if (OpenContent.GameOfCode(code) is OpenContent.Game g) return mode.Where(e => e.Game == g).ToList();   // a game
                    return mode.Where(e => e.Group == code).ToList();   // an event type (no filter of the list any more; tests and probes still pick one)
            }
        }

        /// The sections of the list (a heading and a jump chip each): ALL EVENTS and FAVORITES by game, MX vs ATV Untamed by its own sections
        /// (OpenContent.UntamedSection), every other filter by event type (DLC and restored levels in their type's section).
        /// RECENT has none (newest first).
        bool Sectioned => _browse != BrowseRecent;
        bool ByGame => _browse == BrowseAll || _browse == BrowseFavourites;

        /// The section of an event, in the chip order the owner asked for (2026-12-15): RACE starts with SX in every filter; FREE RIDE starts
        /// with FREE RIDE, then SX. The other sections keep their game's order after those.
        CardSectionInfo SectionOf(OpenEvent e)
        {
            var s = SectionOfRaw(e);
            if (ByGame) return s;
            if (s.chip == "FREE RIDE") s.rank = -1000;
            else if (s.chip == "SX") s.rank = -900;
            return s;
        }

        CardSectionInfo SectionOfRaw(OpenEvent e)
        {
            if (ByGame)
            {
                var g = e.Game;
                return new CardSectionInfo("game:" + g, OpenContent.GameName(g).ToUpperInvariant(), OpenContent.GameChip(g), (int)g);
            }
            if (UntamedSections && e.mod != null)
            {
                var s = OpenContent.UntamedSectionOf(e.mod);
                return new CardSectionInfo(s.ToString(), OpenContent.UntamedSectionName(s), OpenContent.UntamedSectionChip(s), OpenContent.UntamedSectionRank(s, _freeRide));
            }
            if ((e.Game == OpenContent.Game.Unleashed || e.Game == OpenContent.Game.MxUnleashed) && UnleashedLevels.Get(e.ev.location) is UnleashedLevels.Entry un)
            {   // Unleashed: its own categories (the importer's groups), RACE and FREE RIDE alike
                int grp = Content.UnleashedImport.UnleashedImporter.GroupOf(un.kind);
                string[] names = { "NATIONALS", "SUPERCROSS", "SUPERMOTO", "FREESTYLE", "MACHINE CHALLENGES" }, chips = { "MX", "SX", "SUPERMOTO", "FMX", "MACHINE" };
                string n = grp < names.Length ? names[grp] : string.IsNullOrEmpty(un.kind) ? "OTHER" : un.kind.ToUpperInvariant();
                return new CardSectionInfo("unleashed:" + n, n, grp < chips.Length ? chips[grp] : n, n == "FREE RIDE" ? -1 : grp);   // (its free ride worlds first, as Untamed's)
            }
            // the event type (a DLC or restored level too: in its type's section, its card badged DLC / RESTORED; the owner, 2026-12-15): RACE its race (NATIONAL, SUPERCROSS ...); FREE RIDE the kind of level (FREE RIDE MAPS, NATIONAL TRACKS ...)
            string type = e.Custom ? (_freeRide && !string.IsNullOrEmpty(e.mod.kind) ? e.mod.kind : e.activity) : e.Group;
            string name = !_freeRide ? e.typeName : type == "FreeRide" ? "FREE RIDE MAPS" : OpenContent.GroupName(type);
            int rank = type == "FreeRide" ? -1 : OpenContent.TypeRank(type);
            return new CardSectionInfo("type:" + name, name, TypeChip(type, name), rank);
        }

        /// A type section's jump chip: the short names the Untamed chips use (MX, SX, FMX ...), else the heading.
        static string TypeChip(string type, string name)
        {
            if (name == TrackMods.OmnicrossLabel) return "OMNI X";
            switch (type)
            {
                case "FreeRide": return "FREE RIDE";
                case "National": return "MX";
                case "Supercross": return "SX";
                case "Freestyle": return "FMX";
                case "WaypointRace": return "WAYPOINT";
                case "SectionRace": return "SECTION";
                case "UTVMoto": return "UTV";
                default: return name;
            }
        }

        List<OpenEvent> BrowseEntries()
        {
            var list = Entries(_browse);
            if (_browse == BrowseRecent) return list;   // newest first, whatever the sort
            var order = list.Select((x, i) => (x, i)).ToList();
            if (UntamedSections)
            {   // MX vs ATV Untamed: A – Z, or FAVORITES ONLY (also A – Z), inside each section
                if (OpenHistory.UntamedSort == 1) order = order.Where(o => OpenHistory.IsFavourite(o.x.Location)).ToList();
                order = order.OrderBy(o => o.x.locationName, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.i).ToList();
            }
            else if (OpenHistory.Sort == 1) order = order.OrderBy(o => o.x.locationName, StringComparer.OrdinalIgnoreCase).ThenBy(o => o.i).ToList();
            else if (OpenHistory.Sort == 2) order = order.OrderBy(o => OpenHistory.IsFavourite(o.x.Location) ? 0 : 1).ThenBy(o => o.i).ToList();
            if (Sectioned)
            {   // (stable: the sort holds inside a section; the key keeps two sections of one rank apart; DLC tracks go last in theirs)
                var sec = order.Select(o => o.x).Distinct().ToDictionary(x => x, SectionOf);
                order = order.OrderBy(o => sec[o.x].rank).ThenBy(o => sec[o.x].key, StringComparer.Ordinal).ThenBy(o => o.x.dlc ? 1 : 0).ToList();
            }
            return order.Select(o => o.x).ToList();
        }

        /// MX vs ATV Untamed lists its tracks under a heading per event type of its own (OpenContent.UntamedSection): SUPERCROSS, NATIONALS,
        /// SUPERMOTO ..., with a sort of its own (A – Z / FAVORITES ONLY).
        bool UntamedSections => _browse == BrowseUntamed;

        /// The SORT chip's text: the Untamed filter's own sort there, the shared one elsewhere.
        string SortLabel => "SORT  " + (UntamedSections ? UntamedSortNames[OpenHistory.UntamedSort] : SortNames[OpenHistory.Sort]);

        /// SORT: the next sort (MX vs ATV Untamed: A – Z / FAVORITES ONLY; the other filters: GAME ORDER, A – Z, FAVORITES FIRST).
        void CycleSort()
        {
            if (UntamedSections) OpenHistory.UntamedSort = (OpenHistory.UntamedSort + 1) % UntamedSortNames.Length;
            else OpenHistory.Sort = (OpenHistory.Sort + 1) % SortNames.Length;
            FillCards();
            _nav.Focus(_sortChip);
        }

        void FillCards()
        {
            _trackList.Clear(); _cards.Clear();
            _jumpRow?.Clear(); ClearJump();
            _lastTrackItem = null; _gridWidth = 0;
            _sortChip.Q<Label>().text = SortLabel;
            _sortChip.SetEnabled(_browse != BrowseRecent);
            if (_modsChip != null) _modsChip.style.display = _browse == BrowseCustom ? DisplayStyle.Flex : DisplayStyle.None;
            if (_challengesChip != null) _challengesChip.style.display = UntamedSections ? DisplayStyle.None : DisplayStyle.Flex;
            var list = BrowseEntries();
            bool mixed = _browse[0] == '*';
            BrowserCard cur = null;
            VisualElement head = null; string section = null;
            foreach (var ev in list)
            {
                var c = new BrowserCard { ev = ev };
                if (Sectioned)
                {   // a heading where the section changes: only sections with an event get one (a heading is no item: the pad goes card to card)
                    var s = SectionOf(ev);
                    if (s.key != section) { section = s.key; head = CardSection(s.name, s.chip); _headSections[head] = s.key; }
                    c.head = head; c.section = s.key;
                }
                BuildCard(c, mixed);
                _cards.Add(c);
                if (cur == null && ev == _browseEvent) cur = c;
            }
            if (_cardHeads.Count > 0)
            {   // entering the page (or the filter): the chip the player was last on in this filter (one for RACE, FREE RIDE and PRACTICE) in
                // view, the selected card in it (the last ridden event when it is there, else the section's first). A mode without that section,
                // or nothing saved yet: MX vs ATV Untamed SX, elsewhere the selected card's section (else the first), and that becomes the saved
                // chip. Back from SET UP, or a new sort: the card picked stays.
                VisualElement target;
                if (!_browserEntering && cur?.head != null) target = cur.head;
                else
                {
                    var want = OpenHistory.ChipOf(_browse);
                    target = want != null ? _cardHeads.FirstOrDefault(h => _headSections[h] == want) : null;
                    if (target == null)
                    {
                        target = (UntamedSections ? _cardHeads.FirstOrDefault(h => _headSections[h] == nameof(OpenContent.UntamedSection.Supercross)) : cur?.head) ?? _cardHeads[0];
                        if (SavesChip) OpenHistory.SetChip(_browse, _headSections[target]);   // (a favourites-only list may lack the section: the saved chip stays)
                    }
                    if (cur == null || cur.head != target) cur = _cards.Find(x => x.head == target) ?? cur;
                }
                _jumpPending = target; _jumpPendingFrames = 6;
            }
            _browserEntering = false;
            cur ??= _cards.Count > 0 ? _cards[0] : null;
            ApplyView();
            if (cur != null) { SelectCard(cur); _lastTrackItem = cur.row; }
            else ShowNothingSelected();
            ApplyFilter();
            _nav.Focus(_lastTrackItem);
        }

        /// A section heading across the whole card list (the garage's / setup's section look, OuTheme.Section).
        VisualElement CardSection(string title, string chipLabel)
        {
            var h = OuTheme.Section(_trackList, title);
            h.AddToClassList("ou-card-section");
            h.pickingMode = PickingMode.Ignore;
            _cardHeads.Add(h);
            if (_jumpRow != null)
            {
                var chip = OuUi.Button(chipLabel, "ou-chip", () => JumpTo(h), _jumpRow);
                chip.tooltip = title;
                chip.name = "ou-jump-" + title.ToLowerInvariant().Replace(' ', '-');
                _jumpChips[h] = chip;
            }
            return h;
        }

        void BuildCard(BrowserCard c, bool mixed)
        {
            var e = c.ev;
            var row = OuUi.Div("ou-card", _trackList);
            row.tooltip = e.key;
            // the caption first (FocusedText = the location's name); column-reverse draws the picture above it
            var cap = OuUi.Div("ou-card-caption", row);
            OuUi.Text(e.locationName, "mxa-track-name ou-card-name", cap);
            string sub = (mixed ? e.typeName + "  ·  " : "") + (e.ev.spec.trackId > 0 ? "TRACK " + (e.ev.spec.trackId + 1) + "  ·  " : "") + e.Where;
            OuUi.Text(sub, "ou-card-sub", cap);
            var thumb = OuUi.Div("ou-card-thumb", row);
            // badges only for what the card's heading does not say: a type section names the type, a game section the game; DLC / RESTORED
            // always (they share their type's section); a broken track keeps its warning
            bool typeHead = Sectioned && !ByGame;
            if (mixed && !typeHead) OuUi.Text(e.typeName, "ou-badge ou-card-badge", thumb);
            if (e.dlc) OuUi.Text("DLC", "ou-badge ou-card-badge ou-card-dlc", thumb);
            else if (e.Restored) OuUi.Text("RESTORED", "ou-badge ou-card-badge ou-card-dlc", thumb);
            if (e.Custom && (e.Broken || !Sectioned)) OuUi.Text(e.Broken ? (e.mod.archive ? OpenEvent.ArchiveBadge(e.mod) : "BROKEN") : e.Untamed ? "UNTAMED" : "CUSTOM", "ou-badge ou-card-badge ou-card-dlc", thumb);
            var star = new OuStar(); star.AddToClassList("ou-card-star"); thumb.Add(star);
            c.row = row; c.thumb = thumb; c.star = star;
            star.style.display = OpenHistory.IsFavourite(e.Location) ? DisplayStyle.Flex : DisplayStyle.None;
            OuUi.Item(row, () => { SelectCard(c); ShowSetupPage(); });
            // the keys / pad and the mouse's hover select alike (the preview follows the pointer); a click goes on to the setup
            row.RegisterCallback<FocusInEvent>(_ => { SelectCard(c); RevealSectionOf(c); PinSectionOf(c); });
        }

        /// A jump chip: the list scrolls its section's heading to the top (as far as the list goes), the focus stays on the chip, as a "#" link
        /// does on a web page; Down from there goes into the section's first row.
        void JumpTo(VisualElement head)
        {
            if (_gridScroll == null || head?.panel == null || float.IsNaN(head.layout.y)) return;
            _jumpPending = null;   // (the player's own choice ends a restore still settling)
            ScrollToHead(head);
        }

        void ScrollToHead(VisualElement head)
        {
            float max = Mathf.Max(0f, _gridScroll.verticalScroller.highValue);
            float y = head == _cardHeads.FirstOrDefault() ? 0f : head.layout.y;   // (the first section: the list's very top)
            _gridScroll.scrollOffset = new Vector2(_gridScroll.scrollOffset.x, Mathf.Clamp(y, 0f, max));
            _jumpPin = head; _jumpPinTop = _gridScroll.scrollOffset.y;
            MarkJump(head);
        }

        void ClearJump()
        {
            _cardHeads.Clear(); _jumpChips.Clear(); _headSections.Clear();
            _jumpOn = null; _jumpPin = null; _jumpPending = null;
        }

        /// The chip of the section in view (a scroll spy): the first heading at the list's top; scrolled, the last heading at or above the top
        /// of the list, and the list scrolled to its end, the last heading on screen. A chip chosen holds while the list stays put (_jumpPin).
        /// (The end rule once ran at the top too: a list too short to scroll lit its LAST chip, EXTRAS, on opening.)
        void UpdateJumpSpy()
        {
            if (_jumpRow == null || _cardHeads.Count == 0 || _gridScroll == null) return;
            float top = _gridScroll.scrollOffset.y, view = _gridScroll.contentViewport.layout.height;
            if (float.IsNaN(view) || view <= 0f) return;
            if (_jumpPending != null)
            {   // the remembered chip: scrolled to once the list is laid out, again while the cards settle (their sizes follow the list's width)
                if (_jumpPending.panel == null || float.IsNaN(_jumpPending.layout.y)) return;
                ScrollToHead(_jumpPending);
                if (--_jumpPendingFrames <= 0) _jumpPending = null;
                return;
            }
            if (_jumpPin != null && _jumpPin.panel != null && _jumpPin.resolvedStyle.display != DisplayStyle.None && Mathf.Abs(top - _jumpPinTop) < 1f) { MarkJump(_jumpPin); return; }
            _jumpPin = null;
            bool atEnd = top > 1f && top >= _gridScroll.verticalScroller.highValue - 1f;
            VisualElement on = null;
            foreach (var h in _cardHeads)
            {
                if (h.resolvedStyle.display == DisplayStyle.None || float.IsNaN(h.layout.y)) continue;
                if (on == null || top > 1f && h.layout.y <= top + 8f || atEnd && h.layout.y < top + view) on = h;
            }
            MarkJump(on);
        }

        void MarkJump(VisualElement head)
        {
            if (head == _jumpOn) return;
            _jumpOn = head;
            foreach (var kv in _jumpChips) kv.Value.EnableInClassList("ou-jump-on", kv.Key == head);
            // the chip the player is on, kept for the next visit and the next launch (not while a restore settles, nor a search's narrowed list)
            if (head != null && _jumpPending == null && string.IsNullOrWhiteSpace(_query) && SavesChip && _headSections.TryGetValue(head, out var s))
                OpenHistory.SetChip(_browse, s);
        }

        /// The filter's chip is kept (OpenHistory.SetChip): not on a favourites-only list (FAVORITES, MX vs ATV Untamed's
        /// FAVORITES ONLY), which may lack the section the player was on.
        bool SavesChip => _browse != BrowseFavourites && !(UntamedSections && OpenHistory.UntamedSort == 1);

        /// A card of its section's first row brings its heading into view with it (the pad scrolling up into a section shows its name).
        void RevealSectionOf(BrowserCard c)
        {
            var h = c.head;
            if (h == null || h.panel == null || float.IsNaN(h.layout.height)) return;
            if (c.row.layout.yMin - h.layout.yMax > 24f) return;   // (not the first row)
            OuUi.ScrollToFocused(_gridScroll, h);   // (not for the mouse: the list stays where it is)
        }

        /// A list too short to scroll has no scroll position to tell its sections apart: the chip follows the card the player is on.
        void PinSectionOf(BrowserCard c)
        {
            if (c.head == null || _jumpPending != null || _gridScroll == null || _gridScroll.verticalScroller.highValue > 1f) return;
            _jumpPin = c.head; _jumpPinTop = _gridScroll.scrollOffset.y;
            MarkJump(c.head);
        }

        void SelectCard(BrowserCard c)
        {
            if (c?.ev == null) return;
            using var perf = Platform.ReflexMenuPerf.Measure("browser card selected");
            bool changed = _browseEvent != c.ev || _setup == null || _setup.eventKey != c.ev.key || _setup.practice != _practice;
            _browseEvent = c.ev;
            if (changed) _setup = _practice ? OpenHistory.PracticeSetupOf(c.ev.key) : OpenHistory.SetupOf(c.ev.key);
            foreach (var x in _cards) { bool on = x == c; x.row.EnableInClassList("ou-card-on", on); if (on) _lastTrackItem = x.row; }
            _empty.style.display = DisplayStyle.None;
            _previewWant = c.ev; _previewCleared = false; ShowPreviewLater();   // (the pictures read on a worker the first time: UpdateBrowser shows them when they are there)
            BoardsShow(c.ev, _setup);   // (the compound's status boards show the event under the cursor, as the original's do)
            _eventBadge.text = c.ev.typeName;
            _trackTitle.text = c.ev.locationName;
            _trackSub.text = c.ev.Label + "  ·  " + c.ev.Where + (c.ev.dlc ? "  ·  DLC" : "") + (c.ev.Restored ? "  ·  RESTORED" : "");
            UpdateFavouriteToggle();
            _setupNext?.SetEnabled(!c.ev.Broken);   // a broken custom track says why and is never started
            if (changed || _previewBody.childCount == 0) RefreshBrowserPreview();
        }

        /// A card by event key (tests: as the pad would focus it).
        public bool SelectEvent(string key)
        {
            var c = _cards.Find(x => string.Equals(x.ev.key, key, StringComparison.OrdinalIgnoreCase));
            if (c == null) return false;
            _nav.Focus(c.row); SelectCard(c);
            return true;
        }

        void RefreshBrowserPreview()
        {
            if (_previewBody == null || _browseEvent == null) return;
            _previewBody.Clear();
            if (!string.IsNullOrEmpty(_browseEvent.description)) OuUi.Text(_browseEvent.description, "mxa-note ou-detail-text", _previewBody);
            else if (!string.IsNullOrEmpty(_browseEvent.typeDescription)) OuUi.Text(_browseEvent.typeDescription, "mxa-note ou-detail-text", _previewBody);
            if (_browseEvent.Custom)
            {   // MODS/TRACKS: where the track lives, and the way to its folder
                var m = _browseEvent.mod;
                if (m.Ok) OuUi.Text(_browseEvent.Untamed ? "MX vs ATV UNTAMED  ·  " + m.kindLabel + "  ·  IMPORTED FROM YOUR DISC" : "CUSTOM TRACK  ·  " + m.kindLabel + (string.IsNullOrEmpty(m.author) ? "" : "  ·  BY " + m.author.ToUpperInvariant()), "mxa-note ou-detail-text", _previewBody);   // (a broken one: its description says why)
                OuUi.Text(m.Where + (m.Ok ? "  ·  " + m.level + "  ·  " + OpenWorldCache.SizeText(m.bytes) : "") + "  ·  offline only, no records", "mxa-note ou-detail-text ou-faint", _previewBody);
                var open = OuUi.Button("OPEN MODS FOLDER", "ou-chip", OpenTracksFolder, _previewBody); open.name = "ou-open-mods-detail";
                if (_browseEvent.Broken) return;
            }
            var sum = OuUi.Div("ou-setup-summary ou-setup-summary-small", _previewBody);
            FillSummary(sum, _browseEvent, _setup);
        }

        /// MODS/TRACKS: Mods/Tracks in the desktop's file browser (made with its README when missing).
        static void OpenTracksFolder() => TrackMods.OpenFolder();

        void ShowNothingSelected()
        {
            _preview.style.backgroundImage = new StyleBackground(StyleKeyword.None);
            _previewMap.style.display = DisplayStyle.None;
            _eventBadge.text = "";
            _trackTitle.text = "NO EVENT SELECTED";
            _trackSub.text = "";
            UpdateFavouriteToggle();
            _setupNext?.SetEnabled(false);
            _previewBody?.Clear();
        }

        void ShowEmptyState()
        {
            _empty.Clear();
            string title, text, action = null; Action act = null;
            if (_cards.Count > 0) { title = "NO MATCHES"; text = $"Nothing here matches “{_query.Trim()}”. Try another name, or clear the search."; action = "CLEAR SEARCH"; act = () => { _search.value = ""; _nav.Focus(_lastTrackItem); }; }
            else if (_browse == BrowseFavourites || (UntamedSections && OpenHistory.UntamedSort == 1)) { title = "NO FAVORITES YET"; text = $"Press {OuUi.KeyAlt} on an event, or FAVORITE beside its name, to keep its location here."; }
            else if (_browse == BrowseRecent) { title = "NOTHING RIDDEN YET"; text = (_freeRide ? "Free rides" : "Events") + " you start show up here, newest first."; }
            else if (_browse == BrowseCustom)
            {   // MODS/TRACKS: how to install one
                title = "NO CUSTOM TRACKS YET";
                text = "Put each track in a folder of its own in " + (TrackMods.Folder ?? "Mods/Tracks") + ": Mods/Tracks/<Track Name>/ with its .dx9 files (database, level, package, scene). "
                     + (_freeRide ? "Every custom track can be free-ridden." : "National and Supercross tracks race here; every track is free-ridden in FREE RIDE.")
                     + " A downloaded .zip / .rar / .7z can go in as it is: the game extracts it into a folder of its own. No beta slots: any number of tracks, the game's files untouched.";
                action = "OPEN MODS FOLDER"; act = OpenTracksFolder;
            }
            else { title = "NO EVENTS"; text = "Your install has no event of this kind that the port runs."; }
            OuTheme.Backdrop(OuUi.Div("ou-empty-mark", _empty));
            OuUi.Text(title, "ou-empty-title", _empty);
            OuUi.Text(text, "ou-empty-text", _empty);
            if (action != null)
            {
                var b = OuUi.Button(action, "mxa-start ou-cta ou-empty-action", act, _empty);
                OuTheme.Backdrop(b);
                if (_cards.Count == 0) _lastTrackItem = b;
            }
        }

        /// The search: hides the cards that do not match every word; the count and the empty state follow.
        void ApplyFilter()
        {
            if (_count == null) return;
            var words = (_query ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int shown = 0;
            foreach (var c in _cards)
            {
                c.visible = words.All(w => c.ev.haystack.Contains(w));
                c.row.style.display = c.visible ? DisplayStyle.Flex : DisplayStyle.None;
                if (c.visible) shown++;
            }
            foreach (var h in _cardHeads)
            {   // (a section the search empties: no heading, no chip)
                var show = _cards.Any(c => c.head == h && c.visible) ? DisplayStyle.Flex : DisplayStyle.None;
                h.style.display = show;
                if (_jumpChips.TryGetValue(h, out var chip)) chip.style.display = show;
            }
            if (_jumpRow != null) _jumpRow.style.display = _jumpChips.Values.Any(x => x.style.display != DisplayStyle.None) ? DisplayStyle.Flex : DisplayStyle.None;
            string noun = _cards.Count == 1 ? "EVENT" : "EVENTS";
            _count.text = words.Length > 0 ? $"{shown} OF {_cards.Count} {noun}" : $"{_cards.Count} {noun}";
            bool empty = shown == 0;
            _empty.style.display = empty ? DisplayStyle.Flex : DisplayStyle.None;
            if (empty) ShowEmptyState();
            LayoutCards();
        }

        void ApplyView()
        {
            if (_gridScroll == null) return;
            bool list = OpenHistory.View == 1;
            _trackList.EnableInClassList("ou-view-list", list);
            _trackList.EnableInClassList("ou-view-grid", !list);
            _viewChip.Q<Label>().text = list ? "LIST" : "GRID";
            _gridWidth = 0;
            LayoutCards();
        }

        /// Grid: as many columns as fit (cards at least 220 px wide, 16 px apart), the pictures 16:9; list: full rows.
        void LayoutCards()
        {
            if (_gridScroll == null) return;
            float w = _trackList.contentRect.width - 1f;
            if (float.IsNaN(w) || w < 50f) return;
            _gridWidth = w;
            bool list = OpenHistory.View == 1;
            const float gap = 16f, minCard = 220f;
            int cols = Mathf.Max(1, Mathf.FloorToInt((w + gap) / (minCard + gap)));
            float cw = Mathf.Floor((w + gap) / cols - gap);
            int i = 0;
            VisualElement head = null;
            foreach (var c in _cards)
            {
                if (!c.visible) continue;
                if (c.head != head) { head = c.head; i = 0; }   // (a section starts a row of its own)
                if (list) { c.row.style.width = StyleKeyword.Null; c.row.style.marginRight = StyleKeyword.Null; c.thumb.style.height = StyleKeyword.Null; }
                else
                {
                    c.row.style.width = cw;
                    c.row.style.marginRight = (i % cols) == cols - 1 ? 0f : gap;
                    c.thumb.style.height = Mathf.Round(cw * 9f / 16f);
                }
                i++;
            }
        }

        void UpdateBrowser()
        {
            if (_previewWant != null) ShowPreviewLater();
            UpdateJumpSpy();
            LoadThumbnails();
            // (w-fb-customtrack) an archive's install ended (Content/TrackArchives.cs): the track it made, or why it could not, without leaving the page
            if (_archiveGen != TrackArchives.Generation)
            {
                _archiveGen = TrackArchives.Generation;
                if (TrackMods.Refresh())
                {
                    string key = _browseEvent?.key;
                    _browseEvent = key != null ? OpenContent.Find(key) : null;
                    if (_browseEvent == null && (_browse == BrowseCustom || _browse == BrowseUntamed)) _browseEvent = ModeEvents.FirstOrDefault(e => e.Group == _browse && !e.Broken);
                    BuildFilters(); FillCards();
                }
            }
        }
        int _archiveGen = -1;

        /// The preview's picture and track map of the selected card when they are read (w-menufps: never a wait on the main thread for them).
        OpenEvent _previewWant; bool _previewCleared;
        void ShowPreviewLater()
        {
            var ev = _previewWant;
            if (ev == null || _preview == null) { _previewWant = null; return; }
            var tex = OpenContent.PictureLater(ev, out bool p0);
            var map = OpenContent.MapPictureLater(ev, out bool p1);
            if (!p0)
            {
                _preview.style.backgroundImage = tex ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
                _preview.EnableInClassList("mxa-preview-empty", !tex);
            }
            else if (!_previewCleared) _preview.style.backgroundImage = new StyleBackground(StyleKeyword.None);   // (not the last card's picture under this card's name)
            if (_previewMap != null && (!p1 || !_previewCleared))
            {
                _previewMap.style.backgroundImage = !p1 && map ? new StyleBackground(map) : new StyleBackground(StyleKeyword.None);
                _previewMap.style.display = !p1 && map ? DisplayStyle.Flex : DisplayStyle.None;
            }
            _previewCleared = true;
            if (!p0 && !p1) _previewWant = null;
        }

        /// The pictures of the cards in (or near) view, a few a frame.
        void LoadThumbnails()
        {
            if (_gridScroll == null || _cards.Count == 0) return;
            Rect view = _gridScroll.contentViewport.worldBound;
            if (float.IsNaN(view.height) || view.height < 1f) return;
            view.yMin -= 240f; view.yMax += 480f;
            var watch = Stopwatch.StartNew();
            int loaded = 0;
            foreach (var c in _cards)
            {
                if (c.thumbDone || !c.visible) continue;
                Rect b = c.row.worldBound;
                if (float.IsNaN(b.height) || b.height < 1f || !b.Overlaps(view)) continue;
                var tex = OpenContent.PictureLater(c.ev, out bool pending);   // (read on a worker: the card gets it a few frames later, w-menufps)
                if (pending) continue;
                c.thumbDone = true;
                if (tex) c.thumb.style.backgroundImage = tex;
                c.thumb.EnableInClassList("ou-card-thumb-empty", !tex);
                if (++loaded >= 4 || watch.ElapsedMilliseconds > 12) break;
            }
        }

        /// Every card's picture loaded (tests / captures).
        public void LoadAllThumbnails() { foreach (var c in _cards) c.thumbDone = false; for (int k = 0; k < 64 && _cards.Any(c => c.visible && !c.thumbDone); k++) { foreach (var c in _cards) if (c.visible && !c.thumbDone) { c.thumbDone = true; var t = OpenContent.Picture(c.ev); if (t) c.thumb.style.backgroundImage = t; } } }

        // ------------------------------------------------------------------------------------------------ favourites

        void ToggleFavourite()
        {
            var f = _nav.Focused;
            var c = f != null ? _cards.Find(x => x.row == f) : null;
            var ev = c?.ev ?? _browseEvent;
            if (ev == null) return;
            bool on = OpenHistory.ToggleFavourite(ev.Location);
            foreach (var x in _cards) if (x.ev.Location == ev.Location) x.star.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            UpdateFavouriteToggle();
            if (_filterCounts.TryGetValue(BrowseFavourites, out var l)) l.text = Entries(BrowseFavourites).Count.ToString();
        }

        void UpdateFavouriteToggle()
        {
            if (_favToggle == null) return;
            bool has = _browseEvent != null, on = has && OpenHistory.IsFavourite(_browseEvent.Location);
            _favToggle.style.visibility = has ? Visibility.Visible : Visibility.Hidden;
            _favToggle.EnableInClassList("ou-fav-on", on);
            _favToggle.Q<Label>().text = on ? "FAVORITE" : "ADD TO FAVORITES";
        }

        // ------------------------------------------------------------------------------------------------ preview

        static void ShowPreview(OpenEvent ev, VisualElement shot, VisualElement mapEl)
        {
            var tex = OpenContent.Picture(ev);
            shot.style.backgroundImage = tex ? new StyleBackground(tex) : new StyleBackground(StyleKeyword.None);
            shot.EnableInClassList("mxa-preview-empty", !tex);
            var map = OpenContent.MapPicture(ev);
            if (mapEl == null) return;
            mapEl.style.backgroundImage = map ? new StyleBackground(map) : new StyleBackground(StyleKeyword.None);
            mapEl.style.display = map ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// What the setup comes to: chips (event, field, duration, vehicle, class, rider, the world).
        void FillSummary(VisualElement sum, OpenEvent ev, OpenSetup s)
        {
            using var perf = Platform.ReflexMenuPerf.Measure("setup summary");
            sum.Clear();
            if (ev == null || s == null) return;
            var e = ev.ev;
            OuTheme.Chip(sum, "EVENT", ev.typeName, true);
            bool weekend = ChampFormatOn(ev);   // RESTORED CONTENT: the FORMAT row's CHAMPIONSHIP WEEKEND (OpenShell.ChampWeekend.cs)
            if (weekend) OuTheme.Chip(sum, "FORMAT", "CHAMPIONSHIP WEEKEND", true);
            if (s.practice)
            {   // PRACTICE: you alone, laps until you stop
                OuTheme.Chip(sum, "PRACTICE", "UNLIMITED LAPS  ·  SOLO", true);
            }
            else if (s.Rules(e))
            {
                int ai = s.Ai(e);
                OuTheme.Chip(sum, "FIELD", ai > 0 ? s.Riders(e) + " RIDERS" : "SOLO");   // RIDER CAP: the setup's RIDERS (12 = the full gate)
                OuTheme.Chip(sum, "AI", OpenContent.AiName(ai));
                var d = s.Durations(e, out bool laps, out string singular, out string plural); int di = s.DurationIndex(d);
                if (di >= 0 && !(weekend && Reflex.Port.RxCore.RxChampWeekend.DisciplineOf(ev.activity) <= Reflex.Port.RxCore.RxChampWeekend.Supercross)) OuTheme.Chip(sum, "DURATION", d[di] + " " + OpenContent.Str(d[di] > 1 ? plural : singular, laps ? (d[di] > 1 ? "LAPS" : "LAP") : "").ToUpperInvariant());
            }
            else OuTheme.Chip(sum, "RIDE", "NO LAPS  ·  NO RIVALS");
            OuTheme.Chip(sum, "VEHICLE", OpenContent.VehicleTypeName(s.Type(e)));
            int cls = s.Class(e); if (cls >= 0 && s.Rules(e)) OuTheme.Chip(sum, "CLASS", OpenContent.ClassName(cls));
            int rider = s.Rider(e);
            OuTheme.Chip(sum, "RIDER", OpenSetup.Riders(e, s.Type(e)).FirstOrDefault(r => r.id == rider).name ?? "YOUR RIDER");
            if (s.OffEvent(e)) OuTheme.Chip(sum, "ANY VEHICLE", "NOT THE EVENT'S OWN  ·  NO RECORDS", true);   // (core/plan/ANY_VEHICLE.md)
            int ms = OpenSetup.MapScalePercent(e);
            if (ms != Reflex.Port.RxCore.RxMapScale.DefaultPercent) OuTheme.Chip(sum, "MAP SCALE", Reflex.Port.RxCore.RxMapScale.Label(ms) + "  ·  NO RECORDS", true);
            int wx = s.Weather; if (wx != 0) OuTheme.Chip(sum, "WEATHER", Reflex.Port.Rendering.ReflexWeather.Names[wx] + "  ·  " + Reflex.Port.Rendering.ReflexWeather.IntensityNames[s.WeatherIntensity], true);
            int er = s.Erosion; if (er != Reflex.Port.RxCore.RxTrackWear.DefaultErosion) OuTheme.Chip(sum, "TRACK EROSION", Reflex.Port.RxCore.RxTrackWear.ErosionName(er), true);
            string world = WorldText(e, s);
            _summaryWorld = world;
            OuTheme.Chip(sum, "WORLD", world);
        }

        /// The WORLD chip's text: the event's built world and its size, BUILDING…, or FIRST RIDE BUILDS IT.
        static string WorldText(ReflexEvents.Event e, OpenSetup s)
        {
            using var perf = Platform.ReflexMenuPerf.Measure("world files check");
            try
            {
                var w = s.World(e);
                return w.Ready ? "BUILT  ·  " + OpenWorldCache.SizeText(OpenWorldCache.SizeOf(w)) : w.Building ? "BUILDING…" : "FIRST RIDE BUILDS IT";
            }
            catch (Exception) { return "-"; }
        }
        /// The WORLD chip the setup page's summary shows (its refresh every second rebuilds the chips only when this changed).
        string _summaryWorld;

        const int ReflexWorldFilesFull = Content.ReflexWorldFiles.FullGateOpponents;
    }
}
