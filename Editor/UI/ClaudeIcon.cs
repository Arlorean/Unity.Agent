using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// The Claude spark icon, loaded at runtime from the package's Icons~ folder (so Unity doesn't
    /// import it). Claude and the spark mark are trademarks of Anthropic, PBC.
    /// </summary>
    public static class ClaudeIcon
    {
        static readonly Dictionary<int, Texture2D> s_Cache = new Dictionary<int, Texture2D>();

        /// <summary>16, 32 or 64 px. Returns null if the file is missing.</summary>
        public static Texture2D Get(int size = 32)
        {
            if (s_Cache.TryGetValue(size, out var tex) && tex != null) return tex;
            var path = Path.Combine(AssistantPaths.PackageRoot, "Icons~", "claude-" + size + ".png");
            if (!File.Exists(path)) return null;
            tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, name = "Claude " + size, filterMode = FilterMode.Bilinear };
            if (!tex.LoadImage(File.ReadAllBytes(path))) { Object.DestroyImmediate(tex); return null; }
            s_Cache[size] = tex;
            return tex;
        }
    }
}
