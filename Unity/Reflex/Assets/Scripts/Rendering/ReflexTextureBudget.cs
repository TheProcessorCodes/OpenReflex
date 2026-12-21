// OPENGL TEXTURE BUDGET (Shaders/ReflexCommon.hlsl RFX_TEXTURE_BUDGET): an OpenGL Core device binds at most 32 textures to a fragment program,
// and the ground and scenery shaders compiled for it (and for Vulkan) share textures that are never used together to stay under that. On
// those devices the C# side binds the shared layout: the Alive bounce light volume packed into two textures (AliveLevels.AliveBounce), an
// Alive ground's rings under the Untamed overlay's names (AliveTerrainVT). Direct3D and Metal keep the separate textures.
using UnityEngine;
using UnityEngine.Rendering;

namespace Reflex.Port.Rendering
{
    public static class ReflexTextureBudget
    {
        static int s_on = -1;

        /// The running device compiles the shaders' budget layout (the same test as the shaders' SHADER_API_GLCORE / SHADER_API_VULKAN).
        public static bool On
        {
            get
            {
                if (s_on < 0)
                {
                    var t = SystemInfo.graphicsDeviceType;
                    s_on = t == GraphicsDeviceType.OpenGLCore || t == GraphicsDeviceType.Vulkan ? 1 : 0;
                }
                return s_on == 1;
            }
        }
    }
}
