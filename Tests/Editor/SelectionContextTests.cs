using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace UnityAgent.Tests
{
    public class SelectionContextTests
    {
        [Test]
        public void Format_MatchesExpectedShape()
        {
            var s = new SelectionContext.Snapshot { ScenePath = "Assets/Scenes/Level01.unity", Mode = AssistantMode.Ask };
            var o = new SelectionContext.SelectedObject { Path = "Level01/Building_A/Door_03" };
            o.Components.AddRange(new[] { "Transform", "MeshRenderer", "BoxCollider", "Activatable" });
            s.Objects.Add(o);
            s.TotalObjects = 1;
            s.Assets.Add("Assets/Materials/Wall_Brick.mat");
            s.TotalAssets = 1;

            var text = SelectionContext.Format(s);
            StringAssert.StartsWith("[Editor context]\n", text);
            StringAssert.EndsWith("[/Editor context]", text);
            StringAssert.Contains("Active scene: Assets/Scenes/Level01.unity\n", text);
            StringAssert.Contains("Selected objects: Level01/Building_A/Door_03 (Transform, MeshRenderer, BoxCollider, Activatable)\n", text);
            StringAssert.Contains("Selected assets: Assets/Materials/Wall_Brick.mat\n", text);
            StringAssert.Contains("Play mode: off\n", text);
            StringAssert.Contains("Mode: Ask", text);
        }

        [Test]
        public void Format_EmptySelection()
        {
            var text = SelectionContext.Format(new SelectionContext.Snapshot { Mode = AssistantMode.DoIt, PlayMode = true });
            StringAssert.Contains("Active scene: (none)", text);
            StringAssert.Contains("Selected objects: (none)", text);
            StringAssert.Contains("Selected assets: (none)", text);
            StringAssert.Contains("Play mode: on", text);
            StringAssert.Contains("Mode: Do it", text);
        }

        [Test]
        public void Format_IsCappedAt2KB_AndKeepsModeRule()
        {
            var s = new SelectionContext.Snapshot { ScenePath = "Assets/S.unity", TotalObjects = 500 };
            for (int i = 0; i < SelectionContext.MaxObjects; i++)
            {
                var o = new SelectionContext.SelectedObject { Path = "Level/" + new string('x', 150) + i };
                o.Components.Add("Transform");
                s.Objects.Add(o);
            }
            var text = SelectionContext.Format(s);
            Assert.LessOrEqual(Encoding.UTF8.GetByteCount(text), SelectionContext.MaxBytes);
            StringAssert.Contains("(truncated)", text);
            StringAssert.Contains("Mode: Ask", text);
            StringAssert.EndsWith("[/Editor context]", text);
        }

        [Test]
        public void Format_MentionsMoreObjectsBeyondCap()
        {
            var s = new SelectionContext.Snapshot { TotalObjects = 25 };
            for (int i = 0; i < 20; i++) s.Objects.Add(new SelectionContext.SelectedObject { Path = "L/O" + i });
            StringAssert.Contains("...and 5 more", SelectionContext.Format(s));
        }

        [Test]
        public void HierarchyPath_IncludesParents()
        {
            var root = new GameObject("Building_A");
            var child = new GameObject("Door_03");
            try
            {
                child.transform.SetParent(root.transform);
                var path = SelectionContext.HierarchyPath(child.transform);
                StringAssert.EndsWith("Building_A/Door_03", path);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
