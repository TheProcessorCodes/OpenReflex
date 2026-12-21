using UnityEngine;

namespace Reflex.Port.OriginalWorld
{
    /// What EnginePackFilter runs on the audio thread: an MX Bikes pack's EnginePackMixer, or an Unleashed set's UnleashedEngineMixer.
    public interface IEngineMix { void Mix(float[] data, int channels); }

    /// The audio-thread end of an engine pack (w-packpeak): on the pack's output AudioSource, multiplies the carrier (a spatialised constant 1)
    /// by the pack's mixed and limited mono signal (EnginePackMixer.Mix). Added at run time by EnginePackPlayer.
    public sealed class EnginePackFilter : MonoBehaviour
    {
        public IEngineMix mixer;
        void OnAudioFilterRead(float[] data, int channels)
        {
            var m = mixer;
            if (m == null) { System.Array.Clear(data, 0, data.Length); return; }
            m.Mix(data, channels);
        }
    }
}
