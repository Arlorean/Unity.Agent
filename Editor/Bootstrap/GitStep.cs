using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    /// <summary>
    /// Makes sure Git is installed (Unity's Package Manager needs it to install and update packages from git URLs).
    /// If it's missing, downloads the latest Git for Windows release from GitHub, checks its signature, and installs
    /// it silently for the current user (no admin prompt) into %LOCALAPPDATA%\Programs\Git, adding it to the user PATH.
    /// </summary>
    public sealed class GitStep : ToolStepBase
    {
        public const string StepId = "git";
        public const string LatestReleaseApi = "https://api.github.com/repos/git-for-windows/git/releases/latest";
        /// <summary>Git for Windows releases and binaries are signed by its maintainer.</summary>
        public const string ExpectedSigner = "CN=Johannes Schindelin";

        public override string Id => StepId;
        public override string FriendlyName => "Getting Git ready…";

        public string ExePath { get; private set; }

        public static string PerUserInstallDir => Path.Combine(AssistantPaths.LocalAppData, "Programs", "Git");

        static IEnumerable<string> Candidates()
        {
            yield return WindowsEnvironment.FindExecutable("git.exe");
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe");
            yield return Path.Combine(PerUserInstallDir, "cmd", "git.exe");
        }

        public override async Task<bool> Detect(CancellationToken ct)
        {
            var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var exe in Candidates())
            {
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe) || !tried.Add(exe)) continue;
                var version = await ProcessRunner.RunAsync(exe, "--version", null, null, TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);
                if (!version.Ok)
                {
                    AppendDetails($"'{exe} --version' failed: {version}");
                    continue;
                }
                ExePath = exe;
                AddToProcessPath(Path.GetDirectoryName(exe));
                AssistantLog.Info($"Git found: {exe} ({version.StdOut.Trim()})");
                return true;
            }
            return false;
        }

        public override async Task<bool> Install(CancellationToken ct)
        {
            var dir = Path.Combine(Path.GetTempPath(), "UnityAgent", "git-installer");
            AssistantPaths.EnsureDir(dir);
            string installer = null;
            try
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("UnityAgent-Setup");
                    var json = await http.GetStringAsync(LatestReleaseApi).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (!Json.TryParse(json, out var release))
                    {
                        AppendDetails("Couldn't read the Git for Windows release list.");
                        return false;
                    }
                    var (name, url) = PickInstaller(release, RuntimeInformation.OSArchitecture == Architecture.Arm64);
                    if (url == null)
                    {
                        AppendDetails("No Git for Windows installer found in the latest release.");
                        return false;
                    }
                    installer = Path.Combine(dir, name);
                    AssistantLog.Info("Downloading " + url);
                    using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        using (var file = File.Create(installer))
                            await response.Content.CopyToAsync(file).ConfigureAwait(false);
                    }
                }

                var (ok, sig) = await SignatureVerifier.VerifyAsync(installer, ExpectedSigner, ct).ConfigureAwait(false);
                if (!ok)
                {
                    AppendDetails($"Signature rejected for the Git installer: {sig}");
                    return false;
                }

                var log = Path.Combine(dir, "install.log");
                var args = InstallerArguments(PerUserInstallDir, log);
                AssistantLog.Info("Installing Git for Windows: " + Path.GetFileName(installer) + " " + args);
                var r = await ProcessRunner.RunAsync(installer, args, null, null, TimeSpan.FromMinutes(15), ct).ConfigureAwait(false);
                AssistantLog.Info("Git installer: " + r);
                if (!r.Ok)
                {
                    AppendDetails("Installer: " + r + (File.Exists(log) ? " (log: " + log + ")" : ""));
                    return false;
                }
                return File.Exists(Path.Combine(PerUserInstallDir, "cmd", "git.exe"));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                AppendDetails("Git install: " + ex.Message);
                return false;
            }
            finally
            {
                try { if (installer != null && File.Exists(installer)) File.Delete(installer); } catch { /* best effort */ }
            }
        }

        /// <summary>The 64-bit (or ARM64) "Git-x.y.z-64-bit.exe" installer in a GitHub release.</summary>
        public static (string name, string url) PickInstaller(object release, bool arm64)
        {
            var pattern = new Regex(arm64 ? @"^Git-[\d.]+-arm64\.exe$" : @"^Git-[\d.]+-64-bit\.exe$", RegexOptions.IgnoreCase);
            var assets = Json.Arr(release, "assets");
            if (assets == null) return (null, null);
            foreach (var a in assets)
            {
                var name = Json.Str(a, "name");
                var url = Json.Str(a, "browser_download_url");
                if (name != null && pattern.IsMatch(name) && url != null && url.StartsWith("https://github.com/git-for-windows/", StringComparison.Ordinal))
                    return (name, url);
            }
            return (null, null);
        }

        /// <summary>Silent, no-restart, per-user install that puts git on the user PATH.</summary>
        public static string InstallerArguments(string installDir, string logFile) =>
            "/VERYSILENT /NORESTART /NOCANCEL /SP- /SUPPRESSMSGBOXES /o:PathOption=Cmd " +
            ProcessRunner.QuoteArg("/DIR=" + installDir) + " " + ProcessRunner.QuoteArg("/LOG=" + logFile);

        /// <summary>So Git is usable straight away by this Editor and the tools it starts, without a restart.</summary>
        static void AddToProcessPath(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            var path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var p in path.Split(';'))
                if (string.Equals(p.Trim().TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            Environment.SetEnvironmentVariable("PATH", path.TrimEnd(';') + ";" + dir);
        }
    }
}
