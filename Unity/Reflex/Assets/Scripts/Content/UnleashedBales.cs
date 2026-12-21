using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Reflex.Port.Content
{
    // The movable bales of an imported MX Unleashed supercross level (UnScenery.MxuProp, props.rxprops 'RXPR' v3: with each block's
    // funnel set, which the core switches (standing, hidden, sinking / rising) with the start's funnel; v2 / v1 from older imports).
    // The core keeps one body per bale (a copy of the donor scene's stock tuff block, entity id 0x7e000000 and up, at the record's pose: v2
    // with the bale's own box and mass) and pushes it around like any of Reflex's own. The bale's own MX Unleashed model is drawn in the
    // scenery group "UnleashedBale:<id>" at its .scn pose; here each group hangs under a pivot that starts at its body's pose (v2: the box's
    // centre), and OriginalProps moves that pivot with the body (ImportedProp: the entity id it answers to), so the model rides on it.
    public sealed class ImportedProp : MonoBehaviour { public int entityId; }

    public static class UnleashedBales
    {
        internal static int Attach(Transform root)
        {
            if (UnleashedLevels.Bound == null) return 0;
            string path = Path.Combine(ExperimentalTerrain.Path, "props.rxprops");
            if (!RxFiles.Exists(path)) return 0;
            var d = RxFiles.ReadAllBytes(path);
            if (d.Length < 12 || BitConverter.ToUInt32(d, 0) != 0x52505852) throw new InvalidDataException("Invalid Unleashed props");
            int version = BitConverter.ToInt32(d, 4), size = version == 1 ? 56 : version == 2 ? 68 : version == 3 ? 72 : 0;
            int n = BitConverter.ToInt32(d, 8);
            if (size == 0 || n < 0 || n > 1500 || d.Length != 12 + n * size) throw new InvalidDataException("Invalid Unleashed props");
            var groups = new Dictionary<string, Transform>(StringComparer.Ordinal);
            foreach (Transform c in root) if (c.name.StartsWith("UnleashedBale:", StringComparison.Ordinal)) groups[c.name] = c;
            int made = 0;
            for (int i = 0; i < n; i++)
            {
                int o = 12 + i * size, id = BitConverter.ToInt32(d, o);
                if (!groups.TryGetValue("UnleashedBale:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var g)) continue;
                var m = new float[12]; for (int k = 0; k < 12; k++) m[k] = BitConverter.ToSingle(d, o + 8 + k * 4);
                var x = new Vector3(m[0], m[1], m[2]); var y = new Vector3(m[3], m[4], m[5]); var z = new Vector3(m[6], m[7], m[8]);
                var pivot = new GameObject("UnleashedBalePivot:" + id.ToString(System.Globalization.CultureInfo.InvariantCulture)).transform;
                pivot.SetParent(root, false);
                pivot.localPosition = new Vector3(m[9], m[10], m[11]);
                pivot.localRotation = Quaternion.LookRotation(z.normalized, y.normalized);
                g.SetParent(pivot, true);
                pivot.gameObject.AddComponent<ImportedProp>().entityId = id;
                made++;
            }
            Debug.Log($"[Unleashed] movable bales: {made} of {n} (props v{version})");
            return made;
        }
    }
}
