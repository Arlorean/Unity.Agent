using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class ModelCatalogTests
    {
        static string Fixture => File.ReadAllText(Path.Combine(AssistantPaths.PackageRoot, "Tests", "Editor", "Fixtures~", "models.json"), Encoding.UTF8);

        [Test]
        public void Parse_ReadsNamesVersionsLimitsAndEfforts()
        {
            var models = ModelCatalog.Parse(Fixture);
            Assert.AreEqual(4, models.Count);
            Assert.AreEqual("claude-fable-5-2", models[0].Id, "newest first");
            var opus = models.Single(m => m.Id == "claude-opus-5-5");
            Assert.AreEqual("Claude Opus 5.5", opus.DisplayName);
            Assert.AreEqual("opus", opus.Line);
            Assert.AreEqual(1000000, opus.MaxInputTokens);
            Assert.AreEqual(128000, opus.MaxOutputTokens);
            CollectionAssert.AreEqual(new[] { "low", "medium", "high", "xhigh", "max" }, opus.Efforts);
            CollectionAssert.AreEqual(new[] { "low", "medium", "high" }, models.Single(m => m.Line == "haiku").Efforts);
            StringAssert.Contains("1M token context", opus.Describe());
        }

        [Test]
        public void Parse_Garbage_IsEmpty()
        {
            Assert.IsEmpty(ModelCatalog.Parse("nope"));
            Assert.IsEmpty(ModelCatalog.Parse("{\"data\":[{\"display_name\":\"no id\"}]}"));
        }

        [Test]
        public void Capitalize()
        {
            Assert.AreEqual("Opus", ModelCatalog.Capitalize("opus"));
            Assert.AreEqual("Xhigh", ModelCatalog.Capitalize("xhigh"));
            Assert.AreEqual("", ModelCatalog.Capitalize(""));
        }
    }
}
