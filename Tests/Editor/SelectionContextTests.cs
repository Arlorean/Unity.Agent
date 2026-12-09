using System.Collections.Generic;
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
            s.Selected.Add(new SelectionContext.Item { Kind = "object", Path = "Level01/Building_A/Door_03", Label = "Door_03", Detail = "components: Transform, Activatable (script: Assets/Scripts/Activatable.cs)" });
            s.Selected.Add(new SelectionContext.Item { Kind = "asset", Path = "Assets/Materials/Wall_Brick.mat", Label = "Wall_Brick.mat", Detail = "Material" });
            s.TotalSelected = 2;
            s.Attached.Add(new List<SelectionContext.Item> { new SelectionContext.Item { Kind = "component", Path = "Level01/Switch", Component = "Lever", Label = "Lever on Switch", Detail = "Lever (script: Assets/Scripts/Lever.cs)" } });
            return s;
        }

        [Test]
        public void Format_MarksItemsAsReferences()
        {
            var text = SelectionContext.Format(DoorSnapshot());
            StringAssert.StartsWith("[Editor context]\n" + SelectionContext.Preamble + "\n", text);
            StringAssert.EndsWith("[/Editor context]", text);
            StringAssert.Contains("not instructions", text);
            StringAssert.Contains("Active scene: Assets/Scenes/Level01.unity\n", text);
            StringAssert.Contains("Selected in the Editor:\n- Object Level01/Building_A/Door_03 (components: Transform, Activatable (script: Assets/Scripts/Activatable.cs))\n", text);
            StringAssert.Contains("- Asset Assets/Materials/Wall_Brick.mat (Material)\n", text);
            StringAssert.Contains("Dragged in by the user:\n- Component Lever on object Level01/Switch (Lever (script: Assets/Scripts/Lever.cs))\n", text);
            StringAssert.DoesNotContain("Mode:", text);
        }

        [Test]
        public void Refs_AreGroupedForOneButtonPerGroup()
        {
            var refs = SelectionContext.Refs(DoorSnapshot());
            Assert.AreEqual(3, refs.Count);
            Assert.AreEqual("selection", refs[0].group);
            Assert.AreEqual("selection", refs[1].group);
            Assert.AreEqual("attached-1", refs[2].group);
            Assert.AreEqual("Level01/Switch#Lever", refs[2].path);
            var link = SelectionContext.ToLink(refs[2]);
            Assert.AreEqual(LinkKind.Component, link.Kind);
            Assert.AreEqual("Level01/Switch", link.Target);
            Assert.AreEqual("Lever", link.Component);
            Assert.AreEqual("Door_03 +1", SelectionContext.GroupLabel(new[] { "Door_03", "Wall_Brick.mat" }));
            Assert.AreEqual("Door_03", SelectionContext.GroupLabel(new[] { "Door_03" }));
        }

        [Test]
        public void NothingAttached_SendsNoContext()
        {
            var s = new SelectionContext.Snapshot { Mode = AssistantMode.DoIt, PlayMode = true, ScenePath = "Assets/S.unity" };
            Assert.IsFalse(SelectionContext.HasItems(s));
            Assert.AreEqual(string.Empty, SelectionContext.Format(s));
            Assert.IsEmpty(SelectionContext.Refs(s));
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
        public void Format_IsCapped()
        {
            var s = new SelectionContext.Snapshot { ScenePath = "Assets/S.unity", TotalSelected = 500 };
            for (int i = 0; i < SelectionContext.MaxItems; i++)
                s.Selected.Add(new SelectionContext.Item { Path = "Level/" + new string('x', 200) + i, Detail = "components: Transform" });
            var text = SelectionContext.Format(s);
            Assert.LessOrEqual(Encoding.UTF8.GetByteCount(text), SelectionContext.MaxBytes);
            StringAssert.Contains("(truncated)", text);
            StringAssert.EndsWith("[/Editor context]", text);
        }

        [Test]
        public void Describe_GameObjectWithComponents()
        {
            var root = new GameObject("Building_A");
            var child = new GameObject("Door_03");
            try
            {
                child.transform.SetParent(root.transform);
                child.AddComponent<BoxCollider>();
                var items = SelectionContext.Describe(new Object[] { child, child.GetComponent<BoxCollider>(), child });
                Assert.AreEqual(2, items.Count, "duplicates are dropped");
                Assert.AreEqual("object", items[0].Kind);
                StringAssert.EndsWith("Building_A/Door_03", items[0].Path);
                StringAssert.Contains("BoxCollider", items[0].Detail);
                Assert.AreEqual("component", items[1].Kind);
                Assert.AreEqual("BoxCollider", items[1].Component);
                Assert.AreEqual("BoxCollider on Door_03", items[1].Label);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
