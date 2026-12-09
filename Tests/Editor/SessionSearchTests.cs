using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class SessionSearchTests
    {
        static SessionRecord Session(string id, params (string kind, string text)[] items)
        {
            var s = new SessionRecord { id = id, projectId = "p", title = "" };
            foreach (var (kind, text) in items) s.items.Add(new SessionItem { id = id + s.items.Count, kind = kind, text = text });
            return s;
        }

        [Test]
        public void Find_IsCaseInsensitive_InOrder_AndIgnoresAddresses()
        {
            var a = Session("a", ("user", "Where is the DOOR?"), ("assistant", "The [door](unity://object/L/Door) and another door."), ("activity", "door activity is not searched"));
            var b = Session("b", ("user", "lights"), ("assistant", "No doors here... wait, one door"));
            var hits = SessionSearch.Find(new[] { a, b }, "door");
            Assert.AreEqual(5, hits.Count);
            Assert.AreSame(a, hits[0].Session);
            Assert.AreEqual(0, hits[0].ItemIndex);
            Assert.AreEqual(1, hits[2].ItemIndex);
            Assert.AreEqual(1, hits[2].MatchInItem);
            Assert.AreSame(b, hits[3].Session);
            Assert.IsFalse(SessionSearch.Matches(Session("c", ("assistant", "[x](unity://object/L/Door)")), "door"));
        }

        [Test]
        public void Find_TitleOnlyMatch_ListsSession()
        {
            var s = Session("t");
            s.title = "Lighting review";
            var hits = SessionSearch.Find(new[] { s }, "lighting");
            Assert.AreEqual(1, hits.Count);
            Assert.AreEqual(-1, hits[0].ItemIndex);
        }

        [Test]
        public void ParseAiMatches_MapsEntriesAndValidatesWords()
        {
            var s = Session("a", ("user", "how bright are the lamps"), ("assistant", "The point lights are at intensity 1."));
            var refs = new List<(SessionRecord, int)> { (s, 0), (s, 1) };
            var hits = SessionSearch.ParseAiMatches("```json\n{\"matches\":[{\"entry\":\"E1\",\"words\":\"point lights\"},{\"entry\":\"E0\",\"words\":\"not in text\"},{\"entry\":\"E9\"}]}\n```", refs);
            Assert.AreEqual(2, hits.Count);
            Assert.AreEqual(1, hits[0].ItemIndex);
            Assert.AreEqual("point lights", hits[0].Term);
            Assert.AreEqual("", hits[1].Term);
            Assert.IsEmpty(SessionSearch.ParseAiMatches("no json", refs));
        }

        [Test]
        public void ReplyAsksUser_DetectsQuestionsAndActions()
        {
            Assert.IsTrue(SessionRunner.ReplyAsksUser("Which door do you mean?"));
            Assert.IsTrue(SessionRunner.ReplyAsksUser("Want me to fix it? **Yes or no?**"));
            Assert.IsTrue(SessionRunner.ReplyAsksUser("You can [Increase the range](doit:) if you like."));
            Assert.IsFalse(SessionRunner.ReplyAsksUser("Done. There are 3 doors."));
            Assert.IsFalse(SessionRunner.ReplyAsksUser("Why? Because the layer is wrong.\nFixed."));
            Assert.IsFalse(SessionRunner.ReplyAsksUser(""));
        }
    }
}
