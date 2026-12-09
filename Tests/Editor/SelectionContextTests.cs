using System.Text;
using NUnit.Framework;
using UnityEngine;

namespace UnityAgent.Tests
{
    public class SelectionContextTests
    {
        static SelectionContext.Snapshot DoorSnapshot()
        {
            var s = new SelectionContext.Snapshot { ScenePath = "Assets/Scenes/Level01.unity", Mode = AssistantMode.Ask };
            var o = new SelectionContext.SelectedObject { Path = "Level01/Building_A/Door_03" };
            o.Components.AddRange(new[] { "Transform", "MeshRenderer", "BoxCollider", "Activatable" });
            s.Objects.Add(o);
            s.TotalObjects = 1;
            s.Assets.Add("Assets/Materials/Wall_Brick.mat");
            s.TotalAssets = 1;
            return s;
        }

        [Test]
        public void Format_MatchesExpectedShape()
        {
            var s = DoorSnapshot();
            var text = SelectionContext.Format(s);
            StringAssert.StartsWith("[Editor context]\n", text);
            StringAssert.EndsWith("[/Editor context]", text);
            StringAssert.Contains("Active scene: Assets/Scenes/Level01.unity\n", text);
            StringAssert.Contains("Selected objects: Level01/Building_A/Door_03 (Transform, MeshRenderer, BoxCollider, Activatable)\n", text);
            StringAssert.Contains("Selected assets: Assets/Materials/Wall_Brick.mat\n", text);
            StringAssert.Contains("Play mode: off\n", text);
            StringAssert.DoesNotContain("Mode:", text);

            var refs = SelectionContext.Refs(s);
            Assert.AreEqual(2, refs.Count);
            Assert.AreEqual("object", refs[0].kind);
            Assert.AreEqual("Door_03", refs[0].label);
            Assert.AreEqual("asset", refs[1].kind);
            Assert.AreEqual("Wall_Brick.mat", refs[1].label);
        }

        [Test]
        public void Format_NothingSelected_SendsNoContext()
        {
            var s = new SelectionContext.Snapshot { Mode = AssistantMode.DoIt, PlayMode = true, ScenePath = "Assets/S.unity" };
            Assert.AreEqual(string.Empty, SelectionContext.Format(s));
            Assert.IsEmpty(SelectionContext.Refs(s));
            Assert.IsFalse(SelectionContext.HasSelection(s));
        }

        [Test]
        public void ModeLine_IsAlwaysSent()
        {
            StringAssert.Contains("Mode: Ask", SelectionContext.ModeLine(AssistantMode.Ask));
            StringAssert.Contains("Mode: Do it", SelectionContext.ModeLine(AssistantMode.DoIt));
            var prompt = new ClaudeRunRequest { UserText = "hi", Mode = AssistantMode.DoIt }.BuildPrompt();
            StringAssert.StartsWith("[Mode: Do it", prompt);
            StringAssert.DoesNotContain("[Editor context]", prompt);
            StringAssert.EndsWith("\n\nhi", prompt);
        }

        [Test]
        public void Format_IsCappedAt2KB()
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
                StringAssert.EndsWith("Building_A/Door_03", SelectionContext.HierarchyPath(child.transform));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
