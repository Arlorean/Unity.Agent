using System.Linq;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class GitSupportTests
    {
        const string MergeTool = "C:\\Program Files\\Unity\\Editor\\Data\\Tools\\UnityYAMLMerge.exe";

        [Test]
        public void EveryMessage_CarriesTheGitRuleOfItsMode()
        {
            StringAssert.Contains(GitSupport.AskRule, SelectionContext.ModeLine(AssistantMode.Ask));
            var doIt = SelectionContext.ModeLine(AssistantMode.DoIt);
            StringAssert.Contains(GitSupport.DoItRule, doIt);
            foreach (var command in GitSupport.DoItCommands) StringAssert.Contains("`" + command + "`", doIt);
        }

        [Test]
        public void UnsavedScenes_AreNamedInDoItOnly()
        {
            var request = new ClaudeRunRequest { UserText = "merge, commit, push", Mode = AssistantMode.DoIt };
            StringAssert.DoesNotContain("\n[Unsaved in the Editor:", request.BuildPrompt());
            request.UnsavedPaths.Add("Assets/Scenes/Level01.unity");
            StringAssert.Contains("\n[Unsaved in the Editor: Assets/Scenes/Level01.unity]\n", request.BuildPrompt());
            request.Mode = AssistantMode.Ask;
            StringAssert.DoesNotContain("\n[Unsaved in the Editor:", request.BuildPrompt());
        }

        [Test]
        public void Environment_NeverWaitsForAnEditorOrATerminal()
        {
            var env = GitSupport.Environment(MergeTool, _ => null);
            Assert.AreEqual("0", env["GIT_TERMINAL_PROMPT"]);
            Assert.AreEqual("true", env["GIT_EDITOR"]);
        }

        [Test]
        public void Environment_PointsMergetoolAtTheEditorsOwn()
        {
            var env = GitSupport.Environment(MergeTool, _ => null);
            int count = int.Parse(env["GIT_CONFIG_COUNT"]);
            var config = Enumerable.Range(0, count).ToDictionary(i => env["GIT_CONFIG_KEY_" + i], i => env["GIT_CONFIG_VALUE_" + i]);
            var command = config["mergetool.unityyamlmerge.cmd"];
            StringAssert.Contains("\"C:/Program Files/Unity/Editor/Data/Tools/UnityYAMLMerge.exe\" merge ", command);
            StringAssert.Contains("s/^Left /Incoming: /", command);
            StringAssert.Contains("s/^Right /User: /", command);
            Assert.AreEqual("unityyamlmerge", config["merge.tool"]);
            Assert.AreEqual("false", config["mergetool.keepBackup"]);
        }

        [Test]
        public void Environment_KeepsGitSettingsAlreadyPassedThisWay()
        {
            var env = GitSupport.Environment(MergeTool, name => name == "GIT_CONFIG_COUNT" ? "2" : null);
            Assert.AreEqual("7", env["GIT_CONFIG_COUNT"]);
            Assert.IsFalse(env.ContainsKey("GIT_CONFIG_KEY_1"));
            Assert.AreEqual("merge.tool", env["GIT_CONFIG_KEY_2"]);
        }
    }
}
