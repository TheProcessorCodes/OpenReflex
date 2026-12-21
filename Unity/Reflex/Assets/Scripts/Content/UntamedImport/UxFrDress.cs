// MX vs ATV Untamed converter: what a free ride world holds of the event sub-scenes (plan-option3 part F, 2026-11-20). Since UxBuildTrack/12
// (2026-12-15) that is nothing a rider sees: a free ride map is one to one with Untamed's free ride (Skip below: only entities of the Base
// and FreeRide sub-scenes stay), so what follows describes the merge and the level record, not what is drawn. Every
// free ride world (UxCommon.IsFrWorld); no other row reaches this file's work, so the stadiums, nationals and freestyle worlds stay
// byte-identical.
//
// A free ride world merges Base + ChampionshipFreestyle + UxCommon.FR_WORLD_SUBSCENES (ChampionshipNational, FreeRide). The supermoto
// course keeps its own dressing in one more sub-scene; this file adds it to the merge after the others (the first occurrence of an
// entity id still wins, so whatever the four already hold is unchanged) when the world has it (a world without one simply adds
// nothing). The opencross courses' and the waypoint race's sub-scenes are not merged (SubScenes: their dressing blocked the free ride
// lines). What the sub-scene brings is classified by the race build's policy table as every other entity of a free
// ride world is (UxLevel.Classify, then the free ride world's '+fmxworld' rule that drops the race-only types: triggers, pop-up /
// pop-down bales, drop gates, 30 s boards, hole shot lights). Measured over the ten worlds when the event sub-scenes' dressing was still kept (history: Skip now drops all of it):
//   kept (dressing)  PhysicsRSData (hay bales, tyres, cones), CollisionRSData (camera towers; until UxBuildTrack/11 the waypoint race's WaypointMarker posts:
//                    static markers that show the route), ModelRSData (camera bases), BannerInstanceRSData (the --dress banner poles)
//   dropped (policy) AnimEntity* (camera people, pit crew, score tower judges), SXSeatedCameraMan, MXCameraPath, MXReplayTowerCamera,
//                    AudioCrowdEmitter, OnFieldCrowdMap, SingleBanner, StartEntitySnakeTag, TriggerRSData / PopUp / PopDown (+fmxworld)
//   dropped (here)   the types the policy table does not name, which only the event sub-scenes bring: Drops below (race or mini-game
//                    logic: they mean nothing without the event that drives them).
using System;
using System.Collections.Generic;
using Reflex.Port.Content.AliveImport;

namespace Reflex.Port.Content.UntamedImport
{
    public static class UxFrDress
    {
        /// The sub-scenes a free ride world merges after UxCommon.FR_WORLD_SUBSCENES (each only when the world has it): the supermoto
        /// course's dressing. NOT the opencross courses' (ChampionshipOpencross, ChampionshipOpencross1) nor the waypoint race's
        /// (ChampionshipWaypointRace): until UxBuildTrack/11 every world merged the waypoint race's sub-scene, and Copper Valley, Lakewood
        /// and Pine Lakes their opencross sub-scenes too (issues #63, #64, #66). Those courses run across the open land, and their fence,
        /// bale, pylon and barrier rows, tents, camera towers and gate posts stood across the free ride lines (the players' report,
        /// 2026-12-14: "Untamed free ride maps have opencross and waypoint props, blocking many free ride lines"; Pine Lakes alone: Untamed's
        /// free ride line crossed the opencross rows at 28 places). Untamed's own free ride shows none of them: they are in no FreeRide
        /// sub-scene. Measured on the UxBuildTrack/10 builds, the kept entities that only these sub-scenes brought and that are gone now:
        /// Copper Valley 1,019, Kittery Point 991 (the waypoint race's pylons, bales, fences, barriers, parked cars), Pine Lakes 863,
        /// Lakewood 99 (with the opencross finish arch), and the waypoint race's 20 WaypointMarker gate posts on Del Sol, Greenfield, Split
        /// Oak and Sutherlin Valley. What an opencross course or the waypoint race shares with the national, supermoto or freestyle
        /// sub-scenes or with Untamed's free ride stays (first occurrence wins: it never came from these sub-scenes). The roaming riders
        /// still ride the opencross laps and the waypoint route (UxFrLines reads the lines and the gates itself), and the courses
        /// themselves are the event tracks (UxEvent: "<world>-opx", "<world>-wp"), dressed as before.
        public static readonly string[] SubScenes = { "ChampionshipSupermoto" };
        /// The extra sub-scenes a world merges, in merge order.
        public static List<string> SubScenesOf(UxLevelRow lv) => new List<string>(SubScenes);
        /// The Untamed sub-scenes a free ride loads (UxFrSound.SubScenes says the same of the emitters, with one more emitter on Sutherlin Valley: its WorldSubScenes). The owner's rule (2026-12-15): a free
        /// ride map is one to one with Untamed's free ride, so an entity that is in neither is not in the world, whatever sub-scene of the
        /// merge brought it: the national's, the freestyle compound's and the supermoto course's fences, bales, banners, towers and
        /// people. What those courses share with Untamed's free ride is in the FreeRide sub-scene under the same ids (Clearwater: 889 of
        /// its entities, the hay bale rows among them) and stays. Measured on the builds before this rule, kept entities that go:
        /// Lakewood 2,085, Copper Valley 1,798, Pine Lakes 1,822, Del Sol 1,626, Greenfield 1,490, Split Oak 1,400, Sutherlin Valley
        /// 1,093, Kittery Point 899, Crawley Creek 880, Clearwater 820. The merge itself is unchanged (the level record still lists every
        /// entity, with why it is left out; the sound rows and the roaming riders' lines read the event sub-scenes as before).
        public static readonly string[] FreeRideSubScenes = { "Base", "FreeRide" };
        public const string SKIP_RULE = "frdress:skip";
        /// level.json `present` of an entity: it is in a sub-scene Untamed's free ride loads (no list: yes).
        public static bool InFreeRide(List<object> present)
        {
            if (present == null) return true;
            foreach (object p in present) if (p is string ps && Array.IndexOf(FreeRideSubScenes, ps) >= 0) return true;
            return false;
        }
        /// The level stage's class of a merged entity after the policy chain, on a free ride world: an entity Untamed's free ride does not
        /// hold is dropped (also one the policy dropped already: UxFrAnim places people and animated models from dropped entities, and
        /// none of this rule).
        public static (string cls, string reflex, string reason, string rule) Skip(UxLevelRow lv, List<object> present, (string cls, string reflex, string reason, string rule) c)
        {
            if (!Enabled(lv) || c.cls == null || InFreeRide(present)) return c;
            return ("drop", null, "free ride world: not in Untamed's free ride (in neither the Base nor the FreeRide sub-scene)" + (c.cls == "drop" ? "; the policy dropped it too (" + c.rule + ")" : ""), SKIP_RULE);
        }
        public static bool Enabled(UxLevelRow lv) => UxCommon.IsFrWorld(lv);
        public const string RULE = "frdress:race";

        /// The race-logic types of the event sub-scenes that the policy table does not name: dropped on a free ride world (recorded with
        /// the reason; not an unknown type).
        static readonly (string type, string reason)[] Drops =
        {
            ("WaypointGateRSData", "waypoint race gate: the trigger volume a waypoint race counts (race logic)"),
            ("SectionRaceTriggerRSData", "section race start / end trigger (race logic)"),
            ("GraffitiCapturePointRSData", "graffiti mini-game capture point: its marker is a capture target of the game (mini-game logic)"),
            ("GraffitiStartRSData", "graffiti mini-game start (mini-game logic)"),
        };

        /// The level stage's class of an entity on a free ride world: a type of Drops the policy table left unknown is dropped here.
        public static (string cls, string reflex, string reason, string rule) Reclass(UxLevelRow lv, string etype, (string cls, string reflex, string reason, string rule) c)
        {
            if (c.cls != null || !Enabled(lv)) return c;
            foreach (var d in Drops) if (d.type == etype) return ("drop", null, "free ride world (plan-option3 part F): " + d.reason, RULE);
            return c;
        }

        /// level.json's 'policy_fr' (a free ride world only): the Drops rows in the policy table's form.
        public static JObj PolicyJson()
        {
            var o = new JObj();
            foreach (var d in Drops) o.Set(d.type, new JObj().Set("cls", "drop").Set("reflex", null).Set("note", d.reason).Set("design", false));
            return o;
        }

        /// The merge's extra sub-scenes the world has, in SubScenesOf order (short name, sub-scene).
        public static List<KeyValuePair<string, UxXSubScene>> Present(UxLevelRow lv, List<KeyValuePair<string, UxXSubScene>> byShort)
        {
            var o = new List<KeyValuePair<string, UxXSubScene>>();
            if (!Enabled(lv)) return o;
            foreach (string s in SubScenesOf(lv))
            {
                int at = byShort.FindIndex(kv => kv.Key == s);
                if (at >= 0) o.Add(byShort[at]);
            }
            return o;
        }
    }
}
