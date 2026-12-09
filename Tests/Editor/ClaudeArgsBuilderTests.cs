using System.Linq;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class ClaudeArgsBuilderTests
    {
        static string ValueAfter(System.Collections.Generic.List<string> args, string flag)
        {
            int i = args.IndexOf(flag);
            Assert.GreaterOrEqual(i, 0, flag + " missing");
            return args[i + 1];
        }

        [Test]
        public void AlwaysIncludesStreamingFlags()
        {
            var args = ClaudeArgsBuilder.Build(new ClaudeRunRequest { UserText = "hi" }, "sys.md", "settings.json");
            CollectionAssert.Contains(args, "-p");
            Assert.AreEqual("stream-json", ValueAfter(args, "--output-format"));
            CollectionAssert.Contains(args, "--verbose");
            CollectionAssert.Contains(args, "--include-partial-messages");
            Assert.AreEqual("dontAsk", ValueAfter(args, "--permission-mode"));
            Assert.AreEqual("sys.md", ValueAfter(args, "--append-system-prompt-file"));
            Assert.AreEqual("settings.json", ValueAfter(args, "--settings"));
        }

        [Test]
        public void NeverPassesPromptOrDangerousFlags()
        {
            var req = new ClaudeRunRequest { UserText = "SECRET QUESTION", Context = "[Editor context]", Mode = AssistantMode.DoIt };
            var joined = string.Join(" ", ClaudeArgsBuilder.Build(req, "s", "t"));
            StringAssert.DoesNotContain("SECRET QUESTION", joined);
            StringAssert.DoesNotContain("dangerously", joined);
            StringAssert.DoesNotContain("bypassPermissions", joined);
            StringAssert.DoesNotContain("sk-ant", joined);
        }

        [Test]
        public void AskMode_IsReadOnly()
        {
            var args = ClaudeArgsBuilder.Build(new ClaudeRunRequest { Mode = AssistantMode.Ask }, null, null);
            var allowed = ValueAfter(args, "--allowedTools").Split(',');
            var denied = ValueAfter(args, "--disallowedTools").Split(',');
            CollectionAssert.IsSubsetOf(new[] { "Read", "Glob", "Grep", "WebSearch", "WebFetch", "Skill", "Bash(unity *)", "PowerShell(unity *)" }, allowed);
            CollectionAssert.DoesNotContain(allowed, "Edit");
            CollectionAssert.DoesNotContain(allowed, "Write");
            CollectionAssert.IsSubsetOf(new[] { "Edit", "Write", "NotebookEdit" }, denied);
        }

        [Test]
        public void DoItMode_AddsEditAndWrite()
        {
            var args = ClaudeArgsBuilder.Build(new ClaudeRunRequest { Mode = AssistantMode.DoIt }, null, null);
            var allowed = ValueAfter(args, "--allowedTools").Split(',');
            var denied = ValueAfter(args, "--disallowedTools").Split(',');
            CollectionAssert.Contains(allowed, "Edit");
            CollectionAssert.Contains(allowed, "Write");
            CollectionAssert.DoesNotContain(denied, "Edit");
            CollectionAssert.Contains(denied, "NotebookEdit");
        }

        [Test]
        public void ResumeModelAndMaxTurns()
        {
            var args = ClaudeArgsBuilder.Build(new ClaudeRunRequest { SessionId = "abc", Model = "sonnet", MaxTurns = 12 }, null, null);
            Assert.AreEqual("abc", ValueAfter(args, "--resume"));
            Assert.AreEqual("sonnet", ValueAfter(args, "--model"));
            Assert.AreEqual("12", ValueAfter(args, "--max-turns"));

            var none = ClaudeArgsBuilder.Build(new ClaudeRunRequest(), null, null);
            CollectionAssert.DoesNotContain(none, "--resume");
            CollectionAssert.DoesNotContain(none, "--model");
            CollectionAssert.DoesNotContain(none, "--max-turns");
        }

        [Test]
        public void UnsafeModelNames_AreDropped()
        {
            var args = ClaudeArgsBuilder.Build(new ClaudeRunRequest { Model = "sonnet & calc" }, null, null);
            CollectionAssert.DoesNotContain(args, "--model");
            Assert.IsTrue(ClaudeArgsBuilder.IsSafeModelName("claude-sonnet-5-5[1m]"));
        }

        [Test]
        public void SettingsJson_DeniesSecretsAndDestructiveCommands()
        {
            var root = Json.Parse(ClaudeArgsBuilder.BuildSettingsJson());
            var deny = Json.Arr(Json.Obj(root, "permissions"), "deny").Cast<string>().ToList();
            CollectionAssert.Contains(deny, "Read(./**/*.aikey)");
            CollectionAssert.Contains(deny, "Bash(git push *)");
            CollectionAssert.Contains(deny, "PowerShell(git push *)");
        }

        [Test]
        public void QuoteArg_FollowsWindowsRules()
        {
            Assert.AreEqual("plain", ProcessRunner.QuoteArg("plain"));
            Assert.AreEqual("\"Bash(unity *)\"", ProcessRunner.QuoteArg("Bash(unity *)"));
            Assert.AreEqual("\"a \\\"b\\\"\"", ProcessRunner.QuoteArg("a \"b\""));
            Assert.AreEqual("\"C:\\dir with space\\\\\"", ProcessRunner.QuoteArg("C:\\dir with space\\"));
            Assert.AreEqual("\"\"", ProcessRunner.QuoteArg(""));
        }

        [Test]
        public void Prompt_ModeLineThenContextThenQuestion()
        {
            var req = new ClaudeRunRequest { UserText = "Select the wall material", Context = "[Editor context]\nX\n[/Editor context]" };
            Assert.AreEqual(SelectionContext.ModeLine(AssistantMode.Ask) + "\n\n[Editor context]\nX\n[/Editor context]\n\nSelect the wall material", req.BuildPrompt());
        }

        [Test]
        public void Effort_IsPassedOnlyWhenValid()
        {
            var args = ClaudeArgsBuilder.Build(new ClaudeRunRequest { Effort = "high" }, null, null);
            Assert.AreEqual("high", ValueAfter(args, "--effort"));
            CollectionAssert.DoesNotContain(ClaudeArgsBuilder.Build(new ClaudeRunRequest { Effort = "turbo" }, null, null), "--effort");
            CollectionAssert.DoesNotContain(ClaudeArgsBuilder.Build(new ClaudeRunRequest(), null, null), "--effort");
        }
    }
}
