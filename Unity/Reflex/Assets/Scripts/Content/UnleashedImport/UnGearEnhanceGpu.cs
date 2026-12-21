// MX vs ATV Unleashed rider gear: the texture enhancer's Unity half. UnGearEnhance.Create() picks the best enhancer this machine can run:
//   GPU (compute shaders)                      -> UnGearEnhancerGpu: the network in Shaders/Resources/UnGearEnhance.compute;
//   no GPU, CPU with SIMD vectors              -> UnGearEnhancerCpu (same method and Id, slower);
//   neither                                    -> UnGearEnhancerClassic (a different Id, so a later import with a GPU replaces it).
// Threading: the converter calls Enhance on its worker thread, but Unity GPU work must run on the main thread. A worker's tile is queued
// and the worker waits; the main thread runs queued tiles once a frame (a PlayerLoop system installed by Create) or whenever a caller
// pumps it (Pump(), for a caller that blocks the main thread on the import). A tile the main thread has not picked up within
// PickUpTimeoutSeconds is taken back and run on the CPU by the worker (same network, same pixels): so the import can never deadlock,
// e.g. when a test runs it synchronously or the main thread waits on the worker. On the main thread itself Enhance runs the GPU directly.
using System;
using System.Collections.Concurrent;
using System.Numerics;
using System.Threading;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.Rendering;

namespace Reflex.Port.Content.UnleashedImport
{
    public static class UnGearEnhance
    {
        /// The weights (TextAsset .bytes, Assets/ThirdParty/RealESRGAN/Resources/UnGearEnhance/) and the compute shader (Assets/Shaders/Resources).
        public const string WeightsResource = "UnGearEnhance/realesr-general-dn50-x4";
        public const string ShaderResource = "UnGearEnhance";

        static UnGearSrModel s_model;

        /// The enhancer for an import. Call on the main thread (it loads resources and remembers the main thread for the GPU queue).
        /// allowGpu false: never the GPU; allowCpuNetwork false: the classic fallback when there is no GPU.
        public static IUnGearEnhancer Create(bool allowGpu = true, bool allowCpuNetwork = true)
        {
            UnGearEnhancerGpu.MarkMainThread();
            UnGearSrModel model = null;
            try { model = Model(); }
            catch (Exception e) { Debug.LogWarning("[UnGearEnhance] network weights unusable, classic upscale instead: " + e.Message); }
            if (model == null) return new UnGearEnhancerClassic();
            if (allowGpu && GpuAvailable)
            {
                try
                {
                    var cs = Resources.Load<ComputeShader>(ShaderResource);
                    if (cs != null) return new UnGearEnhancerGpu(model, cs);
                    Debug.LogWarning("[UnGearEnhance] compute shader " + ShaderResource + " missing");
                }
                catch (Exception e) { Debug.LogWarning("[UnGearEnhance] GPU enhancer unavailable: " + e.Message); }
            }
            if (allowCpuNetwork && CpuNetworkFast) return new UnGearEnhancerCpu(model);
            return new UnGearEnhancerClassic();
        }

        /// The parsed weights (loaded once; main thread).
        public static UnGearSrModel Model()
        {
            if (s_model != null) return s_model;
            var ta = Resources.Load<TextAsset>(WeightsResource);
            if (ta == null) throw new InvalidOperationException("resource " + WeightsResource + " missing");
            s_model = UnGearSrModel.Parse(ta.bytes);
            Resources.UnloadAsset(ta);
            return s_model;
        }

        /// The Id of the enhancer Create() would return on this machine (main thread), without making it: the network's when the GPU or a
        /// fast CPU runs it, else the classic one's. The import screen judges older imports by it (UnleashedGear.GearState).
        public static string BestId
        {
            get
            {
                try { Model(); } catch (Exception) { return UnGearEnhancerClassic.MethodId; }
                bool gpu = GpuAvailable && (s_shader ?? (s_shader = Resources.Load<ComputeShader>(ShaderResource))) != null;
                return gpu || CpuNetworkFast ? UnGearSrEnhancer.MethodId : UnGearEnhancerClassic.MethodId;
            }
        }
        static ComputeShader s_shader;

        public static bool GpuAvailable => SystemInfo.supportsComputeShaders && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

        /// The CPU network is worth running only with SIMD vectors: a suit takes about 2 s with AVX2, several times that without.
        public static bool CpuNetworkFast => Vector.IsHardwareAccelerated;
    }

    public sealed class UnGearEnhancerGpu : UnGearSrEnhancer
    {
        /// How long a worker waits for the main thread to start its tile before running it on the CPU itself.
        public static float PickUpTimeoutSeconds = 20f;

        static int s_mainThread = -1;
        static readonly ConcurrentQueue<Job> s_jobs = new ConcurrentQueue<Job>();

        readonly ComputeShader _cs;
        readonly int _kConv, _kShuffle;
        readonly float[] _packed;              // all layers, float4-aligned
        readonly int[] _wOff, _bOff, _aOff;    // per layer, in float4s
        UnGearEnhancerCpu _cpu;
        volatile bool _gpuBroken;
        int _gpuTiles, _cpuTiles;

        /// Tiles run on the GPU / taken back to the CPU (timeout or a GPU failure) so far.
        public int GpuTiles => _gpuTiles;
        public int CpuTiles => _cpuTiles;

        public UnGearEnhancerGpu(UnGearSrModel model, ComputeShader cs) : base(model)
        {
            _cs = cs;
            _kConv = cs.FindKernel("Conv");
            _kShuffle = cs.FindKernel("Shuffle");
            int n = model.Layers, total = 0;
            _wOff = new int[n]; _bOff = new int[n]; _aOff = new int[n];
            for (int l = 0; l < n; l++)
            {
                if (model.Out[l] % 16 != 0) throw new InvalidOperationException("layer " + l + ": output channels not a multiple of 16");
                int c4 = model.Out[l] / 4;
                _wOff[l] = total; total += model.In[l] * 9 * c4;
                _bOff[l] = total; total += c4;
                _aOff[l] = total; total += c4;
            }
            _packed = new float[total * 4];
            for (int l = 0; l < n; l++)
            {
                int ci = model.In[l], co = model.Out[l];
                float[] w = model.Weights[l];
                for (int o = 0; o < co; o++)
                    for (int i = 0; i < ci; i++)
                        for (int t = 0; t < 9; t++) _packed[_wOff[l] * 4 + (i * 9 + t) * co + o] = w[(o * ci + i) * 9 + t];
                Array.Copy(model.Bias[l], 0, _packed, _bOff[l] * 4, co);
                if (model.Slope[l] != null) Array.Copy(model.Slope[l], 0, _packed, _aOff[l] * 4, co);
            }
        }

        /// Remember the calling thread as Unity's main thread and make sure queued tiles are run once a frame. Main thread only.
        public static void MarkMainThread()
        {
            s_mainThread = Thread.CurrentThread.ManagedThreadId;
            InstallPump();
        }

        public static bool OnMainThread => s_mainThread == Thread.CurrentThread.ManagedThreadId;

        /// Run the tiles workers have queued. Main thread only; cheap when the queue is empty.
        public static void Pump()
        {
            if (!OnMainThread) return;
            while (s_jobs.TryDequeue(out var job))
            {
                if (Interlocked.CompareExchange(ref job.state, Job.Running, Job.Pending) != Job.Pending) continue;   // taken back
                try { job.result = job.owner.RunGpu(job.chw, job.pw, job.ph, job.halo); }
                catch (Exception e) { job.error = e; }
                finally { job.done.Set(); }
            }
        }

        struct PumpMarker { }

        static void InstallPump()
        {
            try
            {
                var root = PlayerLoop.GetCurrentPlayerLoop();
                if (root.subSystemList == null) return;
                for (int i = 0; i < root.subSystemList.Length; i++)
                {
                    if (root.subSystemList[i].type != typeof(UnityEngine.PlayerLoop.Update)) continue;
                    var update = root.subSystemList[i];
                    var subs = update.subSystemList ?? new PlayerLoopSystem[0];
                    foreach (var s in subs) if (s.type == typeof(PumpMarker)) return;
                    var list = new PlayerLoopSystem[subs.Length + 1];
                    list[0] = new PlayerLoopSystem { type = typeof(PumpMarker), updateDelegate = Pump };
                    Array.Copy(subs, 0, list, 1, subs.Length);
                    update.subSystemList = list;
                    root.subSystemList[i] = update;
                    PlayerLoop.SetPlayerLoop(root);
                    return;
                }
            }
            catch (Exception e) { Debug.LogWarning("[UnGearEnhance] could not hook the player loop (workers fall back to the CPU): " + e.Message); }
        }

        sealed class Job
        {
            public const int Pending = 0, Running = 1, Abandoned = 2;
            public int state;
            public UnGearEnhancerGpu owner;
            public float[] chw, result;
            public int pw, ph, halo;
            public Exception error;
            public readonly ManualResetEventSlim done = new ManualResetEventSlim(false);
        }

        protected override float[] RunTile(float[] chw, int pw, int ph, int halo)
        {
            if (_gpuBroken) return Cpu(chw, pw, ph, halo);
            if (OnMainThread)
            {
                try { return RunGpu(chw, pw, ph, halo); }
                catch (Exception e) { Broken(e); return Cpu(chw, pw, ph, halo); }
            }
            var job = new Job { owner = this, chw = chw, pw = pw, ph = ph, halo = halo };
            s_jobs.Enqueue(job);
            var start = DateTime.UtcNow;
            while (!job.done.Wait(100))
            {
                if ((DateTime.UtcNow - start).TotalSeconds < PickUpTimeoutSeconds) continue;
                if (Interlocked.CompareExchange(ref job.state, Job.Abandoned, Job.Pending) == Job.Pending) return Cpu(chw, pw, ph, halo);
            }
            if (job.error != null) { Broken(job.error); return Cpu(chw, pw, ph, halo); }
            return job.result;
        }

        void Broken(Exception e)
        {
            if (!_gpuBroken) Debug.LogWarning("[UnGearEnhance] GPU run failed, the CPU takes over: " + e.Message);
            _gpuBroken = true;
        }

        float[] Cpu(float[] chw, int pw, int ph, int halo)
        {
            Interlocked.Increment(ref _cpuTiles);
            var cpu = _cpu ?? (_cpu = new UnGearEnhancerCpu(Model));
            return cpu.RunTileOnCpu(chw, pw, ph, halo);
        }

        static readonly int IdIn = Shader.PropertyToID("_In"), IdRgb = Shader.PropertyToID("_Rgb"), IdW = Shader.PropertyToID("_W"), IdOut = Shader.PropertyToID("_Out");
        static readonly int IdCin = Shader.PropertyToID("_Cin"), IdCout = Shader.PropertyToID("_Cout"), IdPw = Shader.PropertyToID("_Pw"), IdPh = Shader.PropertyToID("_Ph");
        static readonly int IdWOff = Shader.PropertyToID("_WOff"), IdBOff = Shader.PropertyToID("_BOff"), IdAOff = Shader.PropertyToID("_AOff"), IdAct = Shader.PropertyToID("_Act");
        static readonly int IdHalo = Shader.PropertyToID("_Halo"), IdScale = Shader.PropertyToID("_Scale"), IdOw = Shader.PropertyToID("_Ow"), IdOh = Shader.PropertyToID("_Oh");

        /// The network on one tile, on the GPU. Main thread only. Buffers live for this call only (a 512 x 256 tile with its halo: about
        /// 85 MB of feature maps), so nothing stays allocated between textures.
        float[] RunGpu(float[] chw, int pw, int ph, int halo)
        {
            int n = pw * ph, s = Model.Scale, maxC = Math.Max(Model.Features, 3 * s * s);
            int ow = (pw - 2 * halo) * s, oh = (ph - 2 * halo) * s;
            ComputeBuffer input = null, a = null, b = null, w = null, output = null;
            try
            {
                input = new ComputeBuffer(n * 3, 4);
                a = new ComputeBuffer(n * maxC, 4);
                b = new ComputeBuffer(n * maxC, 4);
                w = new ComputeBuffer(_packed.Length / 4, 16);
                output = new ComputeBuffer(3 * ow * oh, 4);
                input.SetData(chw);
                w.SetData(_packed);
                _cs.SetInt(IdPw, pw); _cs.SetInt(IdPh, ph);
                _cs.SetBuffer(_kConv, IdW, w);
                var cur = input;
                for (int l = 0; l < Model.Layers; l++)
                {
                    var dst = (l & 1) == 0 ? a : b;
                    _cs.SetInt(IdCin, Model.In[l]); _cs.SetInt(IdCout, Model.Out[l]);
                    _cs.SetInt(IdWOff, _wOff[l]); _cs.SetInt(IdBOff, _bOff[l]); _cs.SetInt(IdAOff, _aOff[l]);
                    _cs.SetInt(IdAct, Model.Slope[l] != null ? 1 : 0);
                    _cs.SetBuffer(_kConv, IdIn, cur);
                    _cs.SetBuffer(_kConv, IdOut, dst);
                    _cs.Dispatch(_kConv, (pw + 7) / 8, (ph + 7) / 8, Model.Out[l] / 16);
                    cur = dst;
                }
                _cs.SetInt(IdHalo, halo); _cs.SetInt(IdScale, s); _cs.SetInt(IdOw, ow); _cs.SetInt(IdOh, oh);
                _cs.SetBuffer(_kShuffle, IdIn, cur);
                _cs.SetBuffer(_kShuffle, IdRgb, input);
                _cs.SetBuffer(_kShuffle, IdOut, output);
                _cs.Dispatch(_kShuffle, (ow + 7) / 8, (oh + 7) / 8, 1);
                var r = new float[3 * ow * oh];
                output.GetData(r);
                for (int i = 0; i < r.Length; i += 97)   // a cheap sanity check: a broken driver gives NaN or garbage
                    if (float.IsNaN(r[i]) || r[i] < -2f || r[i] > 3f) throw new InvalidOperationException("GPU result out of range (" + r[i] + ")");
                Interlocked.Increment(ref _gpuTiles);
                return r;
            }
            finally
            {
                input?.Release(); a?.Release(); b?.Release(); w?.Release(); output?.Release();
            }
        }
    }
}
