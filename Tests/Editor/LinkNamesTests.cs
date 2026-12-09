using System.Collections.Generic;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class LinkNamesTests
    {
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            ["DataPad_SecurityUpdate"] = "Game_VerticalSlice/Level/DataPad_SecurityUpdate",
            ["DataPad_CushyJob"] = "Game_VerticalSlice/Level/DataPad_CushyJob",
            ["Point Light 1"] = "Game_VerticalSlice/Lights (Main)/Point Light 1",
            ["Door_1"] = "S/Door_1",
            ["Door_10"] = "S/Door_10",
        };

        [Test]
        public void PlainNamesAndInlineCodeBecomeLinks()
        {
            var md = "There are 2:\n\n- DataPad_SecurityUpdate\n- `DataPad_CushyJob`\n\nAlso Point Light 1.";
            var linked = Markdown.LinkKnownNames(md, Names);
            StringAssert.Contains("[DataPad_SecurityUpdate](unity://object/Game_VerticalSlice/Level/DataPad_SecurityUpdate)", linked);
            StringAssert.Contains("[DataPad_CushyJob](unity://object/Game_VerticalSlice/Level/DataPad_CushyJob)", linked);
            StringAssert.Contains("[Point Light 1](unity://object/Game_VerticalSlice/Lights%20%28Main%29/Point%20Light%201)", linked);
            // The address decodes back to the real path.
            var link = MdLink.FromAddress("unity://object/Game_VerticalSlice/Lights%20%28Main%29/Point%20Light%201", "x");
            Assert.AreEqual("Game_VerticalSlice/Lights (Main)/Point Light 1", link.Target);
            // Visible text is unchanged (search still matches the same words).
            Assert.AreEqual(Markdown.PlainText(md).Replace("`", ""), Markdown.PlainText(linked).Replace("`", ""));
        }

        [Test]
        public void WholeWordsOnly_LongestFirst_AndExistingLinksAndCodeUntouched()
        {
            var md = "Door_10 and Door_1 but not Door_100 or MyDoor_1. [Door_1](unity://object/S/Door_1) ```\nDoor_1\n``` https://x/Door_1";
            var linked = Markdown.LinkKnownNames(md, Names);
            StringAssert.StartsWith("[Door_10](unity://object/S/Door_10) and [Door_1](unity://object/S/Door_1) but not Door_100 or MyDoor_1.", linked);
            StringAssert.Contains(" [Door_1](unity://object/S/Door_1) ```", linked);
            StringAssert.Contains("```\nDoor_1\n```", linked);
            StringAssert.EndsWith("https://x/Door_1", linked);
        }

        [Test]
        public void NoNames_NoChange()
        {
            Assert.AreEqual("hello", Markdown.LinkKnownNames("hello", new Dictionary<string, string>()));
            Assert.AreEqual("hello", Markdown.LinkKnownNames("hello", null));
        }

        [Test]
        public void ModeLine_AsksForLinks()
        {
            StringAssert.Contains("unity://object/", SelectionContext.ModeLine(AssistantMode.Ask));
        }
    }
}
