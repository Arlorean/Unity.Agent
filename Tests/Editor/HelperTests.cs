using System.Collections.Generic;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class HelperTests
    {
        [Test]
        public void FindUnityPlugin_PrefersOurMarketplace()
        {
            const string both = "[{\"id\":\"unity@synced\",\"enabled\":true},{\"id\":\"unity@unity-agent-plugin\",\"enabled\":true}]";
            Assert.AreEqual("unity@unity-agent-plugin", UnityPluginStep.FindUnityPlugin(both));
            Assert.AreEqual("unity@synced", UnityPluginStep.FindUnityPlugin("[{\"id\":\"unity@synced\",\"enabled\":true}]"));
            Assert.IsNull(UnityPluginStep.FindUnityPlugin("[{\"id\":\"unity@unity-agent-plugin\",\"enabled\":false}]"));
            Assert.IsNull(UnityPluginStep.FindUnityPlugin("[{\"id\":\"unityish@x\",\"enabled\":true}]"));
            Assert.IsNull(UnityPluginStep.FindUnityPlugin("[]"));
        }

        [Test]
        public void UnityAuth_IsSignedIn()
        {
            Assert.IsTrue(UnityCliAuthStep.IsSignedIn(new ProcessResult { ExitCode = 0, StdOut = "{\"success\":true,\"data\":{\"loggedIn\":true}}" }));
            Assert.IsFalse(UnityCliAuthStep.IsSignedIn(new ProcessResult { ExitCode = 3, StdOut = "{\"success\":false}" }));
            Assert.IsFalse(UnityCliAuthStep.IsSignedIn(new ProcessResult { ExitCode = 0, StdOut = "{\"success\":true,\"data\":{\"loggedIn\":false}}" }));
            Assert.IsFalse(UnityCliAuthStep.IsSignedIn(new ProcessResult { StartError = "missing" }));
        }

        [Test]
        public void JsonDiff_ListsMissingKeysAndArrayItems()
        {
            var template = Json.Parse("{\"a\":{\"b\":1,\"c\":2},\"deny\":[\"x\",\"y\"],\"new\":true}");
            var existing = Json.Parse("{\"a\":{\"b\":5},\"deny\":[\"x\"]}");
            var missing = JsonDiff.Missing(template, existing);
            CollectionAssert.AreEquivalent(new[] { "a.c = 2", "deny needs \"y\"", "new = true" }, missing);
            Assert.IsEmpty(JsonDiff.Missing(template, template));
        }

        [Test]
        public void Gitignore_LibraryDetection()
        {
            Assert.IsTrue(ProjectSetupWindow.GitignoreCoversLibrary(new[] { "/[Ll]ibrary/" }));
            Assert.IsTrue(ProjectSetupWindow.GitignoreCoversLibrary(new[] { "Library/" }));
            Assert.IsTrue(ProjectSetupWindow.GitignoreCoversLibrary(new[] { "MyGame/[Ll]ibrary/" }));
            Assert.IsFalse(ProjectSetupWindow.GitignoreCoversLibrary(new[] { "# Library/", "Temp/" }));
        }

        [Test]
        public void KeyFile_RefusesInsideProject()
        {
            Assert.IsTrue(KeyFileCreatorWindow.IsInside(@"C:\Proj\Assets\k.aikey", @"C:\Proj"));
            Assert.IsTrue(KeyFileCreatorWindow.IsInside(@"c:\proj\k.aikey", @"C:\Proj\"));
            Assert.IsFalse(KeyFileCreatorWindow.IsInside(@"C:\Project2\k.aikey", @"C:\Proj"));
        }

        [Test]
        public void MessageView_FindsAssetAndHierarchyPaths()
        {
            var md = "Selected Assets/Materials/Wall_Brick.mat. The door is `Level01/Building_A/Door_03` and see `Assets/Prefabs/Door.prefab`; code `a.b/c` and `http://x/y` are ignored.";
            var paths = MessageView.FindPaths(md);
            CollectionAssert.AreEqual(new List<string> { "Assets/Materials/Wall_Brick.mat", "Assets/Prefabs/Door.prefab", "Level01/Building_A/Door_03" }, paths);
        }

        [Test]
        public void MessageView_EscapesRichTextFromModel()
        {
            var rich = MessageView.ToRichText("**bold** <color=red>x</color> `code`");
            StringAssert.Contains("<b>bold</b>", rich);
            StringAssert.DoesNotContain("<color=red>", rich);
            StringAssert.Contains("code</color>", rich);
        }

        [Test]
        public void Redact_HidesKeys()
        {
            var s = AssistantLog.Redact("key sk-ant-api03-AbC_d-123 end");
            Assert.AreEqual("key sk-ant-[REDACTED] end", s);
        }

        [Test]
        public void FreshPath_CombineDeduplicates()
        {
            // The first spelling of each directory wins; later duplicates (any case, with or without '\') are dropped.
            Assert.AreEqual(@"C:\a;C:\b\", WindowsEnvironment.Combine(@"C:\a;C:\b\", @"c:\A;", null, @"C:\b"));
        }
    }
}
