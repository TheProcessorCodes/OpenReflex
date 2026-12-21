// OuFlags: a nation's flag as a UI element (the GARAGE's NATION page, the flag left of a name on the LEADERBOARDS page and the pause's
// board). The flags are one atlas (Resources/OpenFrontEnd/Flags/NationFlags.png, tools/flags/build_flags.mjs); each nation's cell is cut
// into a Sprite once and kept. A rider with no nation (or a code this build doesn't know) gets no flag element at all.
using System.Collections.Generic;
using Reflex.Port.Content;
using UnityEngine;
using UnityEngine.UIElements;

namespace Reflex.Port.OpenFrontEnd
{
    public static class OuFlags
    {
        static Texture2D s_atlas; static bool s_looked;
        static readonly Dictionary<string, Sprite> s_sprites = new Dictionary<string, Sprite>();

        /// The nation's flag (null: none, unknown, or the atlas is missing).
        public static Sprite Sprite(string code)
        {
            code = RxNations.Clean(code);
            if (code.Length == 0) return null;
            if (s_sprites.TryGetValue(code, out var s) && s) return s;
            if (!s_looked) { s_looked = true; s_atlas = Resources.Load<Texture2D>(OuUi.ResourceRoot + "Flags/NationFlags"); if (!s_atlas) Debug.LogWarning("[Flags] the flag atlas is missing"); }
            if (!s_atlas || !RxNations.Cell(code, out int x, out int y)) return null;
            // (the atlas' cells count from the top; a texture's rows from the bottom)
            var rect = new Rect(x, s_atlas.height - y - RxNations.CellHeight, RxNations.CellWidth, RxNations.CellHeight);
            s = UnityEngine.Sprite.Create(s_atlas, rect, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            s.name = "flag-" + code;
            s_sprites[code] = s;
            return s;
        }

        /// A flag element (class ou-flag + cls) added to parent; null (nothing added) when the nation has no flag.
        public static VisualElement Add(VisualElement parent, string code, string cls = null)
        {
            var s = Sprite(code);
            if (s == null) return null;
            var e = new VisualElement { pickingMode = PickingMode.Ignore, tooltip = RxNations.NameOf(code) };
            e.AddToClassList("ou-flag");
            if (!string.IsNullOrEmpty(cls)) foreach (var c in cls.Split(' ')) if (c.Length > 0) e.AddToClassList(c);
            e.style.backgroundImage = new StyleBackground(s);
            parent?.Add(e);
            return e;
        }
    }
}
