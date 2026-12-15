using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class StreamJsonParserTests
    {
        static string Fixture(string name)
        {
            var path = Path.Combine(AssistantPaths.PackageRoot, "Tests", "Editor", "Fixtures~", name);
            return File.ReadAllText(path, Encoding.UTF8);
        }

        static List<StreamEvent> ParseAll(string text) => new StreamJsonParser().Feed(text);

        [Test]
        public void RecordedRun_ProducesExpectedEvents()
        {
            var events = ParseAll(Fixture("read-file-success.jsonl"));

            var init = events.OfType<InitEvent>().Single();
            Assert.AreEqual("a9c41c0c-0723-4ac5-9cbf-81f35f5cc6bb", init.SessionId);
            Assert.AreEqual("ANTHROPIC_API_KEY", init.ApiKeySource);
            Assert.IsTrue(init.HasUnityPlugin);
            CollectionAssert.Contains(init.Tools, "Read");

            var tool = events.OfType<ToolUseEvent>().Single();
            Assert.AreEqual("Read", tool.Name);
            Assert.AreEqual("Looking through project files…", tool.Summary);

            Assert.IsTrue(events.OfType<ToolResultEvent>().Single().Ok);

            var streamed = string.Concat(events.OfType<TextDeltaEvent>().Select(d => d.Text));
            Assert.AreEqual("The file says \"hello from file\".", streamed);

            var full = events.OfType<AssistantMessageEvent>().Single();
            Assert.AreEqual(streamed, full.Text);
            Assert.AreEqual(full.MessageId, events.OfType<TextDeltaEvent>().First().MessageId);

            var result = events.OfType<ResultEvent>().Single();
            Assert.IsFalse(result.IsError);
            Assert.AreEqual("success", result.Subtype);
            Assert.AreEqual("a9c41c0c-0723-4ac5-9cbf-81f35f5cc6bb", result.SessionId);
            Assert.IsTrue(result.CostUsd.HasValue && result.CostUsd.Value > 0);
            Assert.AreEqual(4, result.InputTokens);
            Assert.AreEqual(131, result.OutputTokens);
            Assert.AreEqual(54081, result.CacheReadTokens);
            Assert.AreEqual(19595, result.CacheCreationTokens);
            Assert.AreEqual(2276, result.ApiMs);
            Assert.AreEqual(2, result.NumTurns);
            Assert.IsInstanceOf<ResultEvent>(events.Last());
        }

        [Test]
        public void PartialLines_AreBufferedUntilComplete()
        {
            var text = Fixture("read-file-success.jsonl");
            var parser = new StreamJsonParser();
            var events = new List<StreamEvent>();
            // Feed in awkward chunk sizes so lines are split everywhere.
            for (int i = 0; i < text.Length; i += 37)
                events.AddRange(parser.Feed(text.Substring(i, System.Math.Min(37, text.Length - i))));
            Assert.AreEqual(ParseAll(text).Count, events.Count);
            Assert.AreEqual(string.Empty, parser.PendingText);
        }

        [Test]
        public void IncompleteFinalLine_IsNotParsed()
        {
            var parser = new StreamJsonParser();
            var events = parser.Feed("{\"type\":\"result\",\"subtype\":\"success\",\"is_err");
            Assert.AreEqual(0, events.Count);
            events = parser.Feed("or\":false,\"session_id\":\"s\"}\n");
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual("s", ((ResultEvent)events[0]).SessionId);
        }

        [Test]
        public void AuthFailure_IsReportedAsError()
        {
            var events = ParseAll(Fixture("auth-failure.jsonl"));
            var msg = events.OfType<AssistantMessageEvent>().Single();
            Assert.AreEqual("authentication_failed", msg.Error);
            var result = events.OfType<ResultEvent>().Single();
            Assert.IsTrue(result.IsError);
            Assert.AreEqual(FailureKind.BadKey, ErrorClassifier.Classify(result, msg.Error, "", null));
        }

        [Test]
        public void ToolsSubagentsRetriesAndUnknownEvents()
        {
            var parser = new StreamJsonParser();
            var unknown = new List<string>();
            parser.UnknownType += unknown.Add;
            var events = parser.Feed(Fixture("tools-and-subagent.jsonl"));

            Assert.IsFalse(events.OfType<InitEvent>().Single().HasUnityPlugin);

            var tools = events.OfType<ToolUseEvent>().ToList();
            Assert.AreEqual(2, tools.Count);
            Assert.AreEqual("Checking the scene in the Editor…", tools[0].Summary);
            Assert.AreEqual("Reading Unity documentation…", tools[1].Summary);

            var results = events.OfType<ToolResultEvent>().ToList();
            Assert.IsFalse(results[0].Ok);
            StringAssert.Contains("NOT_SIGNED_IN", results[0].Snippet);
            Assert.IsTrue(results[1].Ok);
            Assert.IsTrue(ErrorClassifier.IsUnitySignInProblem(results[0].Snippet));

            var sub = events.OfType<TextDeltaEvent>().Single();
            Assert.IsTrue(sub.IsSubagent);

            Assert.AreEqual("billing_error", events.OfType<ApiRetryEvent>().Single().Error);

            var result = events.OfType<ResultEvent>().Single();
            Assert.IsTrue(result.IsError, "non-success subtype counts as error");
            Assert.AreEqual(1, result.PermissionDenials);
            Assert.AreEqual(FailureKind.MaxTurns, ErrorClassifier.Classify(result, null, "", null));

            CollectionAssert.Contains(unknown, "some_future_event");
        }

        [Test]
        public void GarbageLines_AreIgnored()
        {
            var events = ParseAll("not json\n\n{\"type\":\"result\",\"subtype\":\"success\"}\n");
            Assert.AreEqual(1, events.Count);
        }

        [Test]
        public void ErrorClassifier_DetectsOutOfCredit()
        {
            var r = new ResultEvent { IsError = true, ResultText = "Credit balance is too low" };
            Assert.AreEqual(FailureKind.OutOfCredit, ErrorClassifier.Classify(r, null, "", null));
            Assert.AreEqual(FailureKind.OutOfCredit, ErrorClassifier.Classify(null, "billing_error", "", null));
            Assert.AreEqual(FailureKind.Other, ErrorClassifier.Classify(new ResultEvent { IsError = true, ResultText = "boom" }, null, "", null));
        }

        [Test]
        public void ErrorClassifier_TellsNoConnectionFromBusy()
        {
            var failed = new ResultEvent { IsError = true, ResultText = "API Error" };
            Assert.AreEqual(FailureKind.NoConnection, ErrorClassifier.Classify(failed, "server_error", "", null, new ApiRetryEvent()));
            Assert.AreEqual(FailureKind.Busy, ErrorClassifier.Classify(failed, "server_error", "", null, new ApiRetryEvent { HttpStatus = 529 }));
            Assert.AreEqual(FailureKind.BadKey, ErrorClassifier.Classify(failed, "authentication_failed", "", null, new ApiRetryEvent { HttpStatus = 401 }));
        }

        [Test]
        public void FriendlyActivity_NeverShowsRawInput()
        {
            var input = new Dictionary<string, object> { ["command"] = "rm -rf secret-folder" };
            var line = FriendlyActivity.Describe("Bash", input);
            Assert.AreEqual("Running a command…", line);
            Assert.AreEqual("Changing a file…", FriendlyActivity.Describe("Edit", null));
            Assert.AreEqual("Searching the web…", FriendlyActivity.Describe("WebSearch", null));
            Assert.IsNull(FriendlyActivity.Describe("TodoWrite", null));
        }

        [Test]
        public void Json_RoundTripsEscapes()
        {
            var original = new Dictionary<string, object> { ["a"] = "line\n\"quoted\" \\ \u0001", ["n"] = 1.5, ["b"] = true, ["z"] = null, ["l"] = new List<object> { 1.0, "x" } };
            var parsed = Json.Parse(Json.Serialize(original));
            Assert.AreEqual(original["a"], Json.Str(parsed, "a"));
            Assert.AreEqual(1.5, Json.Num(parsed, "n"));
            Assert.IsTrue(Json.Bool(parsed, "b"));
            Assert.AreEqual(2, Json.Arr(parsed, "l").Count);
        }
    }
}
