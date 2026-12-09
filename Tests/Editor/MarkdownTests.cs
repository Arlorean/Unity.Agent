using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class MarkdownTests
    {
        static string Rich(string inline, List<MdLink> links = null, string highlight = null, int current = -1)
        {
            int counter = 0;
            return Markdown.ToRichText(inline, links ?? new List<MdLink>(), new Markdown.Style(), highlight, ref counter, current);
        }

        [Test]
        public void Parse_Blocks()
        {
            var md = "# Title\n\nPara one\nstill para\n\n- a\n  - nested\n1. first\n\n```\ncode <b>\n```\n> quote\n\n---";
            var b = Markdown.Parse(md);
            CollectionAssert.AreEqual(new[] { MdBlockKind.Heading, MdBlockKind.Paragraph, MdBlockKind.ListItem, MdBlockKind.ListItem, MdBlockKind.ListItem, MdBlockKind.Code, MdBlockKind.Quote, MdBlockKind.Rule }, b.Select(x => x.Kind).ToArray());
            Assert.AreEqual(1, b[0].Level);
            Assert.AreEqual("Para one\nstill para", b[1].Text);
            Assert.AreEqual(1, b[3].Level);
            Assert.AreEqual("1.", b[4].Marker);
            Assert.AreEqual("code <b>", b[5].Text);
        }

        [Test]
        public void Parse_Table()
        {
            var md = "| Top-level object | Objects |\n|---|---:|\n| Building_A | 9 |\n| `Env` \\| x | 2 |\n\nAfter";
            var b = Markdown.Parse(md);
            Assert.AreEqual(MdBlockKind.Table, b[0].Kind);
            Assert.AreEqual(3, b[0].Rows.Count);
            CollectionAssert.AreEqual(new[] { "Top-level object", "Objects" }, b[0].Rows[0]);
            CollectionAssert.AreEqual(new[] { "`Env` | x", "2" }, b[0].Rows[2]);
            Assert.AreEqual(MdBlockKind.Paragraph, b[1].Kind);
        }

        [Test]
        public void Links_UnityAddresses()
        {
            var a = MdLink.FromAddress("unity://asset/Assets/Materials/Wall%20Brick.mat", "Wall");
            Assert.AreEqual(LinkKind.Asset, a.Kind);
            Assert.AreEqual("Assets/Materials/Wall Brick.mat", a.Target);
            var o = MdLink.FromAddress("unity://object/Level01/Building_A/Door_03", "Door");
            Assert.AreEqual(LinkKind.GameObject, o.Kind);
            Assert.AreEqual("Level01/Building_A/Door_03", o.Target);
            var c = MdLink.FromAddress("unity://component/Level01/Door_03#Activatable", "x");
            Assert.AreEqual(LinkKind.Component, c.Kind);
            Assert.AreEqual("Level01/Door_03", c.Target);
            Assert.AreEqual("Activatable", c.Component);
            var d = MdLink.FromAddress("doit:", "Increase the range to 10");
            Assert.AreEqual(LinkKind.DoIt, d.Kind);
            Assert.AreEqual("Increase the range to 10", d.Target);
            Assert.AreEqual("Make it red", MdLink.FromAddress("doit:Make%20it%20red", "label").Target);
            Assert.AreEqual(LinkKind.Web, MdLink.FromAddress("https://docs.unity3d.com/x", "docs").Kind);
            Assert.IsNull(MdLink.FromAddress("javascript:alert(1)", "x"));
        }

        [Test]
        public void ToRichText_LinksBoldCodeAndEscaping()
        {
            var links = new List<MdLink>();
            var rich = Rich("**Bold** see [Wall](unity://asset/Assets/M/Wall.mat), `Level01/Door_03`, Assets/Prefabs/Door.prefab. <color=red>x</color> [Fix it](doit:)", links);
            StringAssert.Contains("<b>Bold</b>", rich);
            StringAssert.DoesNotContain("<color=red>", rich);
            Assert.AreEqual(4, links.Count);
            Assert.AreEqual(LinkKind.Asset, links[0].Kind);
            Assert.AreEqual(LinkKind.GameObject, links[1].Kind);
            Assert.AreEqual("Assets/Prefabs/Door.prefab", links[2].Target);
            Assert.AreEqual(LinkKind.DoIt, links[3].Kind);
            StringAssert.Contains("<link=\"0\">", rich);
            StringAssert.Contains("<link=\"3\">", rich);
            StringAssert.Contains("⚡ Fix it", rich);
        }

        [Test]
        public void ToRichText_DeduplicatesLinks()
        {
            var links = new List<MdLink>();
            Rich("[a](unity://asset/Assets/X.mat) and [b](unity://asset/Assets/X.mat)", links);
            Assert.AreEqual(1, links.Count);
        }

        [Test]
        public void Highlight_MarksMatchesAndCurrentOne()
        {
            var style = new Markdown.Style();
            var rich = Rich("Door one, door two", highlight: "DOOR", current: 1);
            Assert.AreEqual(2, System.Text.RegularExpressions.Regex.Matches(rich, "<mark=").Count);
            StringAssert.Contains("<mark=" + style.CurrentMarkColor + ">door</mark>", rich);
            StringAssert.Contains("<mark=" + style.MarkColor + ">Door</mark>", rich);
        }

        [Test]
        public void PlainText_DropsAddressesAndMarkers()
        {
            var plain = Markdown.PlainText("**Door** [Wall](unity://asset/Assets/Wall.mat)\n| a | b |\n|---|---|\n| `c` | d |");
            StringAssert.Contains("Door Wall", plain);
            StringAssert.DoesNotContain("unity://", plain);
            StringAssert.DoesNotContain("**", plain);
            StringAssert.Contains("c d", plain);
            Assert.AreEqual(0, Markdown.CountMatches(plain, "unity"));
        }

        [Test]
        public void CollectLinks_FindsLinksInTables()
        {
            var links = Markdown.CollectLinks("| Object |\n|---|\n| [Door](unity://object/L/Door) |");
            Assert.AreEqual(1, links.Count);
            Assert.AreEqual(LinkKind.GameObject, links[0].Kind);
        }

        [Test]
        public void FormatTokens()
        {
            Assert.AreEqual("950", Markdown.FormatTokens(950));
            Assert.AreEqual("12.3k", Markdown.FormatTokens(12345));
            Assert.AreEqual("250k", Markdown.FormatTokens(250000));
        }
    }
}
