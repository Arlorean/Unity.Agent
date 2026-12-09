using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class McpAndExportTests
    {
        static string ValueAfter(List<string> args, string flag) => args[args.IndexOf(flag) + 1];

        [Test]
        public void Mcp_OffByDefault_UsesStrictConfigAndAllowsNoMcpTools()
        {
            var args = ClaudeArgsBuilder.Build(new ClaudeRunRequest { McpServers = new List<string> { "unityMCP" } }, null, null);
            CollectionAssert.Contains(args, "--strict-mcp-config");
            StringAssert.DoesNotContain("mcp__", ValueAfter(args, "--allowedTools"));
        }

        [Test]
        public void Mcp_On_AllowsTheProjectServers()
        {
            var args = ClaudeArgsBuilder.Build(new ClaudeRunRequest { UseMcp = true, McpServers = new List<string> { "unityMCP", "bad name&calc" } }, null, null);
            CollectionAssert.DoesNotContain(args, "--strict-mcp-config");
            var allowed = ValueAfter(args, "--allowedTools").Split(',');
            CollectionAssert.Contains(allowed, "mcp__unityMCP");
            Assert.IsFalse(allowed.Any(a => a.Contains("calc")), "unsafe server names are skipped");
        }

        [Test]
        public void ModeLine_CarriesTheCommandRule()
        {
            StringAssert.Contains("only single commands starting with `unity`", SelectionContext.ModeLine(AssistantMode.Ask));
            StringAssert.StartsWith("[Mode: Ask", SelectionContext.ModeLine(AssistantMode.Ask));
        }

        [Test]
        public void Result_ListsDeniedCommands()
        {
            var line = "{\"type\":\"result\",\"subtype\":\"success\",\"permission_denials\":[{\"tool_name\":\"PowerShell\",\"tool_input\":{\"command\":\"$code = 'x'\"}},{\"tool_name\":\"Edit\",\"tool_input\":{\"file_path\":\"Assets/A.cs\"}}]}";
            var r = (ResultEvent)new StreamJsonParser().ParseLine(line).Single();
            Assert.AreEqual(2, r.PermissionDenials);
            CollectionAssert.AreEqual(new[] { "PowerShell: $code = 'x'", "Edit: Assets/A.cs" }, r.Denials);
        }

        [Test]
        public void Export_QuestionReplyAndSession()
        {
            var s = new SessionRecord { id = "s", title = "Lights" };
            var q = new SessionItem { id = "q1", kind = SessionSchema.KindUser, text = "How many lights?", mode = SessionSchema.ModeAsk, model = "", effort = "high" };
            q.turnId = q.id;
            q.contextRefs.Add(new ContextRef { kind = "component", path = "L/Lamp#Light", label = "Light on Lamp", group = "selection" });
            s.items.Add(q);
            s.items.Add(new SessionItem { id = "a", kind = SessionSchema.KindActivity, turnId = "q1", text = "Checking the scene in the Editor…" });
            s.items.Add(new SessionItem { id = "b", kind = SessionSchema.KindAssistant, turnId = "q1", text = "There are **6** lights." });
            s.items.Add(new SessionItem { id = "c", kind = SessionSchema.KindError, turnId = "q1", text = "1 command was skipped.", details = "PowerShell: $code = 'x'" });

            StringAssert.Contains("Context: L/Lamp › Light", SessionExport.Question(q));
            var reply = SessionExport.Reply(s, q);
            StringAssert.Contains("_Checking the scene in the Editor…_", reply);
            StringAssert.Contains("There are **6** lights.", reply);
            StringAssert.Contains("**Problem:** 1 command was skipped.", reply);
            StringAssert.Contains("PowerShell: $code = 'x'", reply);
            var all = SessionExport.Session(s);
            StringAssert.StartsWith("# Lights", all);
            StringAssert.Contains("## You (Ask, High effort)", all);
            StringAssert.Contains("## Assistant", all);
        }
    }
}
