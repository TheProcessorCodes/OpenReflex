// MX vs ATV Unleashed -> Open Reflex level files: the orchestrator, port of tools/unleashed/import_library.py convert() (and of
// environment.py). One call converts one track of the player's Unleashed (data/<id>.pak, UI.pak, ...) into the files of a level of the
// game library, byte for byte what the Python pipeline writes:
//   Database/UNL_<id>.dx9.{level,database,scene}                       UnDescriptors (from the player's own Reflex library)
//   Assets/unleashed/UNL_<id>/terrain.rxheight, colour.rxcolour        UnTerrain
//   .../race.rxrace (when the course is a closed circuit)              UnRace
//   .../terrain-style.json, surface.rxsurface, ruts.json, preview.rximage, map.rximage    UnAppearance
//   .../level.json                                                     here (with the scenery side's report)
//   .../scenery.rxscenery, collision.rxcollision, vegetation, toys, start gate, funnel, stadium lights, Reflex donor scenery
//                                                                      the scenery side: UnConvert.Scenery (see the seam below)
// Nothing here uses the engine, and nothing is written: the caller gets the files and decides where they go.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UntamedImport;

namespace Reflex.Port.Content.UnleashedImport
{
    /// One row of tools/unleashed/tracks.json.
    public sealed class UnCatalogEntry
    {
        public string id, name, category;
        /// The key of its look in terrain_profiles.json.
        public string terrain_profile;
        /// MX Unleashed (PS2) rows only (mxu_tracks.json): the disc's own id ("nat01"), and the level's light ("day", "dusk", "night",
        /// "stadium_night", "indoor") and day sky ("partly_cloudy", "overcast"), which the PC tracks take from the tables below.
        public string source, environment, sky;
        /// MX Unleashed rows only: race route edge points to put where the track's tuff blocks are (rows of from x z, to x z in level space:
        /// UnRace.MoveEdges), or null.
        public double[][] edge_moves;
    }

    /// What the scenery side is given (the arguments of scenery.convert, startgate.write and stadium_lights.write).
    public sealed class UnSceneryCall
    {
        /// The folder holding <id>.pak, Env.pak, UI.pak ...; the player's Reflex library root.
        public string sourceDataDir, reflexRoot;
        /// "Nat04"; "UNL_Nat04".
        public string track, level;
        /// The terrain centre in source coordinates (level x = source x - centerX, level z = source z - centerZ) and max(extent).
        public double centerX, centerZ, extent;
        /// The track's .scn, latin-1 decoded.
        public string sceneText;
        /// The level's terrain.rxheight and race.rxrace (null: no race) as they will be written: the start gate is seated on them.
        public byte[] terrainHeight, race;
        /// The source terrain (heights, Sample(x, z) in source coordinates) and the parsed course (null: none).
        public UnTerrain terrain; public UnTdf course;
        /// fraction 0..1 of the scenery side's own work.
        public Action<string, float> progress;
        public CancellationToken ct;
    }

    /// What the scenery side returns.
    public sealed class UnSceneryFiles
    {
        /// File name inside Assets/unleashed/<level>/ ("scenery.rxscenery", "vegetation.json", "startgate.rxgate", ...) -> bytes.
        public Dictionary<string, byte[]> files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        /// scenery.convert's report: level.json's "scenery" (its "materialRules" becomes "material_rules"). Keys in Python's order.
        public JObj report;
        /// startgate.write's report entry (position, direction, source), or null when the level has no start gate.
        public JObj startGate;
        /// MX Unleashed free ride: what the 2004 game lays over the ground (UnGroundSheet), or nothing.
        public List<UnGroundSheet> groundSheets = new List<UnGroundSheet>();
    }

    public static class UnConvert
    {
        public const string LevelPrefix = "UNL_";

        // ------------------------------------------------------------------------------------------------ THE SCENERY SEAM
        /// The scenery side of the conversion (UnScenery through UnSceneryHook: scenery.convert, startgate.write, stadium_lights.write).
        /// A test may replace it; null leaves the terrain side only ("scenery": null in level.json), which is not a complete level.
        public static Func<UnSceneryCall, UnSceneryFiles> Scenery = UnSceneryHook.Run;
        // -----------------------------------------------------------------------------------------------------------------

        static IReadOnlyList<UnCatalogEntry> s_catalog;

        /// tools/unleashed/tracks.json, in the file's order.
        public static IReadOnlyList<UnCatalogEntry> Catalog
        {
            get
            {
                var c = s_catalog;
                if (c != null) return c;
                var list = new List<UnCatalogEntry>();
                foreach (var row in UnJson.Arr(UnJson.Loads(UnData.Text(UnData.Tracks))))
                {
                    var o = UnJson.Obj(row);
                    list.Add(new UnCatalogEntry { id = o.Get("id") as string, name = o.Get("name") as string, category = o.Get("category") as string, terrain_profile = o.Get("terrain_profile") as string });
                }
                return s_catalog = list;
            }
        }

        static IReadOnlyList<UnCatalogEntry> s_mxu;

        /// MX Unleashed (PS2, 2004): the tracks of mxu_tracks.json. Their ids carry MxuPrefix ("MxuNat01"), because the disc's own ids
        /// (nat01, sx01 ...) are the PC game's ids for other tracks.
        public static IReadOnlyList<UnCatalogEntry> MxuCatalog
        {
            get
            {
                var c = s_mxu;
                if (c != null) return c;
                var list = new List<UnCatalogEntry>();
                foreach (var row in UnJson.Arr(UnJson.Loads(UnData.Text(UnData.MxuTracks))))
                {
                    var o = UnJson.Obj(row);
                    list.Add(new UnCatalogEntry { id = o.Get("id") as string, name = o.Get("name") as string, category = o.Get("category") as string, terrain_profile = o.Get("terrain_profile") as string,
                                                  source = o.Get("source") as string, environment = o.Get("environment") as string, sky = o.Get("sky") as string, edge_moves = Moves(o.Get("edge_moves")) });
                }
                return s_mxu = list;
            }
        }

        static double[][] Moves(object v)
        {
            if (v == null) return null;
            var rows = new List<double[]>();
            foreach (var row in UnJson.Arr(v))
            {
                var r = UnJson.Arr(row);
                if (r.Count != 4) throw new UnValueError("mxu_tracks.json: an edge_moves row is from x z, to x z");
                rows.Add(new[] { Convert.ToDouble(r[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToDouble(r[1], System.Globalization.CultureInfo.InvariantCulture),
                                 Convert.ToDouble(r[2], System.Globalization.CultureInfo.InvariantCulture), Convert.ToDouble(r[3], System.Globalization.CultureInfo.InvariantCulture) });
            }
            return rows.ToArray();
        }

        public const string MxuPrefix = UnTrackId.MxuPrefix;
        public static bool IsMxu(string track) => UnTrackId.IsMxu(track);
        public static string Family(string track) => UnTrackId.Family(track);
        public static bool IsSupercross(string track) => UnTrackId.IsSupercross(track);

        /// The catalogue row of a track id (either game), or null.
        public static UnCatalogEntry Find(string id)
        {
            if (IsMxu(id)) { foreach (var e in MxuCatalog) if (e.id == id) return e; return null; }
            foreach (var e in Catalog) if (e.id == id) return e;
            return null;
        }

        // environment.py
        static readonly HashSet<string> Night = new HashSet<string> { "Nat12", "Nat16", "SM01", "FS13" };
        static readonly HashSet<string> StadiumNight = new HashSet<string> { "SX05", "SX08", "SX12", "SX17", "FS02", "FS03" };
        static readonly HashSet<string> Indoor = new HashSet<string> { "SX03", "SX07", "SX10", "SX11", "SX14", "SX15", "SX16", "SX19", "FS04", "FS07", "FS08", "MC07" };
        static readonly HashSet<string> Dusk = new HashSet<string> { "SX01", "SX09", "FS05", "SM02", "Nat13", "MC03" };
        static readonly HashSet<string> Overcast = new HashSet<string> { "SX06", "SX20", "FS01", "FS10", "MC01", "Nat08", "Nat11" };

        /// environment.profile(track): mode, lighting / sky donor level, sky (day only).
        public static void Environment(string track, out string mode, out string donor, out string sky)
        {
            if (IsMxu(track))
            {
                var e = Find(track);
                mode = e?.environment ?? "day";
                donor = mode == "night" || mode == "stadium_night" || mode == "indoor" ? "SX_KingstonB" : mode == "dusk" ? "FMX_Dover" : "NAT_Concord";
                sky = mode != "day" ? null : e?.sky ?? "partly_cloudy";
                return;
            }
            mode = Night.Contains(track) ? "night" : StadiumNight.Contains(track) ? "stadium_night" : Indoor.Contains(track) ? "indoor" : Dusk.Contains(track) ? "dusk" : "day";
            donor = mode == "night" || mode == "stadium_night" || mode == "indoor" ? "SX_KingstonB" : mode == "dusk" ? "FMX_Dover" : "NAT_Concord";
            sky = mode != "day" ? null : Overcast.Contains(track) ? "overcast" : "partly_cloudy";
        }

        /// The levels stadium_lights.write runs for (import_library.py's rule).
        public static bool HasStadiumLights(string track)
        {
            if (IsMxu(track)) return IsSupercross(track);
            if (track.StartsWith("SX", StringComparison.Ordinal)) return true;
            for (int i = 1; i < 9; i++) if (track == "FS0" + i) return true;
            return track == "MC06" || track == "MC07" || track == "MC08";
        }

        static string Sha256File(string path, CancellationToken ct)
        {
            using (var sha = SHA256.Create())
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            {
                var buf = new byte[1 << 20]; int n;
                while ((n = f.Read(buf, 0, buf.Length)) > 0) { ct.ThrowIfCancellationRequested(); sha.TransformBlock(buf, 0, n, null, 0); }
                sha.TransformFinalBlock(buf, 0, 0);
                var sb = new StringBuilder();
                foreach (byte b in sha.Hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// MX Unleashed levels: what their scenery holds, in level.json's "mxu_scenery" (absent = 1). A level an older converter wrote is
        /// offered again (UnleashedImporter.Outdated). 2 (2026-12-15): solid bales and tuff blocks, the start's bale sets sink / rise
        /// (funnel.rxfunnel from the .toy). 3 (2026-12-15): the tuff-block-sized bales movable (props.rxprops). 4 (2026-12-16): the start
        /// gate on a level pad of the terrain (UnStartGate.Pad; it floated up to 8 ft over sloped starts), Racine's on its concrete slab.
        /// 5 (2026-12-18): every tuff block (singles too) one movable body of its own size drawn with its whole mesh (props.rxprops v2).
        /// 6 (2026-12-18): the start's funnel tuff blocks (down_bale_* / up_bale_*) movable bodies too, switched by the core with the
        /// funnel (props.rxprops v3); they stood as static walls before.
        /// 7 (2026-12-19), nationals only (MxuSceneryOf: supercross and free ride files did not change and stay 6): the look of the 2004
        /// game. The ground takes the level's own colour map (it showed four Reflex donor layers, the track as grey rock), the non-square
        /// pictures of the PS2 disc stand upright (the trees' atlases and the banners were striped), the PS2 plants are lit as leaves, and
        /// the level carries the scene's own distance fog (source_fog) for the land around the track.
        /// 8 (2026-12-20), free ride maps only (the nationals stay 7, supercross 6): the same look for them. The ground is the game's
        /// own tiled pictures under its own masks (UnOwnLayers; it showed Reflex's arid donor layers), the PS2 pictures stand upright
        /// and the plants are lit as leaves as on the nationals, the roads, the rut marks and the game's sheets of painted light are in the
        /// ground's colour map (UnGroundSheet; they were meshes left at height 0, under the ground), and the level carries the scene's fog.
        /// 9 (2026-12-20), supercross only (the nationals stay 7, free ride 8): the PS2 pictures stand upright there too (Denver's
        /// over-under table was a smear of stripes, the stadiums' banners, jumbotrons and blimps striped). Xbox files are the same.
        public const int MxuScenery = 9;
        const int MxuSceneryNational = 7, MxuSceneryFreeRide = 8;
        /// The scenery version this converter writes for one MX Unleashed track (an id like MxuNat15), and what the library's copy of it
        /// is held against (UnleashedImporter.Outdated).
        public static int MxuSceneryOf(string track) => MxuFreeRide(track) ? MxuSceneryFreeRide : MxuNational(track) ? MxuSceneryNational : MxuScenery;

        /// level.json (json.dumps(info, indent=2)). report / startGate: the scenery side's (null: see the seam).
        public static byte[] LevelJson(UnCatalogEntry entry, string sourceSha256, int spacing, bool race, string raceNote, JObj report, JObj startGate, List<object> sourceFog = null)
        {
            string track = entry.id;
            Environment(track, out string mode, out string donor, out string sky);
            var info = new JObj()
                .Set("race_type", race ? (IsSupercross(track) ? "Supercross" : "National") : null)
                .Set("race_note", raceNote)
                .Set("version", 1L)
                .Set("level", LevelPrefix + track)
                .Set("display_name", entry.name)
                .Set("kind", entry.category)
                .Set("source_id", track)
                .Set("source_sha256", sourceSha256)
                .Set("spacing", (long)spacing)
                .Set("scenery", report)
                .Set("material_rules", report?.Get("materialRules"))
                .Set("limitations", new List<object> { "Full-race validation covers representative circuits, not every venue", "Ecosystem collision and animated materials pending" })
                .Set("environment_mode", mode)
                .Set("environment_donor", donor)
                .Set("environment_sky", sky);
            if (startGate != null) info.Set("start_gate", startGate);
            if (IsMxu(track)) info.Set("mxu_scenery", (long)MxuSceneryOf(track));
            if (sourceFog != null) info.Set("source_fog", sourceFog);
            return UnJson.DumpsBytes(info, 2);
        }

        /// sourceDataDir: the folder holding <id>.pak, Env.pak ... ; reflexRoot: the player's Reflex library root (holds Database/, Assets/
        /// or packed archives).
        /// Returns relative path ("Database/UNL_Nat04.dx9.level", "Assets/unleashed/UNL_Nat04/terrain.rxheight") -> bytes.
        /// progress(text, fraction 0..1) may be null. Throws on a source the Python tool fails on (UnValueError and others: the
        /// message says why); OperationCanceledException when cancelled.
        /// An MX Unleashed free ride map's ground colour (UnTerrain.SplatColour), as its terrainscreenspacemesh.psm draws it: the
        /// passes' textures in order are the ground layer, then a mask and its layer each (Free06_Grass, Free06_Dirt_Mask,
        /// Free06_Dirt, ... ; the names differ per map), then the close-up detail layer, which a map-wide picture leaves out.
        /// own: the same layers for the game to draw (UnOwnLayers), on a free ride map whose pictures it can take (four at most,
        /// square, a power of two a side); null otherwise.
        static byte[] MxuSplatColour(UnPak p, string track, string source, UnTerrain terrain, CancellationToken ct, out UnOwnLayers own)
        {
            own = null;
            string dir = "data\\env\\" + track + "\\";
            UnDxtImage Tex(string name)
            {
                string path = dir + name.ToLowerInvariant() + ".dxt";
                return p.Has(path) ? UnDxt.Decode(p.Read(path)) : null;
            }
            var names = new List<string>(); var perFoot = new List<double>();
            if (p.Has(dir + "terrainscreenspacemesh.dxm"))
            {
                byte[] m = p.Read(dir + "terrainscreenspacemesh.dxm");
                // PS2: a pass has one texture (TextureMap_1) and its UVAnimation says how often it repeats a foot (UScale). Xbox: a pass
                // has up to four (base or mask, layer, mask, layer) and the tiled ones' 2 x 2 matrices are the first and the second pair
                // of columns of TexGenMatrixRow1 / Row2 (a rotation times the repeats a foot)
                var inPass = new List<int>(); double[] row1 = null, row2 = null; bool scaled = false;
                void EndPass()
                {
                    if (!scaled && inPass.Count > 1 && row1 != null && row2 != null && row1.Length == 4 && row2.Length == 4)
                    {
                        int q = 0;
                        foreach (int at in inPass)
                            if (!names[at].EndsWith("_mask", StringComparison.OrdinalIgnoreCase) && q < 2) { perFoot[at] = Math.Sqrt(row1[q * 2] * row1[q * 2] + row2[q * 2] * row2[q * 2]); q++; }
                    }
                    inPass.Clear(); row1 = row2 = null; scaled = false;
                }
                double[] Row(string text)
                {
                    string[] parts = text.Split(','); var v = new double[parts.Length];
                    for (int i = 0; i < parts.Length; i++) if (!UnNum.TryFloat(parts[i].Trim(), out v[i])) return null;
                    return v;
                }
                foreach (string raw in UnPak.Latin1(m, 0, m.Length).Split('\n'))
                {
                    if (raw.TrimStart().StartsWith("[", StringComparison.Ordinal)) { EndPass(); continue; }
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = raw.Substring(0, eq).Trim(), value = raw.Substring(eq + 1).Trim();
                    if (key.Equals("TextureMap_1", StringComparison.OrdinalIgnoreCase)) { inPass.Add(names.Count); names.Add(value); perFoot.Add(0); }
                    else if (key.Length == 12 && key.StartsWith("TextureMap_", StringComparison.OrdinalIgnoreCase) && key[11] >= '2' && key[11] <= '4' && inPass.Count > 0) { inPass.Add(names.Count); names.Add(value); perFoot.Add(0); }
                    // (the pass's UVAnimation: its texture repeats UScale times a foot)
                    else if (names.Count > 0 && key.Equals("UScale", StringComparison.OrdinalIgnoreCase) && UnNum.TryFloat(value, out double us)) { perFoot[names.Count - 1] = Math.Abs(us); scaled = true; }
                    else if (key.Equals("TexGenMatrixRow1", StringComparison.OrdinalIgnoreCase)) row1 = Row(value);
                    else if (key.Equals("TexGenMatrixRow2", StringComparison.OrdinalIgnoreCase)) row2 = Row(value);
                }
                EndPass();
            }
            UnDxtImage ground = names.Count > 0 ? Tex(names[0]) : null;
            if (ground == null) throw new UnValueError("Source terrain has no colour map and no ground layers");
            var layers = new List<UnDxtImage>(); var masks = new List<UnDxtImage>(); var layerPerFoot = new List<double>();
            for (int i = 1; i + 1 < names.Count; i++)
            {
                if (!names[i].EndsWith("_mask", StringComparison.OrdinalIgnoreCase)) continue;
                UnDxtImage mask = Tex(names[i]), layer = Tex(names[i + 1]);
                if (mask != null && layer != null) { layers.Add(layer); masks.Add(mask); layerPerFoot.Add(perFoot[i + 1]); }
                i++;
            }
            if (MxuFreeRide(track) && layers.Count >= 1 && layers.Count <= 3)
            {
                var o = new UnOwnLayers();
                o.pictures.Add(ground); o.perFoot.Add(perFoot[0]);
                for (int i = 0; i < 3; i++) { int k = Math.Min(i, layers.Count - 1); o.pictures.Add(layers[k]); o.perFoot.Add(layerPerFoot[k]); }   // (a slot without a mask repeats the last layer: its mask is 0)
                bool fit = true;
                for (int i = 0; i < 4; i++)
                {
                    var t = o.pictures[i];
                    fit &= t.width == t.height && t.width >= 4 && t.width <= 4096 && (t.width & (t.width - 1)) == 0 && o.perFoot[i] > 0 && o.perFoot[i] < 1;
                }
                if (fit) { o.masks = terrain.SplatMasks(masks, out o.masksSize, ct); own = o; }
            }
            return terrain.SplatColour(ground, layers, masks, ct);
        }

        /// An MX Unleashed national's own distance fog, level.json's "source_fog": the scene's [Fog] colour (0-1) and its
        /// MinimumFogDistance / MaximumFogDistance in feet (the 2004 game draws nothing past the maximum, 768 ft on every national:
        /// its fog is what the land around the track fades into). Null where the scene has none.
        static List<object> MxuFog(string sceneText)
        {
            var fog = UnIni.Parse(sceneText).Section("Fog");
            if (fog == null || !fog.Has("ColorRGB") || !fog.Has("MinimumFogDistance") || !fog.Has("MaximumFogDistance")) return null;
            var rgb = fog["ColorRGB"].Split(',');
            if (rgb.Length != 3) return null;
            double near = UnJson.Float(fog["MinimumFogDistance"]), far = UnJson.Float(fog["MaximumFogDistance"]);
            if (!(near >= 0) || !(far > near)) return null;
            var o = new List<object>();
            foreach (string c in rgb) o.Add(UnJson.Round(Math.Min(Math.Max(UnJson.Float(c), 0), 255) / 255.0, 4));
            o.Add(UnJson.Round(near, 2)); o.Add(UnJson.Round(far, 2));
            return o;
        }

        static bool MxuFreeRide(string track) => IsMxu(track) && Family(track).StartsWith("Free", StringComparison.Ordinal);
        static bool MxuNational(string track) => IsMxu(track) && Family(track).StartsWith("Nat", StringComparison.Ordinal);

        /// The level's race.rxrace (null: none, the reason in note), its start chute holding the riders behind the start gate's bar
        /// (UnRace.ChuteIn: a course that starts on its finish line).
        static byte[] RaceRoute(UnPak p, string track, UnTerrain terrain, string scene, out string note)
        {
            byte[] race = UnRace.Assets(p, track, terrain, out note);
            double[] bar = null;
            try { if (race != null) bar = UnStartGate.Bar(scene, terrain.centerX, terrain.centerZ, track, race); }
            catch (UnValueError) { }   // (a broken gate in the scene: the scenery step reports it)
            return bar != null ? UnRace.Assets(p, track, terrain, out note, bar) : race;
        }

        /// An MX Unleashed national's ground look (UnOwnGround): the gain is what its detail picture (<id>_d) leaves of the colour
        /// map on average, 1 - its mean alpha (0.85 on most; 0.85 too where the level has none).
        static UnOwnGround MxuOwnGround(UnPak p, string track, string source)
        {
            var own = new UnOwnGround();
            string path = "data\\env\\" + track + "\\" + (source ?? "").ToLowerInvariant() + "_d.dxt";
            var detail = p.Has(path) ? UnDxt.Decode(p.Read(path)) : null;
            if (detail != null && detail.width * detail.height > 0)
            {
                long sum = 0; int n = detail.width * detail.height;
                for (int i = 0; i < n; i++) sum += detail.rgba[i * 4 + 3];
                own.gain = 1.0 - sum / (255.0 * n);
            }
            return own;
        }

        public static Dictionary<string, byte[]> ConvertLevel(string sourceDataDir, string reflexRoot, UnCatalogEntry entry, Action<string, float> progress, CancellationToken ct)
        {
            if (entry == null || string.IsNullOrEmpty(entry.id)) throw new ArgumentException("no track");
            void Say(string text, float f) { ct.ThrowIfCancellationRequested(); progress?.Invoke(text, f); }
            string track = entry.id, level = LevelPrefix + track;
            string archive = Path.Combine(sourceDataDir, track + ".pak");
            var mount = UnPakSource.Find(sourceDataDir);
            string folder = "Assets/unleashed/" + level + "/";
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);

            Say("Reading " + entry.name, 0f);
            byte[] raw; UnTdf course; string scene;
            using (var p = UnPakSource.Open(sourceDataDir, track + ".pak"))
            {
                raw = p.Read("Data/Env/" + track + "/" + track + ".dx.trn");
                string coursePath = "data\\env\\" + track + "\\" + track + ".tdf";
                course = p.Has(coursePath) ? UnTdf.Parse(p.Read(coursePath)) : null;
                byte[] scn = p.Read("Data/Env/" + track + "/" + track + ".scn");
                scene = UnPak.Latin1(scn, 0, scn.Length);

                Say("Terrain", 0.03f);
                var terrain = UnTerrain.Build(UnTrn.Parse(raw), ct, MxuNational(track) ? 2 : 0);
                terrain.Start(course, scene, out double[] spawn, out double[] direction);

                Say("Race line", 0.12f);
                byte[] race = RaceRoute(p, track, terrain, scene, out string raceNote);
                // MX Unleashed: the start gate gets a level pad in the ground (UnStartGate.Pad); the spawn, the race line, the height
                // grid and everything after them read the padded ground
                if ((terrain.pad = UnStartGate.Pad(scene, track, terrain, race)) != null)
                {
                    terrain.Start(course, scene, out spawn, out direction);
                    race = RaceRoute(p, track, terrain, scene, out raceNote);
                }
                byte[] heightFile = terrain.HeightFile(spawn, direction, ct);

                // ---- the scenery side (agent B). Python runs scenery.convert here, and startgate.write / stadium_lights.write after
                // the level's own files are written; all three are behind the one seam.
                UnSceneryFiles scenery = null;
                if (Scenery != null)
                {
                    Say("Scenery", 0.15f);
                    scenery = Scenery(new UnSceneryCall
                    {
                        sourceDataDir = sourceDataDir, reflexRoot = reflexRoot, track = track, level = level,
                        centerX = terrain.centerX, centerZ = terrain.centerZ, extent = terrain.maxExtent, sceneText = scene,
                        terrainHeight = heightFile, race = race, terrain = terrain, course = course,
                        progress = progress == null ? null : (Action<string, float>)((text, f) => progress(text, 0.15f + 0.55f * Math.Max(0f, Math.Min(1f, f)))), ct = ct,
                    }) ?? throw new InvalidOperationException("The scenery converter returned nothing");
                }
                // ----

                Say("Ground colour", 0.70f);
                UnOwnLayers ownLayers = null;
                byte[] colour = IsMxu(track) && (UnTrnColour.Parse(raw)?.TileCount ?? 0) == 0 ? MxuSplatColour(p, track, entry.source, terrain, ct, out ownLayers) : terrain.Colour(raw, ct);

                Say("Level description", 0.80f);
                string sha = mount != null ? mount.Sha256(track + ".pak") : Sha256File(archive, ct);
                using (var vfs = new UxVfs(reflexRoot))
                    foreach (var kv in UnDescriptors.Build(rel => vfs.Exists(rel) ? vfs.ReadAllBytes(rel) : throw new FileNotFoundException("The Reflex game library has no " + rel + " (the Unleashed tracks are built on it)", rel), level))
                        files["Database/" + level + "." + kv.Key] = kv.Value;

                Say("Surface and pictures", 0.84f);
                using (var ui = UnPakSource.Open(sourceDataDir, "UI.pak"))
                    foreach (var kv in UnAppearance.Build(entry, terrain, course, colour, ui, ct, MxuNational(track) ? MxuOwnGround(p, track, entry.source) : null, ownLayers))
                        files[folder + kv.Key] = kv.Value;

                // (after the surface: what the ground is to ride on is read from its materials' colours, not from their marks and light)
                if (MxuFreeRide(track) && scenery != null && scenery.groundSheets.Count > 0) terrain.Sheets(colour, scenery.groundSheets, ct);
                files[folder + "terrain.rxheight"] = heightFile;
                files[folder + "colour.rxcolour"] = UnTerrain.ColourFile(colour);
                if (race != null) files[folder + "race.rxrace"] = race;
                if (scenery != null)
                    foreach (var kv in scenery.files) files[folder + kv.Key] = kv.Value;
                if (terrain.pad != null && scenery?.startGate != null)
                    scenery.startGate.Set("pad", new JObj().Set("height", UnJson.Round(terrain.pad.height, 2))
                        .Set("ground_before", new List<object> { UnJson.Round(terrain.pad.groundLow, 2), UnJson.Round(terrain.pad.groundHigh, 2) }));
                files[folder + "level.json"] = LevelJson(entry, sha, terrain.spacing, race != null, raceNote, scenery?.report, scenery?.startGate, MxuNational(track) || MxuFreeRide(track) ? MxuFog(scene) : null);
            }
            Say("Converted " + entry.name, 1f);
            return files;
        }
    }
}
