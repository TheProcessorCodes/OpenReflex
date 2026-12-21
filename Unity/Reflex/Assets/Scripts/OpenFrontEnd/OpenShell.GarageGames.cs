// The game chips over a gear type's list (GARAGE > RIDER > HELMET ...), after the track browser's game filter: ALL, then one chip per game
// the list's pieces come from, in the games' release order (OpenContent.Games: Unleashed, Untamed, Reflex, Alive; the gear / kit packs as
// MODS last). A chip lists that game's product lines and pieces only. ALL is on whenever the list is entered (a level of its own: GLevel.chip
// starts empty); coming back up from a product line keeps the chip it was left on. A list of one game has no bar. Y / F jumps between the
// list and the chips (OpenShell.GarageFilters.cs: GarageFilterJump). The chips look like the vehicle list's (.ou-gfchip).
// Test hooks: garage-game-<all|unleashed|untamed|reflex|alive|custom>; GarageGameChip.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public sealed partial class OpenShell
    {
        /// Tests: the game chip that is on in the list on show ("" ALL, else the game's code: "untamed").
        public string GarageGameChip => GTop?.chip ?? "";

        /// The game a piece of gear comes from: an imported MX vs ATV Alive / Untamed piece, a gear / kit pack's (MODS), else the game's own
        /// (its DLC and the built-in GEICO kits included).
        static OpenContent.Game GarageGearGame(GarageItem i) =>
            i.rx != null ? (i.rx.Source == "UNTAMED" ? OpenContent.Game.Untamed : OpenContent.Game.Alive)
            : i.kit != null && !i.kit.pack.builtIn ? OpenContent.Game.Custom : OpenContent.Game.Reflex;

        static string GarageGameCode(OpenContent.Game g) => g.ToString().ToLowerInvariant();
        static string GarageGameLabel(OpenContent.Game g) => g == OpenContent.Game.Custom ? "MODS" : OpenContent.GameChip(g);

        /// The chip bar as the list's first row, and the groups the chip that is on leaves (all of them: no bar, ALL).
        List<GarageGroup> GarageGameChips(List<GarageGroup> groups, Func<GarageItem, OpenContent.Game> gameOf)
        {
            var top = GTop;
            var games = OpenContent.Games.Where(g => groups.Any(x => x.items.Any(i => gameOf(i) == g))).ToList();
            if (games.Count < 2) { if (top != null) top.chip = null; return groups; }
            string on = top?.chip ?? "";
            if (on.Length > 0 && !games.Any(g => GarageGameCode(g) == on)) on = "";   // (that game's pieces went away)
            if (top != null) top.chip = on.Length > 0 ? on : null;

            GarageFiltersReset();
            garageFilters = OuUi.Div("ou-gfilters ou-ggames", garageRows); garageFilters.name = "garage-games";
            garageFilters.RegisterCallback<FocusInEvent>(_ => { if (garageScroll != null && !OuUi.HoverFocusing) garageScroll.scrollOffset = Vector2.zero; });
            var row = OuUi.Div("ou-gfilter-row", garageFilters);
            void Chip(string code, string label, int count)
            {
                string name = "garage-game-" + code;
                var c = OuUi.Button(label, "ou-gfchip", () =>
                {
                    if (GTop == null) return;
                    GTop.chip = code == "all" ? null : code;
                    GTop.focus = name;
                    garageScroll.scrollOffset = Vector2.zero;
                    RebuildGarageLevel(name);
                }, row);
                c.name = name;
                OuUi.Text(count.ToString(), "ou-gfchip-n", c).pickingMode = PickingMode.Ignore;
                c.EnableInClassList("ou-gfchip-on", code == "all" ? on.Length == 0 : code == on);
                c.RegisterCallback<FocusInEvent>(_ => GarageLevelIdle());
            }
            Chip("all", "ALL", groups.Sum(x => x.items.Count));
            foreach (var g in games) Chip(GarageGameCode(g), GarageGameLabel(g), groups.Sum(x => x.items.Count(i => gameOf(i) == g)));
            if (on.Length == 0) return groups;
            return groups.Where(x => x.items.Any(i => GarageGameCode(gameOf(i)) == on)).ToList();
        }
    }
}
