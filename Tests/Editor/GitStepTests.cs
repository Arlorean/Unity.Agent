using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class GitStepTests
    {
        const string Release = @"{""tag_name"":""v2.56.1.windows.2"",""assets"":[
            {""name"":""Git-2.56.1.2-64-bit.tar.bz2"",""browser_download_url"":""https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.2/Git-2.56.1.2-64-bit.tar.bz2""},
            {""name"":""PortableGit-2.56.1.2-64-bit.7z.exe"",""browser_download_url"":""https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.2/PortableGit-2.56.1.2-64-bit.7z.exe""},
            {""name"":""Git-2.56.1.2-arm64.exe"",""browser_download_url"":""https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.2/Git-2.56.1.2-arm64.exe""},
            {""name"":""Git-2.56.1.2-64-bit.exe"",""browser_download_url"":""https://github.com/git-for-windows/git/releases/download/v2.56.1.windows.2/Git-2.56.1.2-64-bit.exe""}]}";

        [Test]
        public void PicksTheInstallerForTheArchitecture()
        {
            var release = Json.Parse(Release);
            Assert.AreEqual("Git-2.56.1.2-64-bit.exe", GitStep.PickInstaller(release, false).name);
            Assert.AreEqual("Git-2.56.1.2-arm64.exe", GitStep.PickInstaller(release, true).name);
        }

        [Test]
        public void IgnoresDownloadsFromElsewhere()
        {
            var release = Json.Parse(@"{""assets"":[{""name"":""Git-2.56.1.2-64-bit.exe"",""browser_download_url"":""https://example.com/Git-2.56.1.2-64-bit.exe""}]}");
            Assert.IsNull(GitStep.PickInstaller(release, false).url);
        }

        [Test]
        public void InstallsSilentlyForTheCurrentUser()
        {
            var args = GitStep.InstallerArguments(@"C:\Users\Some One\AppData\Local\Programs\Git", @"C:\Temp\install.log");
            StringAssert.Contains("/VERYSILENT", args);
            StringAssert.Contains("/NORESTART", args);
            StringAssert.Contains(@"""/DIR=C:\Users\Some One\AppData\Local\Programs\Git""", args);
        }
    }
}
