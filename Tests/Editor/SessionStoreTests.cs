using System.IO;
using System.Linq;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class SessionStoreTests
    {
        string m_Root;

        [SetUp]
        public void SetUp()
        {
            m_Root = Path.Combine(Path.GetTempPath(), "UnityAgentTests-" + System.Guid.NewGuid().ToString("N"));
            SessionStore.RootOverride = m_Root;
        }

        [TearDown]
        public void TearDown()
        {
            SessionStore.RootOverride = null;
            if (Directory.Exists(m_Root)) Directory.Delete(m_Root, true);
        }

        [Test]
        public void ProjectId_IsStableReadableAndPathSpecific()
        {
            var a = SessionStore.ProjectIdFor("unity", "My Game", @"C:\Work\MyGame");
            Assert.AreEqual(a, SessionStore.ProjectIdFor("unity", "My Game", @"c:\work\mygame\"));
            StringAssert.StartsWith("unity-My_Game-", a);
            Assert.AreNotEqual(a, SessionStore.ProjectIdFor("unity", "My Game", @"C:\Other\MyGame"));
            Assert.AreNotEqual(a, SessionStore.ProjectIdFor("blender", "My Game", @"C:\Work\MyGame"));
        }

        [Test]
        public void Project_And_Session_RoundTrip()
        {
            var p = SessionStore.EnsureProject("unity", "Game", "My Great Game", @"C:\Game", "6000.6.11f1");
            StringAssert.StartsWith("unity-Game-", p.id);
            // The display name can change without changing the id (history stays attached).
            Assert.AreEqual(p.id, SessionStore.EnsureProject("unity", "Game", "Renamed", @"C:\Game", "6000.6.11f1").id);
            p = SessionStore.EnsureProject("unity", "Game", "My Great Game", @"C:\Game", "6000.6.11f1");
            p.folders.Add(new FolderRecord { id = "f1", name = "Lighting" });
            p.folders.Add(new FolderRecord { id = "f2", name = "Doors", parentId = "f1" });
            SessionStore.SaveProject(p);

            var s = new SessionRecord { id = SessionSchema.NewId(), projectId = p.id, title = "Lights", folderId = "f2", mode = SessionSchema.ModeDoIt, model = "sonnet", effort = "high", agentSessionId = "abc" };
            var q = new SessionItem { id = "q1", kind = SessionSchema.KindUser, text = "How many lights?", mode = SessionSchema.ModeAsk };
            q.turnId = q.id;
            q.stats.inputTokens = 10;
            q.stats.outputTokens = 20;
            q.contextRefs.Add(new ContextRef { kind = "object", path = "L/Door", label = "Door" });
            s.items.Add(q);
            s.items.Add(new SessionItem { id = "a1", kind = SessionSchema.KindAssistant, turnId = "q1", text = "**6** lights" });
            SessionStore.SaveSession(s);

            var p2 = SessionStore.LoadProjects().Single();
            Assert.AreEqual("My Great Game", p2.name);
            Assert.AreEqual("unity", p2.tool);
            Assert.AreEqual("f1", p2.folders.Single(f => f.id == "f2").parentId);

            var files = SessionStore.ListSessionFiles(p.id);
            Assert.AreEqual(1, files.Count);
            var s2 = SessionStore.LoadSession(p.id, s.id);
            Assert.AreEqual("Lights", s2.title);
            Assert.AreEqual(AssistantMode.DoIt, s2.Mode);
            Assert.AreEqual("abc", s2.agentSessionId);
            Assert.AreEqual(2, s2.items.Count);
            Assert.AreEqual(20, s2.items[0].stats.outputTokens);
            Assert.AreEqual("Door", s2.items[0].contextRefs[0].label);

            // Plain, tool-neutral JSON on disk.
            var json = File.ReadAllText(SessionStore.SessionFile(p.id, s.id));
            StringAssert.Contains("\"agentSessionId\": \"abc\"", json);
            StringAssert.Contains("\"mode\": \"doit\"", json);
        }

        [Test]
        public void Settings_DefaultsAndRoundTrip()
        {
            var s = AgentUserSettings.Instance;
            Assert.IsTrue(s.showStats);
            Assert.IsFalse(s.showCost, "cost is off by default");
            Assert.AreEqual("opus", s.DefaultModel);
            Assert.AreEqual("high", s.DefaultEffort);
            s.defaultModel = "sonnet";
            s.defaultEffort = "low";
            s.Save();
            var json = File.ReadAllText(SessionStore.SettingsFile);
            StringAssert.Contains("\"defaultModel\": \"sonnet\"", json);
            Assert.IsTrue(AgentUserSettings.IsValidEffort("xhigh"));
            Assert.IsFalse(AgentUserSettings.IsValidEffort("turbo"));
        }

        [Test]
        public void Titles_AreFirstLineTrimmed()
        {
            Assert.AreEqual("Select the wall material", SessionRunner.MakeTitle("\n  Select the wall material\nplease"));
            Assert.AreEqual(58, SessionRunner.MakeTitle(new string('x', 100)).Length);
        }
    }
}
