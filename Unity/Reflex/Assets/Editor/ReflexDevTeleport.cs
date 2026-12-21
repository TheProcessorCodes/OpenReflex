// DEVELOPER TELEPORT (editor only, issue #58): Reflex > Dev > Teleport. In Play mode, puts the local rider at a typed spot (game feet, the
// core's frame: the coordinates rt.Bike.position reports and the issue's check spots use) with a heading, at once. It is the SPAWN MARKER's
// own respawn (OpenReflexSimulation.SpawnAt instant: core rx_session_spawn_at_instant, the game's reset at that spot), so the core's gate
// applies: a human's Free Ride or PRACTICE, not paused, no reset running. On a MESH GROUND world (the Untamed free ride worlds) the core
// puts the spot on the mesh ground the given y stands on (the floor at or just under y, else the highest ground) and refuses a spot with no
// ground at all (3). Saved spots live in EditorPrefs (this machine only). Nothing of the shipped game uses this file.
using System;
using System.Collections.Generic;
using System.Globalization;
using Reflex.Port.Options;
using Reflex.Port.OriginalWorld;
using UnityEditor;
using UnityEngine;

namespace Reflex.Port.EditorTools
{
    public sealed class ReflexDevTeleport : EditorWindow
    {
        const string PrefsKey = "Reflex.DevTeleport.Spots";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [Serializable] struct Spot { public string name; public float x, y, z, heading; }

        // the in-game check spots of issue #58 (the overhangs' y: the measured ground + 2)
        static readonly Spot[] Issue58 =
        {
            S("diner lot", 150, 205, -850), S("road A start", -410, 263, 340), S("road A edge", 2800, 198, -470), S("road B edge", 2800, 390, 2670),
            S("adobe alcove entry", 330, 120, 1686), S("adobe wall", 270, 110, 1745), S("adobe roof", 230, 146, 1745),
            S("overhang 1", -900, 611, 2400), S("overhang 2", -250, 673, 850), S("picnic tables", -2048, 268, 1709), S("party tent", 827, 250, 645),
            S("diner roof", 130, 225, -875), S("waypoint rim", -250, 246, -292), S("ledge", 115, 270, 680), S("gate 9 descent", 731, 219, -1620),
        };
        static Spot S(string n, float x, float y, float z, float h = 0) => new Spot { name = n, x = x, y = y, z = z, heading = h };

        float x, y, z, heading;
        string newName = "";
        List<Spot> spots;
        Vector2 scroll;
        volatile int answer = int.MinValue;   // the core's answer, written on the simulation worker
        string status = "";
        double lastRepaint;

        [MenuItem("Reflex/Dev/Teleport")]
        static void Open() { var w = GetWindow<ReflexDevTeleport>("Teleport"); w.minSize = new Vector2(340, 300); w.Show(); }

        void OnEnable() { LoadSpots(); EditorApplication.update += Tick; }
        void OnDisable() { EditorApplication.update -= Tick; }

        void Tick()
        {
            int a = answer;
            if (a != int.MinValue) { answer = int.MinValue; status = Describe(a); Repaint(); }
            if (EditorApplication.isPlaying && EditorApplication.timeSinceStartup - lastRepaint > 0.1) { lastRepaint = EditorApplication.timeSinceStartup; Repaint(); }
        }

        static string Describe(int rc)
        {
            switch (rc)
            {
                case 0: return "0  OK: teleported";
                case 1: return "1  no session / the session is in its error state";
                case 2: return "2  refused: not a Free Ride or PRACTICE (or a bad pose)";
                case 3: return "3  not now (paused, a reset running, not racing) or no ground at that spot";
                case -1: return "-1  the loaded core has no spawn-at export (an old core)";
                default: return rc + "  (unknown answer)";
            }
        }

        static bool TryRider(OriginalWorldRuntime rt, out Vector3 pos, out float hdg)
        {
            pos = default; hdg = 0;
            if (!rt || !rt.Running) return false;
            var b = rt.Bike;
            if (b.position == null || b.position.Length < 3 || b.orientation == null || b.orientation.Length < 4) return false;
            pos = new Vector3(b.position[0], b.position[1], b.position[2]);
            if (float.IsNaN(pos.x + pos.y + pos.z)) return false;
            var f = new Quaternion(b.orientation[0], b.orientation[1], b.orientation[2], b.orientation[3]) * Vector3.forward;
            hdg = new Vector2(f.x, f.z).sqrMagnitude > 1e-6f ? Mathf.Repeat(Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 360f) : 0f;
            return true;
        }

        void OnGUI()
        {
            bool playing = EditorApplication.isPlaying;
            var rt = playing ? ReflexClientLive.Runtime : null;
            if (!playing) EditorGUILayout.HelpBox("Play mode only: enter Play mode and start a Free Ride (or PRACTICE).", MessageType.Info);
            else if (!rt || !rt.Running) EditorGUILayout.HelpBox("No ride running.", MessageType.Info);
            else
            {
                string why = OriginalSpawnMarker.Unavailable(rt);
                if (why.Length > 0) EditorGUILayout.HelpBox(why + " (the core will refuse)", MessageType.Warning);
            }

            // the live readout
            bool haveRider = TryRider(rt, out var cur, out var curH);
            EditorGUILayout.LabelField("Rider now", haveRider ? string.Format(Inv, "x {0:0.0}   y {1:0.0}   z {2:0.0}   heading {3:0}°", cur.x, cur.y, cur.z, curH) : "-", EditorStyles.boldLabel);
            if (haveRider && rt.paused) EditorGUILayout.LabelField(" ", "(paused: the core answers 3 until the ride runs)");

            EditorGUILayout.Space();
            x = EditorGUILayout.FloatField("x (ft)", x);
            y = EditorGUILayout.FloatField("y (ft)", y);
            z = EditorGUILayout.FloatField("z (ft)", z);
            using (new EditorGUILayout.HorizontalScope())
            {
                heading = EditorGUILayout.FloatField("Heading (°)", heading);
                if (GUILayout.Button("+Z", EditorStyles.miniButtonLeft, GUILayout.Width(30))) heading = 0;
                if (GUILayout.Button("+X", EditorStyles.miniButtonMid, GUILayout.Width(30))) heading = 90;
                if (GUILayout.Button("-Z", EditorStyles.miniButtonMid, GUILayout.Width(30))) heading = 180;
                if (GUILayout.Button("-X", EditorStyles.miniButtonRight, GUILayout.Width(30))) heading = 270;
            }
            EditorGUILayout.LabelField(" ", "0° = +Z, 90° = +X (game frame)", EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!haveRider))
                    if (GUILayout.Button("Use current position")) { x = Round(cur.x); y = Round(cur.y); z = Round(cur.z); heading = Mathf.Round(curH); GUI.FocusControl(null); }
                using (new EditorGUI.DisabledScope(!playing || !rt || !rt.Running))
                    if (GUILayout.Button("Go", GUILayout.Height(24))) Go(rt, x, y, z, heading);
            }
            if (status.Length > 0) EditorGUILayout.HelpBox("Core answer: " + status, status.StartsWith("0 ", StringComparison.Ordinal) ? MessageType.None : MessageType.Warning);

            // saved spots
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Saved spots", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                newName = EditorGUILayout.TextField(newName);
                if (GUILayout.Button("Save fields as", GUILayout.Width(100)))
                {
                    string n = string.IsNullOrWhiteSpace(newName) ? string.Format(Inv, "spot {0:0} {1:0} {2:0}", x, y, z) : newName.Trim();
                    spots.Add(new Spot { name = n.Replace("|", "/"), x = x, y = y, z = z, heading = heading }); SaveSpots(); newName = ""; GUI.FocusControl(null);
                }
            }
            int remove = -1, up = -1;
            scroll = EditorGUILayout.BeginScrollView(scroll);
            for (int i = 0; i < spots.Count; i++)
            {
                var s = spots[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(new GUIContent(s.name, string.Format(Inv, "({0:0.#}, {1:0.#}, {2:0.#}) heading {3:0}°", s.x, s.y, s.z, s.heading)), GUILayout.MinWidth(80));
                    EditorGUILayout.LabelField(string.Format(Inv, "{0:0}, {1:0}, {2:0}", s.x, s.y, s.z), EditorStyles.miniLabel, GUILayout.Width(110));
                    if (GUILayout.Button("Load", EditorStyles.miniButtonLeft, GUILayout.Width(40))) { x = s.x; y = s.y; z = s.z; heading = s.heading; GUI.FocusControl(null); }
                    using (new EditorGUI.DisabledScope(!playing || !rt || !rt.Running))
                        if (GUILayout.Button("Go", EditorStyles.miniButtonMid, GUILayout.Width(32))) { x = s.x; y = s.y; z = s.z; heading = s.heading; Go(rt, s.x, s.y, s.z, s.heading); }
                    if (GUILayout.Button("▲", EditorStyles.miniButtonMid, GUILayout.Width(22))) up = i;
                    if (GUILayout.Button("X", EditorStyles.miniButtonRight, GUILayout.Width(22))) remove = i;
                }
            }
            EditorGUILayout.EndScrollView();
            if (up > 0) { var t = spots[up]; spots[up] = spots[up - 1]; spots[up - 1] = t; SaveSpots(); }
            if (remove >= 0 && EditorUtility.DisplayDialog("Teleport", "Delete the saved spot \"" + spots[remove].name + "\"?", "Delete", "Keep")) { spots.RemoveAt(remove); SaveSpots(); }
            if (GUILayout.Button("Add the issue #58 check spots that are missing"))
            {
                foreach (var d in Issue58) if (!spots.Exists(s => s.name == d.name)) spots.Add(d);
                SaveSpots();
            }
        }

        static float Round(float v) => Mathf.Round(v * 10f) / 10f;

        void Go(OriginalWorldRuntime rt, float px, float py, float pz, float hdg)
        {
            var open = rt ? rt.SimDriver?.Open : null;
            if (open == null) { status = "no Open Reflex simulation in this ride"; return; }
            if (float.IsNaN(px + py + pz + hdg) || float.IsInfinity(px + py + pz + hdg)) { status = "the fields must be numbers"; return; }
            float r = hdg * Mathf.Deg2Rad;
            status = "sent...";
            answer = int.MinValue;
            open.SpawnAt(px, py, pz, Mathf.Sin(r), Mathf.Cos(r), rc => answer = rc, instant: true);
            Debug.Log(string.Format(Inv, "[DevTeleport] spawn at ({0:0.0}, {1:0.0}, {2:0.0}) heading {3:0}°", px, py, pz, hdg));
        }

        // ---- EditorPrefs: one line per spot, "name|x|y|z|heading"
        void LoadSpots()
        {
            spots = new List<Spot>();
            if (!EditorPrefs.HasKey(PrefsKey)) { spots.AddRange(Issue58); SaveSpots(); return; }
            foreach (var line in EditorPrefs.GetString(PrefsKey, "").Split('\n'))
            {
                var p = line.Split('|');
                if (p.Length != 5) continue;
                if (float.TryParse(p[1], NumberStyles.Float, Inv, out float a) && float.TryParse(p[2], NumberStyles.Float, Inv, out float b) &&
                    float.TryParse(p[3], NumberStyles.Float, Inv, out float c) && float.TryParse(p[4], NumberStyles.Float, Inv, out float h))
                    spots.Add(new Spot { name = p[0], x = a, y = b, z = c, heading = h });
            }
        }
        void SaveSpots()
        {
            var lines = new List<string>();
            foreach (var s in spots) lines.Add(string.Format(Inv, "{0}|{1}|{2}|{3}|{4}", s.name, s.x, s.y, s.z, s.heading));
            EditorPrefs.SetString(PrefsKey, string.Join("\n", lines));
        }
    }
}
