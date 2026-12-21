// MX vs ATV Unleashed rider gear: the texture enhancer's contract.
// The disc's gear textures are small (a whole suit is one 512 x 256 DXT1 image, a helmet 256 x 256, goggles 128 x 128), so the
// gear converter (UnleashedGear*.cs, Unity-free) hands every decoded colour texture to an enhancer before it writes it.
// The converter knows only this interface: the game passes its implementation, the headless test harness passes its own or none
// (none: the texture is written at the disc's size). The MX vs ATV Untamed gear converter (UntamedImport/UntamedGear*.cs) uses it too.
using System;
using System.Threading;

namespace Reflex.Port.Content.UnleashedImport
{
    public interface IUnGearEnhancer
    {
        /// Short name and version of the method ("srvgg-x4/1"): written into the piece's mod.json, so a later, better enhancer
        /// can mark older imports as outdated.
        string Id { get; }

        /// A larger, cleaner copy of an RGBA8 image (rows top first, 4 bytes a pixel, straight alpha).
        /// kind: "jersey", "helmet", "boots", "goggles" (what the texture covers; an enhancer may ignore it).
        /// Returns the new pixels and their size; the size must be a whole multiple of the source's. Must not change the
        /// layout (the meshes' texture coordinates stay as they are) and must keep alpha cut-outs where they were.
        /// Called from the import's worker thread, one image at a time.
        byte[] Enhance(byte[] rgba, int width, int height, string kind, out int outWidth, out int outHeight);
    }

    /// An enhancer with a count for an import's progress: each image it enlarges calls `enhanced` with the number enlarged so far
    /// (on the converter's worker thread).
    public sealed class UnGearCountingEnhancer : IUnGearEnhancer
    {
        public IUnGearEnhancer inner; public Action<int> enhanced; int _n;
        public string Id => inner.Id;
        public byte[] Enhance(byte[] rgba, int width, int height, string kind, out int outWidth, out int outHeight)
        {
            var o = inner.Enhance(rgba, width, height, kind, out outWidth, out outHeight);
            enhanced?.Invoke(Interlocked.Increment(ref _n));
            return o;
        }
    }
}
