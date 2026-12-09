using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>
    /// The "[Editor context]" block sent with a question when something is selected: active scene,
    /// selection (with hierarchy paths) and play mode. Nothing is sent when nothing is selected.
    /// Capped at about 20 objects and 2 KB. The mode rule is a separate one-line header sent every time.
    /// </summary>
    public static class SelectionContext
    {
        public const int MaxObjects = 20;
        public const int MaxAssets = 20;
        public const int MaxBytes = 2048;

        public sealed class SelectedObject
        {
            public string Path;
            public List<string> Components = new List<string>();
        }

        public sealed class Snapshot
        {
            public string ScenePath;
            public string PrefabStagePath;
            public List<SelectedObject> Objects = new List<SelectedObject>();
            public int TotalObjects;
            public List<string> Assets = new List<string>();
            public int TotalAssets;
            public bool PlayMode;
            public bool Paused;
            public AssistantMode Mode;
        }

        public const string AskRule =
            "Mode: Ask. Look, explain, and select, ping, frame or open things in the Editor. " +
            "Do not modify scenes, prefabs, assets, settings or scripts in this mode; if a change is needed, " +
            "explain the steps and offer the change as a Do it action link.";

        public const string DoItRule =
            "Mode: Do it. You may change files, scenes and assets to do what was asked. Keep changes small, " +
            "say exactly what you changed, and remind the user they can undo with Ctrl+Z or ask " +
            AssistantPaths.SupportContact + " to revert it in git.";

        /// <summary>One-line mode header sent with every message (the mode can change between messages).</summary>
        public static string ModeLine(AssistantMode mode) => "[" + (mode == AssistantMode.DoIt ? DoItRule : AskRule) + "]";

        /// <summary>Must be called on the main thread. Empty when nothing is selected.</summary>
        public static string Build(AssistantMode mode) => Format(Capture(mode));

        public static bool HasSelection(Snapshot s) => s.Objects.Count > 0 || s.Assets.Count > 0;

        /// <summary>The selected items, shown as buttons under the question.</summary>
        public static List<ContextRef> Refs(Snapshot s)
        {
            var refs = new List<ContextRef>();
            foreach (var o in s.Objects)
            {
                int slash = o.Path.LastIndexOf('/');
                refs.Add(new ContextRef { kind = "object", path = o.Path, label = slash >= 0 ? o.Path.Substring(slash + 1) : o.Path });
            }
            foreach (var a in s.Assets)
                refs.Add(new ContextRef { kind = "asset", path = a, label = System.IO.Path.GetFileName(a) });
            return refs;
        }

        public static Snapshot Capture(AssistantMode mode)
        {
            var s = new Snapshot
            {
                Mode = mode,
                PlayMode = EditorApplication.isPlaying,
                Paused = EditorApplication.isPaused,
            };

            var scene = EditorSceneManager.GetActiveScene();
            s.ScenePath = string.IsNullOrEmpty(scene.path) ? (scene.IsValid() ? "(unsaved scene) " + scene.name : null) : scene.path;

            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null) s.PrefabStagePath = stage.assetPath;

            var gos = Selection.gameObjects;
            s.TotalObjects = gos.Length;
            for (int i = 0; i < gos.Length && i < MaxObjects; i++)
            {
                var go = gos[i];
                if (go == null || EditorUtility.IsPersistent(go)) continue; // assets are listed below
                var so = new SelectedObject { Path = HierarchyPath(go.transform) };
                foreach (var c in go.GetComponents<Component>())
                    so.Components.Add(c == null ? "Missing script" : c.GetType().Name);
                s.Objects.Add(so);
            }

            var guids = Selection.assetGUIDs;
            s.TotalAssets = guids.Length;
            for (int i = 0; i < guids.Length && i < MaxAssets; i++)
            {
                var p = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.IsNullOrEmpty(p)) s.Assets.Add(p);
            }
            return s;
        }

        /// <summary>"SceneName/Root/Child" so the agent can find the object through the Unity CLI.</summary>
        public static string HierarchyPath(Transform t)
        {
            var parts = new List<string>();
            for (var cur = t; cur != null; cur = cur.parent) parts.Add(cur.name);
            parts.Reverse();
            var sceneName = t.gameObject.scene.IsValid() ? t.gameObject.scene.name : null;
            var path = string.Join("/", parts);
            return string.IsNullOrEmpty(sceneName) ? path : sceneName + "/" + path;
        }

        public static string Format(Snapshot s)
        {
            if (!HasSelection(s)) return string.Empty;
            var sb = new StringBuilder();
            sb.Append("[Editor context]\n");
            sb.Append("Active scene: ").Append(string.IsNullOrEmpty(s.ScenePath) ? "(none)" : s.ScenePath).Append('\n');
            if (!string.IsNullOrEmpty(s.PrefabStagePath))
                sb.Append("Prefab being edited: ").Append(s.PrefabStagePath).Append('\n');

            sb.Append("Selected objects: ");
            if (s.Objects.Count == 0) sb.Append("(none)");
            var objectLines = new List<string>();
            foreach (var o in s.Objects)
                objectLines.Add(o.Path + (o.Components.Count > 0 ? " (" + string.Join(", ", o.Components) + ")" : ""));
            sb.Append(string.Join("; ", objectLines));
            if (s.TotalObjects > s.Objects.Count && s.Objects.Count > 0)
                sb.Append("; ...and ").Append(s.TotalObjects - s.Objects.Count).Append(" more");
            sb.Append('\n');

            sb.Append("Selected assets: ");
            sb.Append(s.Assets.Count == 0 ? "(none)" : string.Join(", ", s.Assets));
            if (s.TotalAssets > s.Assets.Count && s.Assets.Count > 0)
                sb.Append(", ...and ").Append(s.TotalAssets - s.Assets.Count).Append(" more");
            sb.Append('\n');

            sb.Append("Play mode: ").Append(s.PlayMode ? (s.Paused ? "on (paused)" : "on") : "off").Append('\n');
            const string footer = "[/Editor context]";

            // Enforce the size cap on the variable part, keeping the mode rule and closing tag intact.
            int budget = MaxBytes - Encoding.UTF8.GetByteCount(footer);
            var body = sb.ToString();
            if (Encoding.UTF8.GetByteCount(body) > budget)
            {
                while (body.Length > 0 && Encoding.UTF8.GetByteCount(body) > budget - 20)
                    body = body.Substring(0, body.Length - 1);
                body += "...(truncated)\n";
            }
            return body + footer;
        }
    }
}
