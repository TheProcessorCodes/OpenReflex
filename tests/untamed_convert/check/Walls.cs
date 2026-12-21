// tests/untamed_convert/check: the walls audit of a built track (the 'walls' part of Program.cs). Every collision surface of the track
// (the collis of each entity that has one, a CollisionRSData's female only as the core adds it, placed by its matrix: kind 22 triangle
// clusters, kind 11 / 15 / 17 primitives tessellated) is
// sampled every WallStepFt; a sample is drawn when a drawn surface (an entity's model as the client draws it, below, or the heightfield's
// DISP) passes within WallTolFt of it; samples under the heightfield are out of reach and left out. Undrawn samples are clustered (8-connected on a WallStepFt grid in x / z)
// into spots: invisible walls or decks the rider hits where nothing is drawn. The other way round, the up-facing drawn faces of entities that
// collide (a deck the rider sees but falls through) are sampled against the collision and the heightfield.
// A collision spot's gap is the true distance from its samples to the nearest drawn face, searched GapReachFt far (issue #63:
// it was the distance to the faces listed in the sample's own CellFt cell, so a sample 2 ft beside a post whose faces sit in the next cell
// measured to the ground under it: Copper Valley's 95 ft finish gate "92 ft", its floodlight poles 39 - 53 ft, all within 4.4 ft). Samples
// strictly inside a box primitive of the collision (the inner faces of overlapping boxes, a trailer's floor inside its box) lie in solid
// collision out of the rider's reach, and on an all-mesh world (the shipped heightfield a flat token under the ground) samples more than
// WallTolFt under the lowest terrain-part face (UXT_*) on their vertical are buried in the mesh ground: both are counted, not listed.
// Every drawn model is read as the client reads it (ReflexScenery.LoadModel: the static entity types, the model and its surface both by
// the ModelAsset name, LOD 0, the model's node matrix): a model it cannot load is listed in Result.skipped (the gate: none), its entity
// keeping only its collision, which is how Del Sol Freestyle's funbox became an invisible wall (UNTAMED_FMX_OUTDOOR.md section 6.4).
// Reads only the track folder's .dx9.scene / .dx9.database / .dx9.package (any build: a check build, an installed track, a backup).
// Diagnostics (environment, with 'walls --track-dirs'): UX_WALLS_DEBUG=<name parts,...> the matching entities' models, bounds, materials
// and how much of them lies under the heightfield; UX_WALLS_MAT=1 their materials' shaders and textures; UX_WALLS_PROPS=<names> their
// scene props; UX_WALLS_PROFILE=<name> the heightfield in that entity's local frame.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UntamedImport;

static class Walls
{
    public const double WallTolFt = 1.0;          // a collision sample within this distance of a drawn surface is drawn
    public const double WallStepFt = 1.0;         // sample spacing on the collision faces (and the spot grid)
    public const double CellFt = 8.0;             // the drawn faces' x / z hash cell
    public const double GapReachFt = 30.0;        // a spot's gap: the true distance to the nearest face, searched this far ("none near" beyond)

    public sealed class Part { public string name, type, asset; public long id; public double[] T; public List<string> mats; }
    public sealed class Spot
    {
        public double area, up, x, z, ylo = double.PositiveInfinity, yhi = double.NegativeInfinity, maxGap;
        public int samples; public SortedDictionary<string, double> by = new SortedDictionary<string, double>(StringComparer.Ordinal);
        public string Names(int n = 4) => string.Join(", ", by.OrderByDescending(kv => kv.Value).Take(n).Select(kv => kv.Key + " " + kv.Value.ToString("0.0", CultureInfo.InvariantCulture)));
    }
    public sealed class Result
    {
        public List<Part> collision = new List<Part>(), drawn = new List<Part>();
        public List<string> unread = new List<string>();
        /// Models the client skips (it cannot load them as it loads every model): (name, type, id, model, why, x, y, z, collides).
        public List<(string name, string type, long id, string model, string why, double x, double y, double z, bool collides)> skipped =
            new List<(string, string, long, string, string, double, double, double, bool)>();
        public int stock;                                           // drawn entities whose model is a library asset (not audited)
        public long collisionTris, drawnTris, samples, undrawn; public double collisionArea, undrawnArea;
        public List<Spot> spots = new List<Spot>();                  // collision with nothing drawn, largest first
        public List<Spot> holes = new List<Spot>();                  // drawn up-facing faces of colliding entities with no collision, largest first
        public double holeArea;
        /// Collision left out of the audit as buried under the heightfield, by entity (ft2). On a rut world (the shipped heightfield is the
        /// ground grid dipped under the mesh ground) this must be small: before issue #58 the heightfield crossed the room under a rock roof
        /// (Del Sol's adobe ruins), the whole ruin counted as buried and the audit said nothing about it, unlike the mesh map's.
        public SortedDictionary<string, double> buriedBy = new SortedDictionary<string, double>(StringComparer.Ordinal);
        public double BuriedArea { get { double a = 0; foreach (var kv in buriedBy) a += kv.Value; return a; } }
        internal TriIndex drawnIx; internal Func<double, double, double, int> onHf; internal int hfSize; internal double hfRes = 1.0;
        /// The collision's box primitives (kind 15, type 5) placed, hashed on CellFt x / z cells: a sample strictly inside one lies in solid
        /// collision (issue #63). insideSolidArea: collision samples inside another box; holeInsideSolidArea: drawn deck samples inside a box.
        internal List<SolidBox> solids = new List<SolidBox>(); internal Dictionary<long, List<int>> solidCells = new Dictionary<long, List<int>>();
        public double insideSolidArea, holeInsideSolidArea;
        /// An all-mesh world (the heightfield flat, terrain parts drawn): its terrain parts and the collision buried under them (ft2, also in buriedBy).
        public bool meshGround; public int terrainParts; public double meshBuriedArea;
        public HashSet<long> collidingIds = new HashSet<long>();
        /// the track's own reset region "<slot>-fmxreset" (a freestyle world's: Untamed's freestyle crowd areas, UNTAMED_FMX_OUTDOOR.md section 8),
        /// read as the core reads it (map_scale.h rx_ms_track_region_set); null when the track ships none
        public UxFmxBounds.Region region; public string regionAsset;
    }

    /// ReflexScenery.StaticTypes: the entity types the client draws as static models.
    static readonly HashSet<string> StaticTypes = new HashSet<string>(StringComparer.Ordinal)
    { "ModelRSData", "CollisionRSData", "PhysicsRSData", "DropGateRSData", "PopUpBaleRSData", "PopDownBaleRSData", "ScrollingTextureRSData", "MassiveAdEntityRSData",
      "LeaderBoardRSData", "CollectibleTargetPracticeRSData" };

    static string Asset(UxEntities.PropMap P, string name) => P.Has(name) ? (UxEntities.GetValue(P[name]) as JObj)?.Get("asset") as string : null;

    /// The track folder's parts and the audit.
    public static Result Audit(string trackDir, Action<string> log = null)
    {
        var scenes = Directory.GetFiles(trackDir, "*.dx9.scene");
        if (scenes.Length != 1) throw new UxException("no single .dx9.scene in " + trackDir);
        string slot = Path.GetFileName(scenes[0]); slot = slot.Substring(0, slot.Length - ".dx9.scene".Length);
        var ts = new UxTrackSet(slot, File.ReadAllBytes(Path.Combine(trackDir, slot + ".dx9.database")), File.ReadAllBytes(Path.Combine(trackDir, slot + ".dx9.package")));
        var TA = new UxTemplateAssets(ts);
        var subs = UxPcScene.Load(File.ReadAllBytes(scenes[0]));
        var R = new Result();
        var ra = ts.TryGet(slot + "-fmxreset", "tdf");
        if (ra != null) { R.region = UxFmxBounds.FromAsset(TA.Logical(ra)); R.regionAsset = slot + "-fmxreset"; }
        double[] disp = null; int n = 0; double res = 1.0;       // res: ft per heightfield sample (the terrain entity's GridResolution, 1 << EnumValue)
        foreach (var sub in subs)
            foreach (var e in sub.Entities())
            {
                string ns = UxPcScene.Ns(e);
                var P = UxEntities.PropsOf(e);
                string name = P.Has("Name") ? UxEntities.GetValue(P["Name"]) as string : null;
                long id = P.Has("Id") ? UxJson.Int(UxEntities.GetValue(P["Id"])) : UxPcScene.EntityId(e);
                if (ns == "HFTerrainRSData")
                {
                    string hm = Asset(P, "HeightMapAsset");
                    var a = hm != null ? ts.TryGet(hm, "texture") : null;
                    if (a == null) { R.unread.Add("HFTerrainRSData heightmap " + hm); continue; }
                    var dt = new UxPcTexture(TA.Logical(a));
                    n = dt.recs[0].w;
                    if (dt.recs[0].h != n || dt.entries[0].Length != 4 * n * n) { R.unread.Add("heightmap " + hm + " not R32F square"); n = 0; continue; }
                    disp = new double[n * n];
                    for (int i = 0; i < disp.Length; i++) disp[i] = (double)UxBin.F32LE(dt.entries[0], 4 * i) * UxCommon.HEIGHT_SCALE;
                    if (P.Has("GridResolution") && UxEntities.GetValue(P["GridResolution"]) is JObj gr && gr.Get("EnumValue") != null) res = 1 << (int)UxJson.Int(gr.Get("EnumValue"));
                    continue;
                }
                if (ns == "HFBumpModelRSData" || ns == "SkyRSData") continue;     // bumps lie on the heightfield; the sky is far
                if (UxPcScene.Prop(e, "Matrix") == null) continue;
                double[] M = UxPcScene.GetMatrix(e);
                string dbg3 = Environment.GetEnvironmentVariable("UX_WALLS_PROPS");
                if (dbg3 != null && log != null && dbg3.Split(',').Any(d => (name ?? "") == d))
                {
                    log("  props " + sub.name + " " + ns + " " + name + " entityId " + UxPcScene.EntityId(e));
                    foreach (string pn in P.names) { object v = UxEntities.GetValue(P[pn]); log("    " + pn + " = " + (v is JObj jo ? UxJson.Dumps(jo) : v is List<object> lo ? UxJson.Dumps(lo) : v is byte[] bb ? UxBin.Hex(bb) : v?.ToString())); }
                }
                // collision: a CollisionRSData puts only its female collision into the world (core/game/build_collision.c
                // rx_collision_entity_add_to_world adds entity +0x144, the FemaleCollisionAsset; fmt_collis.c reads the same), so its male one is no
                // wall (issue #61: Sutherlin Valley's Watch_Tower_2 carries SV_WatchTower_Col as its male, 7,455 ft2 of "undrawn collision"); a
                // physics prop's body is made from both (rx_phys_prop_object_create)
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string cp in ns == "CollisionRSData" ? new[] { "FemaleCollisionAsset" } : new[] { "FemaleCollisionAsset", "MaleCollisionAsset" })
                {
                    string ca = Asset(P, cp);
                    if (string.IsNullOrEmpty(ca) || !seen.Add(ca)) continue;
                    var a = ts.TryGet(ca, "collis");
                    if (a == null) { R.unread.Add(ns + " " + name + ": collis " + ca + " not in the package"); continue; }
                    byte[] cb = TA.Logical(a);
                    double[] T = CollisTris(cb, out string why);
                    if (T == null) { if (why != null) R.unread.Add(ns + " " + name + ": collis " + ca + ": " + why); continue; }
                    R.collision.Add(new Part { name = name, type = ns, asset = ca, id = id, T = Place(T, M) });
                    AddSolids(R, cb, M);
                }
                // drawn, as the client draws it (ReflexScenery: the static types; LoadModel reads the model AND its surface by the ModelAsset name,
                // never the entity's SurfaceAsset; a model it cannot load is skipped with a warning and the entity keeps only its collision)
                string ma = Asset(P, "ModelAsset");
                if (StaticTypes.Contains(ns) && !string.IsNullOrEmpty(ma))
                {
                    var mA = ts.TryGet(ma, "model");
                    if (mA == null) { R.stock++; continue; }                         // a library model (the stock base kit): not in the track's package
                    var sA = ts.TryGet(ma, "surface");
                    UxPcModel m;
                    try { m = UxRmesh.ReadModel(TA.Logical(mA)); }
                    catch (UxException ex) { R.unread.Add(ns + " " + name + ": model " + ma + ": " + ex.Message); continue; }      // a skinned model (not audited)
                    var groups = sA != null ? UxRmesh.ReadSurface(TA.Logical(sA)) : null;
                    string why = sA == null ? "no surface named " + ma + (Asset(P, "SurfaceAsset") is string sa0 && sa0 != ma ? " (the entity's SurfaceAsset is " + sa0 + ", which the client does not read)" : "")
                        : groups.Count != m.materials.Count ? "surface " + ma + " has " + groups.Count + " groups, the model " + m.materials.Count : null;
                    if (why != null)
                    {
                        R.skipped.Add((name, ns, id, ma, why, M[12], M[13], M[14], P.Has("FemaleCollisionAsset") && !string.IsNullOrEmpty(Asset(P, "FemaleCollisionAsset"))));
                        continue;
                    }
                    string sa = ma;
                    int g0 = 0, g1 = groups.Count;
                    {
                        string dbg2 = Environment.GetEnvironmentVariable("UX_WALLS_DEBUG");
                        if (dbg2 != null && log != null && dbg2.Split(',').Any(d => (name ?? "").Contains(d)))
                            log("  dbg model " + name + " " + ma + ": centre " + string.Join(" ", m.center.Select(v => v.ToString("0.00"))) + " extents " + string.Join(" ", m.extents.Select(v => v.ToString("0.00"))) +
                                " radius " + m.radius.ToString("0.00") + " lods " + string.Join(" ", m.lods.Select(l => string.Join("/", l))) + " groups " + groups.Count + " draw " + m.draw_distance + " matrix " + string.Join(" ", m.matrix.Select(v => v.ToString("0.###"))) +
                                " mats " + string.Join(",", m.materials) + " entity matrix " + string.Join(" ", M.Select(v => v.ToString("0.###"))));
                        if (m.lods.Count > 0) { g0 = (int)m.lods[0][1]; g1 = Math.Min(groups.Count, g0 + (int)m.lods[0][0]); }
                    }
                    var T = new List<double>();
                    for (int gi = g0; gi < g1; gi++)
                    {
                        var g = groups[gi];
                        var V = new double[3 * g.VertexCount];
                        for (int i = 0; i < g.VertexCount; i++)
                        {
                            int vo = i * UxRmesh.STRIDE;
                            V[3 * i] = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo)); V[3 * i + 1] = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo + 2)); V[3 * i + 2] = UxNp.HalfToFloat(UxBin.U16LE(g.verts, vo + 4));
                        }
                        foreach (int t in UxRmesh.StripToTris(g.strip)) { T.Add(V[3 * t]); T.Add(V[3 * t + 1]); T.Add(V[3 * t + 2]); }
                    }
                    var mats = new List<string>();
                    if (P.Has("MaterialList") && UxEntities.GetValue(P["MaterialList"]) is List<object> ml)
                        foreach (object x in ml) { string mn = (x as JObj)?.Get("asset") as string; var mA2 = mn != null ? ts.TryGet(mn, "material") : null; mats.Add(mn + (mA2 == null ? "(not in package)" : "(" + UxBin.Md5(TA.Logical(mA2)).Substring(0, 8) + ")")); }
                    // the model's node matrix first (row vectors), then the entity's
                    double[] Mn = new double[16]; for (int k = 0; k < 16; k++) Mn[k] = m.matrix[k];
                    R.drawn.Add(new Part { name = name, type = ns, asset = sa, id = id, T = Place(Place(T.ToArray(), Mn), M), mats = mats });
                }
            }
        string dbg = Environment.GetEnvironmentVariable("UX_WALLS_DEBUG");
        if (dbg != null && log != null)
            foreach (var p in R.collision.Select(p => ("collision", p)).Concat(R.drawn.Select(p => ("drawn", p))))
            {
                if (!dbg.Split(',').Any(d => (p.Item2.name ?? "").Contains(d))) continue;
                if (p.Item1 == "drawn") log("  dbg materials " + p.Item2.name + ": " + string.Join(", ", p.Item2.mats ?? new List<string>()));
                if (p.Item1 == "drawn" && Environment.GetEnvironmentVariable("UX_WALLS_MAT") != null)
                    foreach (string mm in p.Item2.mats)
                    {
                        string mn = mm.Substring(0, mm.IndexOf('('));
                        var ma = ts.TryGet(mn, "material"); if (ma == null) continue;
                        var (_, texs, prm) = UxDirtLook.MaterialTextures(TA.Logical(ma));
                        var shs = new List<string>();
                        foreach (var x in new UxBxml(TA.Logical(ma)).ToTree().Iter())
                            if (x.tag == "VertexShader" || x.tag == "PixelShader" || x.tag == "Shaders") { string a = x.AttrStr("asset"); if (!string.IsNullOrEmpty(a)) shs.Add(x.tag + "=" + a + (ts.TryGet(a, "shader") == null ? "(not in package)" : "")); }
                        log("    " + mn + ": shaders " + string.Join(" ", shs) + "; textures " + string.Join(" ", texs.Select(t => t + (ts.TryGet(t, "texture") == null ? "(not in package)" : ""))) +
                            "; params " + string.Join(" ", prm.Select(kv => kv.Key + "=" + string.Join("/", kv.Value.Select(v => v.ToString("0.###"))))));
                    }
                var T = p.Item2.T; var lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue }; var hi = new[] { double.MinValue, double.MinValue, double.MinValue };
                for (int i = 0; i < T.Length; i++) { lo[i % 3] = Math.Min(lo[i % 3], T[i]); hi[i % 3] = Math.Max(hi[i % 3], T[i]); }
                log("  dbg " + p.Item1 + " " + p.Item2.name + " [" + p.Item2.type + " " + p.Item2.id + "] " + p.Item2.asset + ": " + T.Length / 9 + " tris, x " + lo[0].ToString("0.0") + ".." + hi[0].ToString("0.0") +
                    " y " + lo[1].ToString("0.0") + ".." + hi[1].ToString("0.0") + " z " + lo[2].ToString("0.0") + ".." + hi[2].ToString("0.0"));
            }
        foreach (var p in R.collision) R.collisionTris += p.T.Length / 9;
        foreach (var p in R.drawn) R.drawnTris += p.T.Length / 9;
        // the heightfield: x0 = -n res / 2, z1 = n res / 2, res ft per sample, pixel centres (UxTerrainStage's grid)
        double x0 = -n * res / 2.0, z1 = n * res / 2.0;
        // 1: on the heightfield (drawn), 2: buried under it (out of reach), 0: neither
        int OnHf(double x, double y, double z)
        {
            if (disp == null) return 0;
            double fc = (x - x0) / res - 0.5, fr = (z1 - z) / res - 0.5;
            int c0 = (int)Math.Floor(fc), r0 = (int)Math.Floor(fr);
            if (c0 < 0 || r0 < 0 || c0 + 1 >= n || r0 + 1 >= n) return 0;
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            for (int dr = 0; dr < 2; dr++) for (int dc = 0; dc < 2; dc++) { double h = disp[(r0 + dr) * n + c0 + dc]; if (h < lo) lo = h; if (h > hi) hi = h; }
            return y < lo - WallTolFt ? 2 : y <= hi + WallTolFt ? 1 : 0;
        }
        string dbgHf = Environment.GetEnvironmentVariable("UX_WALLS_DEBUG");
        if (dbgHf != null && log != null && disp != null)
            foreach (var p in R.drawn.Concat(R.collision))
            {
                if (!dbgHf.Split(',').Any(d => (p.name ?? "").Contains(d))) continue;
                int below = 0, nv = p.T.Length / 3; double worst = 0;
                for (int i = 0; i < p.T.Length; i += 3)
                {
                    double x = p.T[i], y = p.T[i + 1], z = p.T[i + 2];
                    int c = (int)Math.Floor((x - x0) / res), r = (int)Math.Floor((z1 - z) / res);
                    if (c < 0 || r < 0 || c >= n || r >= n) continue;
                    double h = disp[r * n + c];
                    if (y < h - 0.25) { below++; worst = Math.Max(worst, h - y); }
                }
                log("  dbg hf " + p.name + " " + p.asset + ": " + below + " of " + nv + " vertices under the heightfield (deepest " + worst.ToString("0.0") + " ft)");
            }
        string prof = Environment.GetEnvironmentVariable("UX_WALLS_PROFILE");       // "<entity name>": the heightfield in its local frame
        if (prof != null && log != null && disp != null)
            foreach (var sub in subs)
                foreach (var e in sub.Entities())
                {
                    var P = UxEntities.PropsOf(e);
                    if (!P.Has("Name") || UxEntities.GetValue(P["Name"]) as string != prof || UxPcScene.Prop(e, "Matrix") == null) continue;
                    double[] M = UxPcScene.GetMatrix(e);
                    log("  profile " + prof + ": heightfield - entity y (" + M[13].ToString("0.0") + ") in the local frame; rows v (length), columns u (width)");
                    var sb = new System.Text.StringBuilder("      v/u");
                    for (double u = -20; u <= 20; u += 4) sb.Append(u.ToString("0").PadLeft(6));
                    log(sb.ToString());
                    for (double v = 70; v >= -70; v -= 5)
                    {
                        sb = new System.Text.StringBuilder("    " + v.ToString("0").PadLeft(5));
                        for (double u = -20; u <= 20; u += 4)
                        {
                            double x = u * M[0] + v * M[8] + M[12], z = u * M[2] + v * M[10] + M[14];
                            int c = (int)Math.Floor((x - x0) / res), r = (int)Math.Floor((z1 - z) / res);
                            sb.Append((disp[r * n + c] - M[13]).ToString("0.0").PadLeft(6));
                        }
                        log(sb.ToString());
                    }
                }
        var drawnIx = new TriIndex(R.drawn);
        R.drawnIx = drawnIx; R.onHf = OnHf; R.hfSize = n; R.hfRes = res; foreach (var p in R.collision) R.collidingIds.Add(p.id);
        // an all-mesh world: the heightfield a flat token under the ground and terrain parts drawn; a sample more than WallTolFt under the lowest
        // terrain-part face on its vertical is in the mesh ground (an overhang's underside lies over the ground under it, so the lowest face is the ground)
        var terrain = new bool[R.drawn.Count];
        for (int i = 0; i < R.drawn.Count; i++) { terrain[i] = (R.drawn[i].name ?? "").StartsWith("UXT_", StringComparison.Ordinal); if (terrain[i]) R.terrainParts++; }
        bool flat = disp != null && disp.Length > 0; if (flat) foreach (double h in disp) if (h != disp[0]) { flat = false; break; }
        R.meshGround = flat && R.terrainParts > 0;
        Func<double, double, double, bool> inMesh = null;
        if (R.meshGround)
            inMesh = (x, y, z) =>
            {   // the exact vertical, else 0.5 / 1 ft beside it (a seam between two terrain parts can let a vertical through: under Copper Valley's mine house)
                double lo = drawnIx.LowestOnVertical(x, z, k => terrain[k]);
                for (int t = 0; t < 8 && double.IsNaN(lo); t++)
                {
                    double o = t < 4 ? 0.5 : 1.0, ox = (t & 1) == 0 ? o : -o, oz = (t & 2) == 0 ? o : -o;
                    lo = drawnIx.LowestOnVertical(x + ox, z + oz, k => terrain[k]);
                }
                return !double.IsNaN(lo) && y < lo - WallTolFt;
            };
        Func<double, double, double, bool> inSolid = (x, y, z) => InSolid(R, x, y, z);
        double meshBuried;
        R.spots = Undrawn(R.collision, drawnIx, OnHf, out R.samples, out R.undrawn, out R.collisionArea, out R.undrawnArea, null, R.buriedBy, inMesh, inSolid, out R.insideSolidArea, out meshBuried);
        R.meshBuriedArea = meshBuried;
        // the other way: up-facing drawn faces of entities that collide, against their own and every collision
        var colliding = new HashSet<long>(R.collision.Select(p => p.id));
        var decks = R.drawn.Where(p => colliding.Contains(p.id)).ToList();
        var colIx = new TriIndex(R.collision);
        R.holes = Undrawn(decks, colIx, OnHf, out _, out _, out _, out R.holeArea, 0.7, null, inMesh, inSolid, out R.holeInsideSolidArea, out _);
        log?.Invoke("walls " + trackDir + ": " + R.collision.Count + " collision meshes (" + R.collisionTris + " tris), " + R.drawn.Count + " drawn (" + R.drawnTris + " tris), heightfield " + n);
        return R;
    }

    /// A box primitive in the world frame: its centre, unit axes (rows) and half extents (ft).
    internal sealed class SolidBox { public double[] c = new double[3], ax = new double[9], h = new double[3]; }
    /// The type-5 boxes of a kind-15 collis (Reflex PC bytes) placed by the entity matrix M (the primitive's matrix first), hashed into R.solidCells.
    static void AddSolids(Result R, byte[] pc, double[] M)
    {
        UxCollision.PcCollis d;
        try { d = UxCollision.ParsePcCollis(pc); } catch (Exception e) when (!(e is OperationCanceledException)) { return; }
        if (d.kind != 15 || d.prims == null) return;
        foreach (var p in d.prims)
        {
            if (p.type != 5 || p.prm == null || p.prm.Length < 3) continue;
            var b = new SolidBox(); double ex = 0, ez = 0;
            for (int i = 0; i < 3; i++)
            {
                double ax = p.matrix[4 * i] * M[0] + p.matrix[4 * i + 1] * M[4] + p.matrix[4 * i + 2] * M[8];
                double ay = p.matrix[4 * i] * M[1] + p.matrix[4 * i + 1] * M[5] + p.matrix[4 * i + 2] * M[9];
                double az = p.matrix[4 * i] * M[2] + p.matrix[4 * i + 1] * M[6] + p.matrix[4 * i + 2] * M[10];
                double l = Math.Sqrt(ax * ax + ay * ay + az * az);
                if (!(l > 1e-9)) { b = null; break; }
                b.ax[3 * i] = ax / l; b.ax[3 * i + 1] = ay / l; b.ax[3 * i + 2] = az / l; b.h[i] = Math.Abs(p.prm[i]) * l;
                ex += Math.Abs(b.ax[3 * i]) * b.h[i]; ez += Math.Abs(b.ax[3 * i + 2]) * b.h[i];
            }
            if (b == null) continue;
            for (int c = 0; c < 3; c++) b.c[c] = p.matrix[12] * M[c] + p.matrix[13] * M[4 + c] + p.matrix[14] * M[8 + c] + M[12 + c];
            long i0 = (long)Math.Floor((b.c[0] - ex) / CellFt), i1 = (long)Math.Floor((b.c[0] + ex) / CellFt), j0 = (long)Math.Floor((b.c[2] - ez) / CellFt), j1 = (long)Math.Floor((b.c[2] + ez) / CellFt);
            if ((i1 - i0 + 1) * (j1 - j0 + 1) > 40000) continue;
            int k = R.solids.Count; R.solids.Add(b);
            for (long i = i0; i <= i1; i++)
                for (long j = j0; j <= j1; j++)
                {
                    long key = (i << 32) ^ (j & 0xffffffffL);
                    if (!R.solidCells.TryGetValue(key, out var l)) R.solidCells[key] = l = new List<int>();
                    l.Add(k);
                }
        }
    }
    /// A point strictly inside (by 0.1 ft) one of the collision's box primitives: in solid collision (a box's own faces never count).
    static bool InSolid(Result R, double x, double y, double z)
    {
        if (!R.solidCells.TryGetValue(((long)Math.Floor(x / CellFt) << 32) ^ ((long)Math.Floor(z / CellFt) & 0xffffffffL), out var l)) return false;
        foreach (int k in l)
        {
            var b = R.solids[k]; double dx = x - b.c[0], dy = y - b.c[1], dz = z - b.c[2]; bool inside = true;
            for (int i = 0; i < 3 && inside; i++) inside = Math.Abs(dx * b.ax[3 * i] + dy * b.ax[3 * i + 1] + dz * b.ax[3 * i + 2]) < b.h[i] - 0.1;
            if (inside) return true;
        }
        return false;
    }

    /// Triangles placed by a row-major matrix (p @ M[:3, :3] + M[3, :3]).
    static double[] Place(double[] T, double[] M)
    {
        var W = new double[T.Length];
        for (int i = 0; i < T.Length; i += 3)
            for (int c = 0; c < 3; c++) W[i + c] = T[i] * M[c] + T[i + 1] * M[4 + c] + T[i + 2] * M[8 + c] + M[12 + c];
        return W;
    }

    /// A collis's triangles in its local frame: kind 22 clusters (c + t in float32), the primitive kinds tessellated; null and why otherwise.
    static double[] CollisTris(byte[] b, out string why)
    {
        why = null;
        var cl = UxRmesh.ReadCollis(b, out uint kind);
        if (kind == 22)
        {
            if (cl == null) { why = "kind 22 unreadable"; return null; }
            int nt = 0; foreach (var c in cl) nt += c.t.Length;
            var T = new double[nt]; int at = 0;
            foreach (var c in cl) for (int i = 0; i < c.t.Length; i++) T[at++] = (float)(c.c[i % 3] + c.t[i]);
            return T;
        }
        try { var T = UxCollision.PrimTrianglesOf(b); if (T == null || T.Length == 0) why = "kind " + kind + ": no primitives"; return T; }
        catch (Exception e) when (!(e is OperationCanceledException)) { why = "kind " + kind + ": " + e.Message; return null; }
    }

    /// The triangles of parts hashed on CellFt x / z cells.
    internal sealed class TriIndex
    {
        public readonly List<double[]> tris = new List<double[]>();     // 9 doubles
        public readonly List<int> owner = new List<int>();
        readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        /// faces too large for the CellFt hash (over 40,000 cells: far scenery, e.g. Sutherlin Valley's far lake bed, whose 61 faces cover
        /// 25 M ft2) on a coarse BigCellFt hash instead. Until issue #61 they were left out, so whatever they draw counted as undrawn.
        const double BigCellFt = 512.0;
        readonly Dictionary<long, List<int>> bigCells = new Dictionary<long, List<int>>();
        public long big;
        static long Key(long i, long j) => (i << 32) ^ (j & 0xffffffffL);
        public TriIndex(List<Part> parts)
        {
            for (int p = 0; p < parts.Count; p++)
            {
                var T = parts[p].T;
                for (int t = 0; t + 9 <= T.Length; t += 9)
                {
                    double xl = Math.Min(T[t], Math.Min(T[t + 3], T[t + 6])) - WallTolFt, xh = Math.Max(T[t], Math.Max(T[t + 3], T[t + 6])) + WallTolFt;
                    double zl = Math.Min(T[t + 2], Math.Min(T[t + 5], T[t + 8])) - WallTolFt, zh = Math.Max(T[t + 2], Math.Max(T[t + 5], T[t + 8])) + WallTolFt;
                    long i0 = (long)Math.Floor(xl / CellFt), i1 = (long)Math.Floor(xh / CellFt), j0 = (long)Math.Floor(zl / CellFt), j1 = (long)Math.Floor(zh / CellFt);
                    if ((i1 - i0 + 1) * (j1 - j0 + 1) > 40000)
                    {
                        long b0 = (long)Math.Floor(xl / BigCellFt), b1 = (long)Math.Floor(xh / BigCellFt), c0 = (long)Math.Floor(zl / BigCellFt), c1 = (long)Math.Floor(zh / BigCellFt);
                        int kb = tris.Count; tris.Add(new[] { T[t], T[t + 1], T[t + 2], T[t + 3], T[t + 4], T[t + 5], T[t + 6], T[t + 7], T[t + 8] }); owner.Add(p); big++;
                        for (long i = b0; i <= b1; i++)
                            for (long j = c0; j <= c1; j++)
                            {
                                long key = Key(i, j);
                                if (!bigCells.TryGetValue(key, out var bl)) bigCells[key] = bl = new List<int>();
                                bl.Add(kb);
                            }
                        continue;
                    }
                    int k = tris.Count; tris.Add(new[] { T[t], T[t + 1], T[t + 2], T[t + 3], T[t + 4], T[t + 5], T[t + 6], T[t + 7], T[t + 8] }); owner.Add(p);
                    for (long i = i0; i <= i1; i++)
                        for (long j = j0; j <= j1; j++)
                        {
                            long key = Key(i, j);
                            if (!cells.TryGetValue(key, out var l)) cells[key] = l = new List<int>();
                            l.Add(k);
                        }
                }
            }
        }
        /// The distance from p to the nearest indexed triangle, or +inf beyond the cell.
        public double Nearest(double x, double y, double z)
        {
            double best = double.PositiveInfinity;
            if (cells.TryGetValue(Key((long)Math.Floor(x / CellFt), (long)Math.Floor(z / CellFt)), out var l))
                foreach (int k in l) { double d = PointTri(x, y, z, tris[k]); if (d < best) { best = d; if (best == 0) return 0; } }
            if (bigCells.Count > 0 && bigCells.TryGetValue(Key((long)Math.Floor(x / BigCellFt), (long)Math.Floor(z / BigCellFt)), out var bl))
                foreach (int k in bl) { double d = PointTri(x, y, z, tris[k]); if (d < best) { best = d; if (best == 0) return 0; } }
            return best;
        }
        int[] mark; int tick;      // NearestWithin: a stamp per triangle, the triangles already measured in this call (no allocation per call)
        /// The true distance from p to the nearest indexed triangle within r (rings of cells outward), or +inf beyond r (issue #63).
        public double NearestWithin(double x, double y, double z, double r)
        {
            long ci = (long)Math.Floor(x / CellFt), cj = (long)Math.Floor(z / CellFt); int rings = (int)Math.Ceiling(r / CellFt);
            if (mark == null || mark.Length != tris.Count) { mark = new int[tris.Count]; tick = 0; }
            if (++tick == int.MaxValue) { Array.Clear(mark, 0, mark.Length); tick = 1; }
            double best = double.PositiveInfinity;
            for (int ring = 0; ring <= rings; ring++)
            {
                for (long i = ci - ring; i <= ci + ring; i++)
                    for (long j = cj - ring; j <= cj + ring; j++)
                    {
                        if (Math.Max(Math.Abs(i - ci), Math.Abs(j - cj)) != ring || !cells.TryGetValue(Key(i, j), out var l)) continue;
                        foreach (int k in l) if (mark[k] != tick) { mark[k] = tick; double d = PointTri(x, y, z, tris[k]); if (d < best) best = d; }
                    }
                if (best <= ring * CellFt) break;        // a triangle not seen yet lies outside these rings: farther than ring cells
            }
            return best <= r ? best : double.PositiveInfinity;
        }
        /// The lowest indexed triangle on the vertical through (x, z) among the owners keep accepts, or NaN.
        public double LowestOnVertical(double x, double z, Func<int, bool> keep)
        {
            if (!cells.TryGetValue(Key((long)Math.Floor(x / CellFt), (long)Math.Floor(z / CellFt)), out var l)) return double.NaN;
            double lo = double.NaN;
            foreach (int k in l)
            {
                if (!keep(owner[k])) continue;
                var t = tris[k];
                double den = (t[5] - t[8]) * (t[0] - t[6]) + (t[6] - t[3]) * (t[2] - t[8]);
                if (Math.Abs(den) < 1e-12) continue;
                double a = ((t[5] - t[8]) * (x - t[6]) + (t[6] - t[3]) * (z - t[8])) / den, b = ((t[8] - t[2]) * (x - t[6]) + (t[0] - t[6]) * (z - t[8])) / den, c = 1 - a - b;
                if (a < -1e-9 || b < -1e-9 || c < -1e-9) continue;
                double y = a * t[1] + b * t[4] + c * t[7];
                if (double.IsNaN(lo) || y < lo) lo = y;
            }
            return lo;
        }
    }

    /// Samples every WallStepFt on the faces of parts (only faces whose normal y >= minUp when given); a sample is covered when the index has a
    /// face within WallTolFt or the heightfield passes there. The uncovered samples clustered into spots, largest first.
    static List<Spot> Undrawn(List<Part> parts, TriIndex ix, Func<double, double, double, int> onHf, out long samples, out long bad, out double area, out double badArea, double? minUp,
        SortedDictionary<string, double> buriedBy, Func<double, double, double, bool> inMesh, Func<double, double, double, bool> inSolid, out double solidArea, out double meshArea)
    {
        samples = 0; bad = 0; area = 0; badArea = 0; solidArea = 0; meshArea = 0;
        var cell = new Dictionary<long, (double a, double up, double x, double z, double ylo, double yhi, double gap, Dictionary<string, double> by)>();
        foreach (var p in parts)
        {
            string label = (p.name ?? "?") + " [" + p.type.Replace("RSData", "") + " " + p.id + " " + p.asset + "]";
            var T = p.T;
            for (int t = 0; t + 9 <= T.Length; t += 9)
            {
                double ux = T[t + 3] - T[t], uy = T[t + 4] - T[t + 1], uz = T[t + 5] - T[t + 2];
                double vx = T[t + 6] - T[t], vy = T[t + 7] - T[t + 1], vz = T[t + 8] - T[t + 2];
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz), a = nl / 2;
                if (a < 1e-6) continue;
                if (minUp != null && Math.Abs(ny / nl) < minUp.Value) continue;    // (either winding: surfaces may face either way)
                area += a;
                double lu = Math.Sqrt(ux * ux + uy * uy + uz * uz), lv = Math.Sqrt(vx * vx + vy * vy + vz * vz);
                int k = Math.Max(1, (int)Math.Ceiling(Math.Max(lu, lv) / WallStepFt));
                int ns = k * k;                                              // barycentric grid: k * k sub-triangles' centroids
                double sa = a / ns;
                for (int i = 0; i < k; i++)
                    for (int j = 0; j < k - i; j++)
                        for (int up = 0; up < 2; up++)
                        {
                            if (up == 1 && i + j + 1 >= k) continue;
                            double s = up == 0 ? (i + 1.0 / 3) / k : (i + 2.0 / 3) / k, r = up == 0 ? (j + 1.0 / 3) / k : (j + 2.0 / 3) / k;
                            double x = T[t] + s * ux + r * vx, y = T[t + 1] + s * uy + r * vy, z = T[t + 2] + s * uz + r * vz;
                            samples++;
                            int oh = onHf(x, y, z);
                            if (oh == 2 && buriedBy != null) { buriedBy.TryGetValue(label, out double bu); buriedBy[label] = bu + sa; }
                            if (oh != 0) continue;        // drawn by the heightfield, or buried under it
                            double d = ix.Nearest(x, y, z);
                            if (d <= WallTolFt) continue;
                            if (inMesh != null && inMesh(x, y, z))
                            {   // buried in the mesh ground (an all-mesh world)
                                meshArea += sa;
                                if (buriedBy != null) { buriedBy.TryGetValue(label, out double bm); buriedBy[label] = bm + sa; }
                                continue;
                            }
                            if (inSolid != null && inSolid(x, y, z)) { solidArea += sa; continue; }     // inside solid collision
                            if (minUp == null) d = ix.NearestWithin(x, y, z, GapReachFt);               // the true gap (a deck spot's gap is never printed)
                            bad++; badArea += sa;
                            long key = ((long)Math.Floor(x / WallStepFt) << 32) ^ ((long)Math.Floor(z / WallStepFt) & 0xffffffffL);
                            cell.TryGetValue(key, out var c);
                            if (c.by == null) c = (0, 0, 0, 0, double.PositiveInfinity, double.NegativeInfinity, 0, new Dictionary<string, double>(StringComparer.Ordinal));
                            c.by.TryGetValue(label, out double ba); c.by[label] = ba + sa;
                            cell[key] = (c.a + sa, c.up + (Math.Abs(ny / nl) >= 0.7 ? sa : 0), c.x + sa * x, c.z + sa * z, Math.Min(c.ylo, y), Math.Max(c.yhi, y), Math.Max(c.gap, double.IsInfinity(d) ? 99 : d), c.by);
                        }
            }
        }
        // 8-connected clusters of the bad cells
        var spots = new List<Spot>(); var done = new HashSet<long>();
        foreach (long start in cell.Keys)
        {
            if (!done.Add(start)) continue;
            var s = new Spot(); var q = new Queue<long>(); q.Enqueue(start);
            while (q.Count > 0)
            {
                long key = q.Dequeue(); var c = cell[key];
                s.area += c.a; s.up += c.up; s.x += c.x; s.z += c.z; s.samples++; s.ylo = Math.Min(s.ylo, c.ylo); s.yhi = Math.Max(s.yhi, c.yhi); s.maxGap = Math.Max(s.maxGap, c.gap);
                foreach (var kv in c.by) { s.by.TryGetValue(kv.Key, out double v); s.by[kv.Key] = v + kv.Value; }
                long ci = key >> 32, cj = (int)(key & 0xffffffffL);
                for (long di = -1; di <= 1; di++)
                    for (long dj = -1; dj <= 1; dj++)
                    {
                        long nk = ((ci + di) << 32) ^ ((cj + dj) & 0xffffffffL);
                        if (cell.ContainsKey(nk) && done.Add(nk)) q.Enqueue(nk);
                    }
            }
            s.x /= s.area; s.z /= s.area;
            spots.Add(s);
        }
        spots.Sort((a, b) => b.area.CompareTo(a.area));
        return spots;
    }

    /// The distance from a point to a triangle (Ericson's closest point).
    static double PointTri(double px, double py, double pz, double[] t)
    {
        double ax = t[0], ay = t[1], az = t[2], bx = t[3], by = t[4], bz = t[5], cx = t[6], cy = t[7], cz = t[8];
        double abx = bx - ax, aby = by - ay, abz = bz - az, acx = cx - ax, acy = cy - ay, acz = cz - az;
        double apx = px - ax, apy = py - ay, apz = pz - az;
        double d1 = abx * apx + aby * apy + abz * apz, d2 = acx * apx + acy * apy + acz * apz;
        double qx, qy, qz;
        if (d1 <= 0 && d2 <= 0) { qx = ax; qy = ay; qz = az; return Dist(px, py, pz, qx, qy, qz); }
        double bpx = px - bx, bpy = py - by, bpz = pz - bz;
        double d3 = abx * bpx + aby * bpy + abz * bpz, d4 = acx * bpx + acy * bpy + acz * bpz;
        if (d3 >= 0 && d4 <= d3) return Dist(px, py, pz, bx, by, bz);
        double vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0) { double v = d1 / (d1 - d3); return Dist(px, py, pz, ax + v * abx, ay + v * aby, az + v * abz); }
        double cpx = px - cx, cpy = py - cy, cpz = pz - cz;
        double d5 = abx * cpx + aby * cpy + abz * cpz, d6 = acx * cpx + acy * cpy + acz * cpz;
        if (d6 >= 0 && d5 <= d6) return Dist(px, py, pz, cx, cy, cz);
        double vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0) { double w = d2 / (d2 - d6); return Dist(px, py, pz, ax + w * acx, ay + w * acy, az + w * acz); }
        double va = d3 * d6 - d5 * d4;
        if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
        {
            double w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            return Dist(px, py, pz, bx + w * (cx - bx), by + w * (cy - by), bz + w * (cz - bz));
        }
        double den = 1 / (va + vb + vc), vv = vb * den, ww = vc * den;
        return Dist(px, py, pz, ax + abx * vv + acx * ww, ay + aby * vv + acy * ww, az + abz * vv + acz * ww);
    }
    static double Dist(double ax, double ay, double az, double bx, double by, double bz) { double dx = ax - bx, dy = ay - by, dz = az - bz; return Math.Sqrt(dx * dx + dy * dy + dz * dz); }

    // ============================================================================================== Untamed's objects against ours
    public const double CoverTolFt = 0.5;          // an Untamed render sample is drawn when our drawn geometry (or the heightfield) is this close
    public const double CoverMinPct = 90.0;        // a kept object drawn over less of its reachable Untamed render area is missing / partly missing
    public const int CoverMaxSamples = 6000;       // per object (the sample step grows with the object's area)

    /// One Untamed object (an entity with a render surface inside the heightfield square): its render area (top LOD, placed), the share of it
    /// our build draws, and whether Untamed and our build collide there.
    public sealed class Obj
    {
        public long id; public string name, type, cls, rule, reason, model; public double x, y, z, area, drawnPct = 100, buriedPct; public int tris;
        public bool untamedCollision, ourCollision; public string note, note2, groups;
        public bool Kept => cls == "keep" || cls == "demote" || cls == "replace";
    }

    /// Untamed's objects of a built track against what our build draws (R: Audit of the same build; ctx: its level, with the work store's
    /// level.json). Every Untamed entity with a SurfaceAsset whose matrix lies inside the heightfield square: its model's top LOD groups (the
    /// Untamed surface; the model's node matrix for a static model) placed by the entity matrix (level.json: the crop frame) and lifted by
    /// y_lift, sampled; a sample is drawn when our drawn geometry or the heightfield passes within CoverTolFt, out of reach under the heightfield.
    public static List<Obj> Coverage(UxContext ctx, Result R)
    {
        var lj = ctx.work.ReadJsonObj("level.json");
        var clo = UxJson.Obj(lj.Get("closure"));
        var surfaces = clo.Get("surface") as JObj; var models = clo.Get("model") as JObj; var collis = clo.Get("collis") as JObj;
        double lift = lj.Get("y_lift") == null ? 0.0 : UxJson.Num(lj.Get("y_lift"));
        double half = R.hfSize * R.hfRes / 2.0;
        var o = new List<Obj>();
        var surfCache = new Dictionary<string, List<UxGroup>>(StringComparer.Ordinal);
        // an Untamed kind-15 collis that lists no primitive (Kittery Point's WoodPallet_Coll, issue #62) collides with nothing in Untamed either
        var emptyList = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool EmptyList(string name)
        {
            if (emptyList.TryGetValue(name, out bool e)) return e;
            e = false;
            if (collis.Get(name) is JObj crec && crec.Get("kind") != null && UxJson.Int(crec.Get("kind")) == 15)
                try { var d = UxMesh.ReadCollis(ctx.disc.ReadExtractFile(UxJson.Str(crec.Get("file")), ctx.cancel)); e = d.prims == null || d.prims.Count == 0; }
                catch (Exception ex) when (!(ex is OperationCanceledException)) { }
            emptyList[name] = e;
            return e;
        }
        // the build's dropped-material filter (build_info): the entities it removed (every group on a dropped material)
        var filterRemoved = new HashSet<string>(StringComparer.Ordinal);
        var rolloutOut = new Dictionary<long, string>();          // the builder's rollout: entities it leaves out by an option (Untamed's parked props)
        JObj bi = ctx.work.Exists("build_info.json") ? ctx.work.ReadJsonObj("build_info.json") : null;
        if (bi != null && UxJson.Get(bi, "rollout", "entities_not_in_base") is List<object> nib)
            foreach (object r in nib) if (r is JObj ro && ro.Get("untamed_id") != null) rolloutOut[UxJson.Int(ro.Get("untamed_id"))] = ro.Get("option") as string;
        var droppedMats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);          // materials the material stage drops (their groups are not drawn)
        if (ctx.work.Exists("materials/materials.json"))
            foreach (var kv in ctx.work.ReadJsonObj("materials/materials.json").items) if (kv.Value is JObj me && me.Get("action") as string == "drop") droppedMats.Add(kv.Key);
        var repose = new Dictionary<long, double[]>();                                     // carriers moved onto their riding faces (UxFreestyle re-pose)
        if (bi != null && UxJson.Get(bi, "assembly", "freestyle", "carriers") is List<object> cars)
            foreach (object c in cars)
                if (c is JObj cj && cj.Get("repose") is JObj rp && Equals(rp.Get("applied"), true) && rp.Get("translation_ft") is List<object> tr && tr.Count == 3)
                    repose[UxJson.Int(cj.Get("untamed_id"))] = new[] { UxJson.Num(tr[0]), UxJson.Num(tr[1]), UxJson.Num(tr[2]) };
        // props the builder stood on the ground (--reseat-on-ground, DESIGN 24.18: rollout.reseat_on_ground {untamed id: {dy}}; issue #59, Crawley's
        // newspaper boxes 1.96 / 2.18 ft lower): drawn where the builder put them, so they are audited there too (as the re-posed carriers)
        var reseat = new Dictionary<long, double>();
        if (bi != null && UxJson.Get(bi, "rollout", "reseat_on_ground") is JObj rsg)
            foreach (var kv in rsg.items)
                if (kv.Value is JObj rj && rj.Get("dy_exact") != null && long.TryParse(kv.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out long rid))
                    reseat[rid] = UxJson.Num(rj.Get("dy_exact"));
        if (bi != null && UxJson.Get(bi, "assembly", "dropped_material_filter") is JObj dmf)
        {
            if (dmf.Get("entities_removed") is List<object> rl) foreach (object r in rl) if (r is string rs && rs.IndexOf(" (", StringComparison.Ordinal) > 0) filterRemoved.Add(rs.Substring(0, rs.IndexOf(" (", StringComparison.Ordinal)));
        }
        foreach (object x in UxJson.Arr(lj.Get("entities")))
        {
            var ue = UxJson.Obj(x);
            var props = ue.Get("props") as JObj;
            string sa = (props?.Get("SurfaceAsset") as JObj)?.Get("asset") as string;
            if (string.IsNullOrEmpty(sa) || !(ue.Get("matrix") is List<object> ml) || ml.Count != 16) continue;
            var M = new double[16]; for (int i = 0; i < 16; i++) M[i] = UxJson.Num(ml[i]);
            if (Math.Abs(M[12]) > half || Math.Abs(M[14]) > half) continue;
            string ma = (props.Get("ModelAsset") as JObj)?.Get("asset") as string;
            var ob = new Obj { id = UxJson.Int(ue.Get("id")), name = ue.Get("name") as string, type = ue.Get("type") as string, cls = ue.Get("cls") as string, rule = ue.Get("rule") as string,
                reason = ue.Get("reason") as string, model = ma ?? sa, x = M[12], y = M[13] + lift, z = M[14] };
            string fc = (props.Get("FemaleCollisionAsset") as JObj)?.Get("asset") as string;
            ob.untamedCollision = !string.IsNullOrEmpty(fc) && collis != null && collis.Has(fc) && !EmptyList(fc);
            ob.ourCollision = R.collidingIds.Contains(ob.id + UxEntities.ID_OFFSET);
            if (ob.Kept && rolloutOut.TryGetValue(ob.id, out string opt))
            {
                ob.cls = "drop"; ob.rule = "rollout: " + opt;
                ob.reason = "left out by the builder's rollout (" + opt + (opt == "national multi-part physics prop"
                    ? ": its parts cannot move as one physics body)" : ": Untamed parks it out of sight)");      // (issue #59: the hatchery gates stand in plain sight)
            }
            if (ob.Kept && ob.name != null && filterRemoved.Contains(ob.name))
            {
                ob.cls = "drop"; ob.rule = "dropped-material filter";
                ob.reason = "every group uses a material the build drops (build_info dropped_material_filter)";
            }
            o.Add(ob);
            // an Untamed spline entity of a free ride world (UxFrLife, plan-option3 part D) is moved by its spline: its entity matrix is an editor position
            if (ob.Kept && ob.rule == UxFrLife.SPLINE_RULE) { ob.note = "moved by its spline (UxFrLife): not drawn at the entity matrix"; continue; }
            var srec = surfaces != null && surfaces.Has(sa) ? surfaces.Get(sa) as JObj : null;
            if (srec == null) { ob.note = "surface " + sa + " not in the closure"; continue; }
            if (!surfCache.TryGetValue(sa, out var groups))
            {
                try { groups = UxMesh.ReadSurface(ctx.disc.ReadExtractFile(UxJson.Str(srec.Get("file")), ctx.cancel)); }
                catch (Exception e) when (!(e is OperationCanceledException)) { groups = null; ob.note = "surface " + sa + ": " + e.Message; }
                surfCache[sa] = groups;
            }
            if (groups == null) { ob.note = ob.note ?? "surface " + sa + " unreadable"; continue; }
            // the model: top LOD and the node matrix (a static model); a skinned or multi-node model: every group, no node matrix (noted)
            int g0 = 0, g1 = groups.Count; var Mn = new double[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
            var mrec = ma != null && models != null && models.Has(ma) ? models.Get(ma) as JObj : null;
            if (mrec != null)
            {
                try
                {
                    var um = UxMesh.ReadModel(ctx.disc.ReadExtractFile(UxJson.Str(mrec.Get("file")), ctx.cancel));
                    if (!um.skinned)
                    {
                        if (um.lods != null && um.lods.Length > 0) { g0 = (int)um.lods[0][1]; g1 = Math.Min(groups.Count, g0 + (int)um.lods[0][0]); }
                        for (int i = 0; i < 16; i++) Mn[i] = um.matrix[i];
                    }
                    else ob.note = um.boned ? "multi-node model: every group, no node matrices" : "skinned model";
                }
                catch (Exception e) when (!(e is OperationCanceledException)) { ob.note = "model " + ma + ": " + e.Message; }
            }
            var T = new List<double>(); var tg = new List<int>();
            var mlist = props.Get("MaterialList") as List<object>;
            for (int gi = g0; gi < g1; gi++)
            {
                var g = groups[gi];
                if (g.pos == null || g.tris == null) continue;
                string gm = mlist != null && gi < mlist.Count ? (mlist[gi] as JObj)?.Get("asset") as string : null;
                if (gm != null && droppedMats.Contains(gm)) continue;                    // a group on a material the build drops (by rule)
                for (int t = 0; t + 2 < g.tris.Length; t += 3) tg.Add(gi);
                for (int t = 0; t + 2 < g.tris.Length; t += 3)
                    for (int k = 0; k < 3; k++) { int v = g.tris[t + k]; T.Add(g.pos[3 * v]); T.Add(g.pos[3 * v + 1]); T.Add(g.pos[3 * v + 2]); }
            }
            if (repose.TryGetValue(ob.id, out var rt)) { M = (double[])M.Clone(); for (int a = 0; a < 3; a++) M[12 + a] += rt[a]; ob.note2 = "re-posed"; }
            else if (reseat.TryGetValue(ob.id, out double rdy)) { M = (double[])M.Clone(); M[13] += rdy; ob.note2 = "stood on the ground"; }
            var W = Place(Place(T.ToArray(), Mn), M);
            for (int i = 1; i < W.Length; i += 3) W[i] += lift;
            ob.tris = W.Length / 9;
            double area = 0;
            for (int t = 0; t + 9 <= W.Length; t += 9) area += TriArea(W, t);
            ob.area = area;
            if (area <= 1e-6) continue;
            double step = Math.Max(WallStepFt, Math.Sqrt(area / CoverMaxSamples));
            double drawn = 0, buried = 0, total = 0;
            var gTot = new Dictionary<int, double>(); var gDrawn = new Dictionary<int, double>();
            for (int t = 0; t + 9 <= W.Length; t += 9)
            {
                double a = TriArea(W, t); if (a < 1e-9) continue;
                int gi = tg[t / 9];
                foreach (var (px, py, pz, sa_) in Samples(W, t, a, step))
                {
                    if (Math.Abs(px) > half || Math.Abs(pz) > half) continue;               // outside the square: the backdrop's (by design)
                    total += sa_;
                    int h = R.onHf(px, py, pz);
                    if (h == 2) { buried += sa_; continue; }
                    gTot.TryGetValue(gi, out double gt); gTot[gi] = gt + sa_;
                    if (h == 1 || R.drawnIx.Nearest(px, py, pz) <= CoverTolFt) { drawn += sa_; gDrawn.TryGetValue(gi, out double gd); gDrawn[gi] = gd + sa_; }
                }
            }
            ob.groups = string.Join(" ", gTot.OrderBy(kv => kv.Key).Select(kv => "g" + kv.Key + " " + (100 * (gDrawn.TryGetValue(kv.Key, out double d) ? d : 0) / kv.Value).ToString("0", CultureInfo.InvariantCulture) +
                "% of " + kv.Value.ToString("0", CultureInfo.InvariantCulture)));
            double reach = total - buried;
            ob.buriedPct = total > 0 ? 100 * buried / total : 0;
            ob.drawnPct = reach > 1e-9 ? 100 * drawn / reach : 100;
        }
        return o;
    }

    static double TriArea(double[] W, int t)
    {
        double ux = W[t + 3] - W[t], uy = W[t + 4] - W[t + 1], uz = W[t + 5] - W[t + 2], vx = W[t + 6] - W[t], vy = W[t + 7] - W[t + 1], vz = W[t + 8] - W[t + 2];
        double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
        return Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2;
    }
    /// Points of triangle t on a barycentric grid of about `step` spacing, each with its share of the area.
    static IEnumerable<(double x, double y, double z, double a)> Samples(double[] W, int t, double area, double step)
    {
        double ux = W[t + 3] - W[t], uy = W[t + 4] - W[t + 1], uz = W[t + 5] - W[t + 2], vx = W[t + 6] - W[t], vy = W[t + 7] - W[t + 1], vz = W[t + 8] - W[t + 2];
        double lu = Math.Sqrt(ux * ux + uy * uy + uz * uz), lv = Math.Sqrt(vx * vx + vy * vy + vz * vz);
        int k = Math.Max(1, (int)Math.Ceiling(Math.Max(lu, lv) / step));
        double sa = area / (k * k);
        for (int i = 0; i < k; i++)
            for (int j = 0; j < k - i; j++)
                for (int up = 0; up < 2; up++)
                {
                    if (up == 1 && i + j + 1 >= k) continue;
                    double s = (i + (up == 0 ? 1.0 / 3 : 2.0 / 3)) / k, r = (j + (up == 0 ? 1.0 / 3 : 2.0 / 3)) / k;
                    yield return (W[t] + s * ux + r * vx, W[t + 1] + s * uy + r * vy, W[t + 2] + s * uz + r * vz, sa);
                }
    }

    /// The per-object table and its findings: kept objects drawn under CoverMinPct (missing / partly missing), kept objects Untamed collides
    /// with and ours does not, the objects a converter rule drops (by type and rule). Returns the kept objects that are not drawn.
    public static List<Obj> PrintCoverage(List<Obj> objs, Action<string> log, int max = 60)
    {
        string F(double v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);
        var kept = objs.Where(b => b.Kept).ToList();
        var bad = kept.Where(b => b.area > 1e-6 && b.drawnPct < CoverMinPct && b.note == null).OrderBy(b => b.drawnPct).ToList();
        log("       Untamed objects with a render surface in the square: " + objs.Count + " (" + kept.Count + " kept, " + (objs.Count - kept.Count) + " dropped by a rule); kept and drawn (>= " +
            F(CoverMinPct, "0") + " % of the reachable render area within " + F(CoverTolFt, "0.0") + " ft): " + kept.Count(b => b.drawnPct >= CoverMinPct || b.area <= 1e-6) +
            "; with Untamed collision " + objs.Count(b => b.untamedCollision) + " (kept " + kept.Count(b => b.untamedCollision) + ", colliding in ours " + kept.Count(b => b.ourCollision) + ")");
        foreach (var b in bad.Take(max))
            log("       NOT DRAWN " + F(b.drawnPct, "0").PadLeft(3) + " % of " + F(b.area, "0") + " ft2: " + b.name + " [" + b.type + " " + b.id + ", model " + b.model + "] at x " + F(b.x) + " z " + F(b.z) + " y " + F(b.y) +
                (b.ourCollision ? " (collides)" : "") + (b.note2 != null ? " (" + b.note2 + ")" : "") + "; groups: " + b.groups);
        foreach (var b in kept.Where(b => b.note != null).Take(20)) log("       not audited: " + b.name + " [" + b.type + " " + b.id + ", " + b.model + "]: " + b.note);
        foreach (var b in kept.Where(b => b.untamedCollision && !b.ourCollision).Take(20))
            log("       no collision of ours: " + b.name + " [" + b.type + " " + b.id + ", " + b.model + "] at x " + F(b.x) + " z " + F(b.z) + " (Untamed collides)");
        foreach (var g in objs.Where(b => !b.Kept).GroupBy(b => b.type + " (" + (b.rule ?? "") + ")").OrderByDescending(g => g.Count()))
        {
            var e = g.First(); string why = e.reason ?? "";
            log("       dropped " + g.Count().ToString().PadLeft(3) + " " + g.Key + ", e.g. " + e.name + " at x " + F(e.x) + " z " + F(e.z) + ": " + (why.Length > 110 ? why.Substring(0, 110) + " ..." : why));
        }
        return bad;
    }

    // ============================================================================================== the diffuse's UV set
    /// A converted material that draws, as its diffuse (every stock template samples the diffuse on TEXCOORD0), an Untamed texture whose
    /// pixel program fetches it on another interpolant than the material's normal map while the mesh's UV0 is tiled and its UV1 a 0..1 atlas:
    /// a UV1 atlas drawn on the tiled UV0, the image comes apart (Clearwater's CLEARWATER FMX sign before UxMaterials' freestyle world UV1 rule).
    public sealed class UvIssue { public string material, template, picked, normal, pickedUv, normalUv; public int objects; public List<string> names = new List<string>(); }

    /// The materials of the kept Untamed objects (objs) whose drawn diffuse is fetched on another interpolant than their normal map in
    /// Untamed's program and whose mesh has a tiled UV0 and a 0..1 UV1 (materials.json of the work store: uv_evidence; the Untamed shader from
    /// the disc). Materials without a normal map are not judged (the interpolant of UV0 is not known).
    public static List<UvIssue> DiffuseUv(UxContext ctx, List<Obj> objs)
    {
        var lj = ctx.work.ReadJsonObj("level.json");
        var mj = ctx.work.ReadJsonObj("materials/materials.json");
        var users = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var keptIds = new HashSet<long>(objs.Where(b => b.Kept).Select(b => b.id));
        foreach (object x in UxJson.Arr(lj.Get("entities")))
        {
            var ue = UxJson.Obj(x);
            if (!keptIds.Contains(UxJson.Int(ue.Get("id")))) continue;
            if (!((ue.Get("props") as JObj)?.Get("MaterialList") is List<object> ml)) continue;
            foreach (object m in ml)
                if ((m as JObj)?.Get("asset") is string mn)
                {
                    if (!users.TryGetValue(mn, out var l)) users[mn] = l = new List<string>();
                    l.Add(ue.Get("name") as string);
                }
        }
        var shaders = new Dictionary<string, UxShaderInfo>(StringComparer.OrdinalIgnoreCase);
        var o = new List<UvIssue>();
        foreach (var kv in users)
        {
            var e = mj.Get(kv.Key) as JObj;
            if (e == null || e.Get("action") as string != "convert") continue;
            string T = e.Get("template") as string;
            int ds = T == "Template_Prelit" || T == "Template_Diffuse_AO" ? 1 : 0;
            var st = e.Get("source_textures") as List<object>;
            string picked = st != null && ds < st.Count ? st[ds] as string : null;
            var src = e.Get("source") as JObj;
            var names = src?.Get("textures") as List<object>; var roles = src?.Get("roles") as JObj;
            string shader = src?.Get("shader") as string;
            var ev = e.Get("uv_evidence") as JObj;
            bool atlas = ev != null && ev.Get("uv1_in01") is double i1 && i1 >= 0.99 && ev.Get("uv0_in01") is double i0 && i0 < 0.5;
            if (!atlas) continue;
            if (picked == null || names == null || roles == null || string.IsNullOrEmpty(shader)) continue;
            int pi = -1, ni = -1;
            for (int i = 0; i < names.Count; i++)
            {
                string n = names[i] as string; if (n == null) continue;
                if (pi < 0 && string.Equals(n, picked, StringComparison.OrdinalIgnoreCase)) pi = i;
                if (ni < 0 && roles.Get(n) as string == "normal") ni = i;
            }
            if (pi < 0 || ni < 0) continue;
            if (!shaders.TryGetValue(shader, out var info))
            {
                info = null;
                var a = ctx.disc.AssetOfFile("shader/" + shader + ".shader");
                if (a != null) { try { info = UxShaderProg.ShaderInfo(ctx.disc.Read(a, ctx.cancel), null); } catch (Exception ex) when (!(ex is OperationCanceledException)) { info = null; } }
                shaders[shader] = info;
            }
            if (info == null) continue;
            string Regs(int k)
            {
                try
                {
                    var f = UxShaderProg.FetchUv(info, k);
                    if (f.terms == null || f.terms.Count == 0 || (f.kind != "identity" && f.kind != "scaled")) return null;
                    return string.Join(",", f.terms.Select(t => t.v.Split('.')[0]).Distinct().OrderBy(r => r, StringComparer.Ordinal));
                }
                catch (Exception ex) when (!(ex is OperationCanceledException)) { return null; }
            }
            string pr = Regs(pi), nr = Regs(ni);
            if (pr == null || nr == null || pr == nr) continue;
            o.Add(new UvIssue { material = kv.Key, template = T, picked = picked, normal = names[ni] as string, pickedUv = pr, normalUv = nr, objects = kv.Value.Count, names = kv.Value.Distinct().Take(4).ToList() });
        }
        o.Sort((p, q) => q.objects.CompareTo(p.objects));
        return o;
    }

    /// The audit's lines: the totals, then the spots of at least minFt2 (at most max of them), each with its sources.
    public static void Print(Result R, Action<string> log, double minFt2 = 1.0, int max = 40)
    {
        string F(double v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);
        log("       collision " + R.collision.Count + " meshes, " + R.collisionTris + " tris, " + F(R.collisionArea, "0") + " ft2; drawn " + R.drawn.Count + " meshes, " + R.drawnTris + " tris; " +
            "undrawn collision " + F(R.undrawnArea) + " ft2 in " + R.spots.Count + " spots; colliding entities' up-facing drawn faces with no collision " + F(R.holeArea) + " ft2 in " + R.holes.Count + " spots");
        log("       models the client cannot load (it skips them; their collision stays): " + R.skipped.Count + " (" + R.skipped.Count(k => k.collides) + " of them collide); " +
            R.stock + " drawn entities use library models (not audited)");
        foreach (var k in R.skipped.Take(max))
            log("       skipped " + (k.name ?? "?") + " [" + k.type.Replace("RSData", "") + " " + k.id + "] at x " + F(k.x) + " z " + F(k.z) + " y " + F(k.y) + (k.collides ? " (collides)" : "") + ": model " + k.model + ": " + k.why);
        foreach (string u in R.unread.Take(10)) log("       not read: " + u);
        if (R.unread.Count > 10) log("       not read: ... " + (R.unread.Count - 10) + " more");
        log("       inside solid collision (strictly inside a box primitive: out of reach, not listed): collision " + F(R.insideSolidArea) + " ft2, drawn decks " + F(R.holeInsideSolidArea) + " ft2" +
            (R.meshGround ? "; mesh ground: " + R.terrainParts + " terrain parts, collision buried under them " + F(R.meshBuriedArea) + " ft2 (in the next line)" : ""));
        log("       collision under the heightfield" + (R.meshGround ? " or the mesh ground" : "") + " (out of reach, not audited): " + F(R.BuriedArea) + " ft2" + (R.buriedBy.Count == 0 ? "" : "; most: " +
            string.Join(", ", R.buriedBy.OrderByDescending(kv => kv.Value).Take(4).Select(kv => kv.Key + " " + F(kv.Value)))));
        foreach (var s in R.spots.Where(s => s.area >= minFt2).Take(max))
            log("       undrawn " + F(s.area).PadLeft(8) + " ft2 at x " + F(s.x).PadLeft(8) + " z " + F(s.z).PadLeft(8) + " y " + F(s.ylo) + ".." + F(s.yhi) + " gap " + (s.maxGap >= 99 ? "none near" : F(s.maxGap, "0.00") + " ft") + " flat " + F(100 * s.up / s.area, "0") + " %  " + s.Names());
        foreach (var s in R.holes.Where(s => s.area >= minFt2).Take(max))
            log("       no collision " + F(s.area).PadLeft(8) + " ft2 at x " + F(s.x).PadLeft(8) + " z " + F(s.z).PadLeft(8) + " y " + F(s.ylo) + ".." + F(s.yhi) + "  " + s.Names());
    }
}
