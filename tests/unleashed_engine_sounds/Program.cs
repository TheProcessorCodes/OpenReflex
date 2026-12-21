// tests/unleashed_engine_sounds: the MX vs ATV Unleashed engine sound importer and state machine outside Unity.
//   --data DIR        the Unleashed data folder (holding Aud.pak); else UNL_DATA
//   --out DIR         where the sets install (a scratch "content" folder: <out>/UnleashedEngineSounds/<SET>); default <scratch>/content
//   --ride            renders a scripted ride per set through UnleashedEngineMachine to <out>/ride_<SET>.wav (22050 Hz, the recordings
//                     mixed at their own rate as the game plays them) and prints the state changes
// Exit 1 on any failure.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Reflex.Port.Content;
using Reflex.Port.Content.UnleashedImport;

static class Program
{
    static int Main(string[] a)
    {
        string scratch = Arg(a, "--scratch") ?? ".", data = Arg(a, "--data") ?? Environment.GetEnvironmentVariable("UNL_DATA"), outDir = Arg(a, "--out") ?? Path.Combine(scratch, "content");
        if (string.IsNullOrEmpty(data)) { Console.Error.WriteLine("--data <Unleashed data folder> or UNL_DATA"); return 2; }
        int bad = 0;
        List<UnleashedEngineSoundSource> found;
        using (var pak = UnleashedEngineSounds.OpenAud(data))
        {
            found = UnleashedEngineSounds.Find(pak);
            foreach (var s in found)
                Console.WriteLine($"found {s.set,-5} {s.Label}: {s.sounds.Count} recordings, {s.seconds:0.0} s, missing {s.missing.Count} ({string.Join(", ", s.missing)}){(s.problem != null ? ", PROBLEM " + s.problem : "")}");
            if (found.Count != UnleashedEngineSounds.Sets.Length) { Console.WriteLine("FAIL: expected " + UnleashedEngineSounds.Sets.Length + " sets"); bad++; }
            Directory.CreateDirectory(outDir);
            var results = UnleashedEngineSounds.Import(found.Where(s => s.Importable).ToList(), pak, outDir, p => { }, CancellationToken.None);
            foreach (var r in results)
            {
                Console.WriteLine($"import {r.set.set,-5} {(r.ok ? "OK" : "FAILED " + r.error)} {r.samples} recordings {r.bytes >> 10} KB {r.seconds:0.0} s -> {r.folder}");
                if (!r.ok) bad++;
                if (!UnleashedEngineSounds.Installed(outDir, r.set)) { Console.WriteLine("FAIL: not Installed() after the import"); bad++; }
                if (UnleashedEngineSounds.InstallProblem(outDir, r.set) != null) { Console.WriteLine("FAIL: InstallProblem after the import: " + UnleashedEngineSounds.InstallProblem(outDir, r.set)); bad++; }
            }
        }
        var problems = new List<string>();
        var sets = UnleashedEngineSets.Scan(Path.Combine(outDir, UnleashedEngineSounds.Folder), problems);
        foreach (var p in problems) { Console.WriteLine("FAIL scan: " + p); bad++; }
        foreach (var s in sets)
        {
            Console.WriteLine($"set {s.id} \"{s.Title}\" {s.kind}: {s.sounds.Count} recordings, lowTorque {s.lowTorqueSpeed:0.00} ft/s, airDecel {s.airborneTimeToDecel}, overlap {s.overlapTime}, revMid {s.revMidpoint}, minDist {s.minDistance}; " +
                              string.Join(" ", UnleashedEngineSounds.Lists.Select((l, i) => l + "=" + s.lists[i].Length)));
            if (s.lists[UnleashedEngineMachine.Panic].Length < 2 || !s.sounds[s.lists[UnleashedEngineMachine.Panic][1]].loop) { Console.WriteLine("FAIL: the panic tail is not a looping second Panic sound"); bad++; }
            if (!s.sounds[s.lists[UnleashedEngineMachine.Idle][0]].loop) { Console.WriteLine("FAIL: the idle does not loop"); bad++; }
        }
        if (sets.Count != found.Count) { Console.WriteLine("FAIL: " + sets.Count + " sets read back of " + found.Count); bad++; }
        if (a.Contains("--ride")) foreach (var s in sets) bad += Ride(s, outDir);
        Console.WriteLine(bad == 0 ? "PASS" : "FAILURES " + bad);
        return bad == 0 ? 0 : 1;
    }

    static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

    // a scripted ride: 2 s idle behind the gate, a blip there 2 .. 3 s (a rev, the panic tail, the rev down), the gas again from 3.5 s, the
    // gate drops at 4 s (0 -> 60 ft/s by 8 s), off the gas 8 .. 9 s (slowing to 20 ft/s), on again from low speed, whoops 10.5 .. 11.7 s
    // (0.3 s hops, the gas held: each hop revs out on the limiter loop, each landing resumes the interrupted recording), a 2 s jump 12 .. 14 s with the gas held (must hold the rev limiter loop),
    // landing on the gas, off at 15 s to an idle until 18 s
    static int Ride(UnleashedEngineSet s, string outDir)
    {
        var pcm = new List<short[]>(); int rate = 22050;
        foreach (var (file, _) in s.sounds) pcm.Add(ReadPcm(file, out rate));
        var m = new UnleashedEngineMachine(s, pcm.Select(p => p.Length / (float)rate).ToArray(), false, 12345);
        var pos = new int[pcm.Count]; var on = new bool[pcm.Count];
        int whoopStarts = 0, whoopRevs = 0; bool inWhoops = false;
        m.Play = i => { pos[i] = 0; on[i] = true; if (inWhoops) { if (s.sounds[i].loop) whoopRevs++; else whoopStarts++; } }; m.Stop = i => on[i] = false; m.Pause = i => on[i] = false; m.Resume = i => on[i] = true;
        const float dt = 1f / 60f; int per = rate / 60; var mix = new List<short>(); string lastState = "";
        int changes = 0, maxVoices = 0, bad = 0; var seen = new HashSet<string>(); int whoopChanges = 0, limiterFrames = 0, jumpFrames = 0;
        for (int f = 0; f < 18 * 60; f++)
        {
            float t = f * dt;
            bool whoop = t >= 10.5f && t < 11.7f && ((int)((t - 10.5f) / 0.3f) & 1) == 0;
            bool drive = t >= 4f, ground = !(t >= 12f && t < 14f) && !whoop;
            float gas = t < 2f ? 0f : t < 3f ? 1f : t < 3.5f ? 0f : t < 8f ? 1f : t < 9f ? 0f : t < 15f ? 1f : 0f;
            float speed = t < 4f ? 0f : t < 8f ? (t - 4f) * 15f : t < 9f ? 60f - (t - 8f) * 40f : t < 11f ? 20f + (t - 9f) * 20f : t < 15f ? 60f : Math.Max(0f, 60f - (t - 15f) * 30f);
            string before = m.StateName; inWhoops = t >= 10.5f && t < 11.75f;
            m.Update(dt, ground, drive, gas, speed, 0f);
            if (inWhoops && m.StateName != before && (m.StateName == "decel" || m.StateName == "rev")) whoopChanges++;   // (low / high / power here are resumed recordings: whoopStarts counts new ones)
            if (t >= 12.5f && t < 14f) { jumpFrames++; if (m.StateName == "panic" && m.Playing().Any(i => s.sounds[i].loop && !s.sounds[i].file.Contains("idle"))) limiterFrames++; }
            if (m.StateName != lastState) { Console.WriteLine($"  {s.set} {t,5:0.00} s  {lastState} -> {m.StateName}  [{string.Join(", ", m.Playing().Select(i => Path.GetFileNameWithoutExtension(s.sounds[i].file)))}]"); lastState = m.StateName; changes++; seen.Add(lastState); }
            for (int k = 0; k < per; k++)
            {
                int acc = 0, voices = 0;
                for (int i = 0; i < pcm.Count; i++)
                {
                    if (!on[i]) continue;
                    if (pos[i] >= pcm[i].Length) { if (s.sounds[i].loop) pos[i] = 0; else { on[i] = false; continue; } }
                    acc += pcm[i][pos[i]++]; voices++;
                }
                maxVoices = Math.Max(maxVoices, voices);
                mix.Add((short)Math.Max(-32768, Math.Min(32767, acc)));
            }
        }
        File.WriteAllBytes(Path.Combine(outDir, "ride_" + s.set + ".wav"), UnleashedEngineSounds.WavBytes(mix.ToArray(), rate));
        Console.WriteLine($"  {s.set}: {changes} state changes, states {string.Join(" ", seen)}, at most {maxVoices} voices");
        Console.WriteLine($"  {s.set}: whoops: {whoopRevs} rev-outs, {whoopStarts} new recordings, {whoopChanges} decel / rev restarts; jump: the limiter loop {limiterFrames} of {jumpFrames} frames");
        if (whoopRevs < 2) { Console.WriteLine("  FAIL: the whoop hops did not rev out"); bad++; }
        if (whoopStarts > 1) { Console.WriteLine("  FAIL: the whoop landings started new recordings instead of resuming"); bad++; }
        if (whoopChanges > 0) { Console.WriteLine("  FAIL: the whoops restarted the engine's state"); bad++; }
        if (limiterFrames < jumpFrames) { Console.WriteLine("  FAIL: the held gas in the air did not hold the rev limiter"); bad++; }
        if (maxVoices > 2) { Console.WriteLine("  FAIL: more than two recordings at once (one engine, the 8 ms overlap)"); bad++; }
        // (sputter follows a whole power recording, ~3 s: longer than the script's full-gas stretches)
        foreach (var want in new[] { "idle", "rev", "panic", "revdown", "low", "high", "power", "decel" })
            if (!seen.Contains(want)) { Console.WriteLine("  FAIL: the ride never reached " + want); bad++; }
        return bad;
    }

    static short[] ReadPcm(string path, out int rate)
    {
        var b = File.ReadAllBytes(path);
        var (r, ch, bytes) = UnleashedEngineSounds.Header(b);
        rate = r; var o = new short[bytes / 2];
        Buffer.BlockCopy(b, 44, o, 0, o.Length * 2);
        return o;
    }
}
