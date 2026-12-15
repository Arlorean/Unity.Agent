using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class RunProgressTests
    {
        static readonly DateTime Start = new DateTime(2026, 12, 14, 12, 48, 1, DateTimeKind.Utc);

        static DateTime After(double seconds) => Start.AddSeconds(seconds);

        static RunProgress Replay(IEnumerable<StreamEvent> events)
        {
            var progress = new RunProgress(Start);
            foreach (var e in events) progress.Apply(e, Start);
            return progress;
        }

        static List<StreamEvent> Fixture(string name) =>
            new StreamJsonParser().Feed(File.ReadAllText(Path.Combine(AssistantPaths.PackageRoot, "Tests", "Editor", "Fixtures~", name)));

        [Test]
        public void Starting_ShowsTimeOnlyOnceItTakesAWhile()
        {
            var progress = new RunProgress(Start);
            Assert.AreEqual("Starting…", progress.Describe(After(1)));
            Assert.AreEqual("Starting… 5s", progress.Describe(After(5)));
            Assert.AreEqual("Starting… 33s (slower than usual)", progress.Describe(After(33)));
        }

        [Test]
        public void EachStage_HasItsOwnTextAndClock()
        {
            var progress = new RunProgress(Start);
            progress.Apply(new RequestingEvent(), After(2));
            Assert.AreEqual("Waiting for Claude… 12s", progress.Describe(After(14)));
            progress.Apply(new ReplyStartedEvent(), After(14));
            progress.Apply(new ThinkingEvent(), After(15));
            Assert.AreEqual("Thinking… 1m 05s", progress.Describe(After(79)));
            progress.Apply(new TextDeltaEvent { Text = "Hi" }, After(80));
            Assert.AreEqual("Writing…", progress.Describe(After(81)));
            progress.Apply(new ToolUseEvent { Name = "Read" }, After(82));
            Assert.AreEqual("Working…", progress.Describe(After(83)));
        }

        [Test]
        public void SubagentEvents_DontChangeTheStage()
        {
            var progress = Replay(new StreamEvent[] { new ToolUseEvent { Name = "Agent" }, new TextDeltaEvent { Text = "x", IsSubagent = true } });
            Assert.AreEqual(RunStage.UsingTool, progress.Stage);
        }

        [Test]
        public void NoReply_SaysSoAndFailsAsNoConnection()
        {
            var events = Fixture("no-reply.jsonl");
            var progress = Replay(events);
            Assert.AreEqual("No reply from Claude. Check your internet connection. Trying again… 20s", progress.Describe(After(20)));
            AssertFailsAs(FailureKind.NoConnection, events, progress);
        }

        [Test]
        public void DroppedConnection_CountsTheRetriesAndFailsAsNoConnection()
        {
            var events = Fixture("connection-dropped.jsonl");
            var progress = Replay(events);
            Assert.AreEqual("Can't reach Claude. Check your internet connection. Trying again (7 of 7)…", progress.Describe(After(1)));
            AssertFailsAs(FailureKind.NoConnection, events, progress);
        }

        static void AssertFailsAs(FailureKind expected, List<StreamEvent> events, RunProgress progress)
        {
            var error = events.OfType<AssistantMessageEvent>().Single().Error;
            Assert.AreEqual(expected, ErrorClassifier.Classify(events.OfType<ResultEvent>().Single(), error, "", null, progress.Trouble));
        }

        [Test]
        public void BusyApi_IsNotBlamedOnTheConnection()
        {
            var progress = Replay(new[] { new ApiRetryEvent { Attempt = 2, MaxRetries = 7, HttpStatus = 529 } });
            Assert.AreEqual("Claude is busy. Trying again (2 of 7)…", progress.Describe(After(1)));
        }

        [Test]
        public void Trouble_IsForgottenOnceClaudeAnswers()
        {
            var retry = new ApiRetryEvent { Attempt = 1, MaxRetries = 1, NoResponse = true };
            Assert.IsNotNull(Replay(new StreamEvent[] { retry, new RequestingEvent() }).Trouble);
            Assert.IsNull(Replay(new StreamEvent[] { retry, new ReplyStartedEvent() }).Trouble);
            Assert.IsNull(Replay(new StreamEvent[] { retry, new AssistantMessageEvent { Text = "Hi" } }).Trouble);
        }

        [Test]
        public void RecordedAnswer_EndsWritingWithNoTrouble()
        {
            var progress = Replay(Fixture("read-file-success.jsonl"));
            Assert.AreEqual(RunStage.Writing, progress.Stage);
            Assert.IsNull(progress.Trouble);
        }

        [Test]
        public void ConnectionLimits_LeaveTheUsersOwnValuesAlone()
        {
            CollectionAssert.AreEquivalent(new[] { "API_TIMEOUT_MS", "CLAUDE_CODE_MAX_RETRIES" }, ClaudeRun.ConnectionLimits(_ => null).Keys);
            CollectionAssert.AreEquivalent(new[] { "CLAUDE_CODE_MAX_RETRIES" }, ClaudeRun.ConnectionLimits(n => n == "API_TIMEOUT_MS" ? "900000" : null).Keys);
        }

        [Test]
        public void TryAgain_IsOnlyForTheLatestQuestion()
        {
            var s = new SessionRecord { projectId = SessionCatalog.CurrentProjectId };
            s.items.Add(new SessionItem { id = "q1", kind = SessionSchema.KindUser, text = "First" });
            s.items.Add(new SessionItem { id = "q2", kind = SessionSchema.KindUser, text = "Second" });
            Assert.IsFalse(SessionRunner.CanTryAgain(s, "q1"));
            Assert.AreEqual(SessionRunner.CanSend(s, out _), SessionRunner.CanTryAgain(s, "q2"));
        }
    }
}
