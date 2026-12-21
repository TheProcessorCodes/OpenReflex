// tests/untamed_engine_sounds: the MX vs ATV Untamed engine sound importer and the runtime's set reader outside Unity.
//   --disc DIR        the extracted Untamed disc (the folder holding Database), or its Database folder; else UX_DISC_FOLDER
//   --out DIR         where the sets install (a scratch "content" folder: <out>/UntamedEngineSounds/<SET>); default <scratch>/content
// Checks: the five state sets and the six mix sets (the four-wheelers' EngineAudioMix loops) are found whole, import and read back (UntamedEngineSets.Scan), every recording is the disc's MPEG stream with the
// length the set states, a second import writes the same files, and a scripted ride through UntamedEngineMachine (Ride) plays what it should.
// Exit 1 on any failure.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Reflex.Port.Content;
using Reflex.Port.Content.AliveImport;
using Reflex.Port.Content.UntamedImport;

static class Program
{
    static int Main(string[] a)
    {
        string scratch = Arg(a, "--scratch") ?? ".", disc = Arg(a, "--disc") ?? Environment.GetEnvironmentVariable("UX_DISC_FOLDER"), outDir = Arg(a, "--out") ?? Path.Combine(scratch, "content");
        if (string.IsNullOrEmpty(disc)) { Console.Error.WriteLine("--disc <extracted Untamed disc folder> or UX_DISC_FOLDER"); return 2; }
        int bad = 0;
        using (var volume = new FolderVolume(disc))
        {
            var found = UntamedEngineSounds.Find(volume, "Database") ?? UntamedEngineSounds.Find(volume, "");
            if (found == null) { Console.WriteLine("FAIL: no " + UntamedEngineSounds.Level + " files in " + disc); return 1; }
            if (found.problem != null) { Console.WriteLine("FAIL: " + found.problem); return 1; }
            foreach (var s in found.sets)
            {
                Console.WriteLine($"found {s.set,-6} {s.Label} ({s.vehicle}): {(s.Mix ? s.loops.Count + " loops" : s.states.Count + " states")}, {s.recordings} recordings, {s.bytes >> 10} KB, missing {s.missing.Count} ({string.Join(", ", s.missing)}){(s.problem != null ? ", PROBLEM " + s.problem : "")}");
                if (s.missing.Count > 0 || s.problem != null) bad++;
                if (s.Mix)
                {
                    var want = MixLoops.TryGetValue(s.set, out int w) ? w : -1;
                    if (s.loops.Count != want) { Console.WriteLine("FAIL: " + s.set + ": " + s.loops.Count + " loops, expected " + want); bad++; }
                    if (s.minRpm <= 0 && s.set != "RHINO" || s.maxRpm <= s.minRpm) { Console.WriteLine("FAIL: " + s.set + ": rpm range " + s.minRpm + " .. " + s.maxRpm); bad++; }
                    foreach (var l in s.loops)
                        if (l.rpm.Length == 0 || l.pitch.Any(x => x <= 0.05f || x > 3f) || l.volume.All(x => x <= 0f)) { Console.WriteLine("FAIL: " + s.set + " " + l.asset + ": keys " + l.rpm.Length + ", pitch " + string.Join("/", l.pitch)); bad++; }
                }
                else if (s.states.Count != UntamedEngineSounds.States.Length) { Console.WriteLine("FAIL: " + s.states.Count + " of " + UntamedEngineSounds.States.Length + " states: no " + string.Join(", ", UntamedEngineSounds.States.Where(n => s.states.All(x => x.state != n)))); bad++; }
            }
            if (found.sets.Count != UntamedEngineSounds.Sets.Length + UntamedEngineSounds.MixSets.Length) { Console.WriteLine("FAIL: expected " + (UntamedEngineSounds.Sets.Length + UntamedEngineSounds.MixSets.Length) + " sets"); bad++; }
            Directory.CreateDirectory(outDir);
            var first = new Dictionary<string, string>();
            for (int pass = 0; pass < 2; pass++)
            {
                var results = UntamedEngineSounds.Import(found, found.sets.Where(s => s.Importable).ToList(), outDir, p => { }, CancellationToken.None);
                foreach (var r in results)
                {
                    if (pass == 0) Console.WriteLine($"import {r.set.set,-6} {(r.ok ? "OK" : "FAILED " + r.error)} {r.recordings} recordings {r.bytes >> 10} KB {r.seconds:0.0} s of sound -> {r.folder}");
                    if (!r.ok) { bad++; continue; }
                    if (!UntamedEngineSounds.Installed(outDir, r.set)) { Console.WriteLine("FAIL: not Installed() after the import"); bad++; }
                    string why = UntamedEngineSounds.InstallProblem(outDir, r.set);
                    if (why != null) { Console.WriteLine("FAIL: InstallProblem after the import: " + why); bad++; }
                    string manifest = File.ReadAllText(Path.Combine(UntamedEngineSounds.Root(outDir), r.set.set + ".import.json"));
                    if (pass == 0) first[r.set.set] = manifest;
                    else if (first[r.set.set] != manifest) { Console.WriteLine("FAIL: " + r.set.set + ": the second import wrote other files"); bad++; }
                }
            }
            string left = Directory.GetDirectories(UntamedEngineSounds.Root(outDir)).Select(Path.GetFileName).FirstOrDefault(n => n.StartsWith("."));
            if (left != null) { Console.WriteLine("FAIL: staging folder left behind: " + left); bad++; }

            var problems = new List<string>();
            var sets = UntamedEngineSets.Scan(UntamedEngineSounds.Root(outDir), problems);
            foreach (var p in problems) { Console.WriteLine("FAIL scan: " + p); bad++; }
            if (sets.Count != found.sets.Count) { Console.WriteLine("FAIL: " + sets.Count + " sets read back of " + found.sets.Count); bad++; }
            foreach (var s in sets)
            {
                if (s.Mix) { bad += MixSet(s); continue; }
                Console.WriteLine($"set {s.id} \"{s.Title}\" {s.kind}: {s.states.Count} states");
                foreach (string name in UntamedEngineSounds.States)
                {
                    if (!s.states.TryGetValue(name, out var st)) continue;
                    var parts = new List<string>();
                    for (int i = 0; i < st.files.Length; i++)
                    {
                        var d = File.ReadAllBytes(Path.Combine(s.folder, st.files[i]));
                        int frames = Frames(d);
                        if (frames <= 0) { Console.WriteLine("FAIL: " + st.files[i] + " is not a whole MPEG-1 Layer III stream"); bad++; }
                        if (st.samples[i] <= 0 || st.samples[i] > frames * 1152) { Console.WriteLine($"FAIL: {st.files[i]}: {st.samples[i]} samples stated, {frames * 1152} in the stream"); bad++; }
                        parts.Add($"{Path.GetFileNameWithoutExtension(st.files[i])} {st.samples[i] / 44100.0:0.00}s");
                    }
                    Console.WriteLine($"    {name,-13} level {st.level:0.00}  {string.Join(", ", parts)}");
                }
                bad += Ride(s);
            }
        }
        Console.WriteLine(bad == 0 ? "PASS" : "FAILURES " + bad);
        return bad == 0 ? 0 : 1;
    }

    // A scripted ride through the state machine, 60 frames a second; a recording's End comes EndLead before its (first variant's) end.
    //   0 .. 2 s     idle
    //   2 .. 9 s     full throttle from a standstill, an upshift every 1.1 s: the gears' accel recordings in turn, then a sustain
    //   9 .. 11 s    a jump with the gas held: the panic start after 0.1 s in the air, then the limiter loop; the landing on the gas: an accel recording
    //   11 .. 12 s   on the gas
    //   12 .. 14 s   whoops (0.25 s in the air, 0.15 s on the ground, 55 ft/s): a rev out on the hops, the landing recording from the third touch-down
    //   16 .. 18 s   half throttle: the half-throttle pair
    //   18 .. 22 s   off the gas: a decel, then the idle
    static int Ride(UntamedEngineSet s)
    {
        int bad = 0;
        var m = new UntamedEngineMachine { Has = n => s.states.ContainsKey(n) };
        var log = new List<(float t, string rec, UntamedEngineMachine.Kind kind)>();
        float left = 0f, now = 0f; bool silent = true;
        m.Play = r => { left = s.states[r].samples[0] / 44100f - UntamedEngineSet.EndLead; silent = false; log.Add((now, r, m.State)); };
        m.Silence = () => { silent = true; log.Add((now, "", m.State)); };
        m.GoIdle();
        const float dt = 1f / 60f; float silentOnGas = 0f;
        for (int f = 0; f < 22 * 60; f++)
        {
            now = f * dt;
            var t = new UntamedEngineMachine.Tele();
            bool whoops = now >= 12f && now < 14f, jump = now >= 9f && now < 11f;
            t.throttle = now < 2f ? 0f : now < 16f ? 1f : now < 18f ? 0.4f : 0f;
            t.gear = now < 2f ? 1 : Math.Min(5, 1 + (int)((now - 2f) / 1.1f));
            t.speed = whoops ? 55f : now < 2f ? 0f : Math.Min(100f, (now - 2f) * 18f);
            t.rearAirborne = t.airborne = jump || (whoops && (now - 12f) % 0.4f < 0.25f);
            m.Step(in t, dt);
            if (!silent) { left -= dt; if (left <= 0f) m.End(); }
            if (silent && t.throttle > 0f) silentOnGas += dt;
        }
        string Seq(float a, float b) => string.Join(" ", log.Where(e => e.t >= a && e.t < b).Select(e => e.rec));
        bool Any(float a, float b, string rec) => log.Any(e => e.t >= a && e.t < b && e.rec == rec);
        int Count(float a, float b, string rec) => log.Count(e => e.t >= a && e.t < b && e.rec == rec);
        void Check(bool ok, string what) { if (!ok) { Console.WriteLine("FAIL ride " + s.set + ": " + what); bad++; } }
        Console.WriteLine($"    ride launch  {Seq(2f, 9f)}");
        Console.WriteLine($"    ride jump    {Seq(9f, 12f)}");
        Console.WriteLine($"    ride whoops  {Seq(12f, 16f)}");
        Console.WriteLine($"    ride ending  {Seq(16f, 22f)}");
        var launch = log.Where(e => e.t >= 2f && e.t < 9f).Select(e => e.rec).ToList();
        Check(launch.Count > 0 && launch[0] == "gear1fast", "the launch does not start with gear1fast");
        Check(launch.Where(r => r.StartsWith("gear")).Distinct().Count() >= 3, "fewer than three gears' accel recordings on the launch");
        Check(launch.Count > 0 && (launch[launch.Count - 1] == "sustain0" || launch[launch.Count - 1].StartsWith("gear")), "the launch does not end in an accel recording or a sustain");
        Check(Any(9.05f, 9.2f, "enterpanic"), "no panic start 0.05 .. 0.2 s into the jump");
        var loop = log.FirstOrDefault(e => e.t >= 9f && e.rec == "panicloop");
        Check(loop.rec == "panicloop" && loop.t - 9f > 0.2f && loop.t < 9.6f, "the limiter loop does not start 0.2 .. 0.6 s into the jump (" + (loop.t - 9f).ToString("0.00") + " s)");
        Check(!log.Any(e => e.t > loop.t && e.t < 11f && e.rec != "panicloop"), "something other than the limiter loop plays in the jump");
        Check(log.Any(e => e.t >= 11f && e.t < 11.1f && e.rec.StartsWith("gear") && e.rec.EndsWith("fast")), "the landing does not start an accel recording");
        Check(Count(12f, 14.2f, "enterpanic") >= 4, "fewer than four rev outs in the whoops");
        Check(Count(12f, 14.2f, "landing") >= 2, "fewer than two landing recordings in the whoops");
        Check(Any(16f, 18f, "sustain_half"), "no half-throttle sustain");
        Check(Any(18f, 18.2f, "decel") || Any(18f, 18.2f, "lowdecel"), "no decel off the gas");
        Check(log.Count > 0 && log[log.Count - 1].rec == "idle", "the ride does not end on the idle");
        Check(silentOnGas < 0.05f, "silent on the gas for " + silentOnGas.ToString("0.00") + " s");
        return bad;
    }

    // the loops each mix engine has on the disc (its NumberEngineLoops)
    static readonly Dictionary<string, int> MixLoops = new Dictionary<string, int> { ["TROPHYTRUCK"] = 7, ["BUGGY"] = 6, ["SANDRAIL"] = 7, ["MONSTERTRUCK"] = 7, ["RHINO"] = 5, ["GOLFCART"] = 4 };

    // a mix set read back: every loop's file is a whole stream of the length stated, its keys in rpm order, and at every rpm of the
    // engine's range some loop is heard (the sum of the loops' volumes never drops to nothing between the idle and the top)
    static int MixSet(UntamedEngineSet s)
    {
        int bad = 0;
        Console.WriteLine($"set {s.id} \"{s.Title}\" {s.kind}: mix of {s.loops.Count} loops, {s.minRpm} .. {s.maxRpm} rpm");
        foreach (var l in s.loops)
        {
            var d = File.ReadAllBytes(Path.Combine(s.folder, l.file));
            int frames = Frames(d, l.rate);
            if (frames <= 0) { Console.WriteLine("FAIL: " + l.file + " is not a whole MPEG-1 Layer III stream at " + l.rate + " Hz"); bad++; }
            if (l.samples <= 0 || l.samples > frames * 1152) { Console.WriteLine($"FAIL: {l.file}: {l.samples} samples stated, {frames * 1152} in the stream"); bad++; }
            for (int k = 1; k < l.rpm.Length; k++) if (l.rpm[k] < l.rpm[k - 1]) { Console.WriteLine("FAIL: " + l.file + ": keys out of rpm order"); bad++; break; }
            Console.WriteLine($"    {Path.GetFileNameWithoutExtension(l.file),-16} {l.samples / (double)l.rate:0.00}s {l.rate} Hz  base {l.baseRpm,5}  " + string.Join(" ", l.rpm.Select((r, k) => $"{r:0}:{l.volume[k]:0.00}/{l.pitch[k]:0.00}")));
        }
        float idle = s.minRpm > 0 ? s.minRpm : 1000;
        for (float rpm = idle; rpm <= s.maxRpm; rpm += 250f)
        {
            float sum = s.loops.Sum(l => At(l.rpm, l.volume, rpm));
            if (sum < 0.15f) { Console.WriteLine($"FAIL: {s.set}: nothing heard at {rpm:0} rpm (volume {sum:0.00})"); bad++; break; }
        }
        return bad;
    }
    static float At(float[] x, float[] y, float v)
    {
        if (x.Length == 0) return 0f;
        if (v <= x[0]) return y[0];
        for (int i = 1; i < x.Length; i++) if (v <= x[i]) { float d = x[i] - x[i - 1]; return d > 0f ? y[i - 1] + (y[i] - y[i - 1]) * (v - x[i - 1]) / d : y[i]; }
        return y[x.Length - 1];
    }

    // the stream's frames (MPEG-1 Layer III, 44.1 or 32 kHz), -1 when it is not one to its last byte
    static int Frames(byte[] d, int rate = 44100)
    {
        int sr = rate == 32000 ? 0x08 : rate == 48000 ? 0x04 : 0;
        int[] kbps = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
        int n = 0;
        for (int p = 0; p < d.Length; n++)
        {
            if (p + 4 > d.Length || d[p] != 0xFF || (d[p + 1] & 0xFE) != 0xFA || (d[p + 2] & 0x0C) != sr) return -1;
            int br = d[p + 2] >> 4; if (br == 0 || br == 15) return -1;
            p += 144000 * kbps[br] / rate + (d[p + 2] >> 1 & 1);
            if (p > d.Length) return -1;
        }
        return n;
    }

    static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
}
