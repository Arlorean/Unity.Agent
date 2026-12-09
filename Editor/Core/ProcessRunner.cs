using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UnityAgent
{
    public sealed class ProcessResult
    {
        public int ExitCode;
        public string StdOut = string.Empty;
        public string StdErr = string.Empty;
        public bool TimedOut;
        public bool Cancelled;
        public string StartError;

        public bool Ok => StartError == null && !TimedOut && !Cancelled && ExitCode == 0;

        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.Append("exit=").Append(ExitCode);
            if (TimedOut) sb.Append(" (timed out)");
            if (Cancelled) sb.Append(" (cancelled)");
            if (StartError != null) sb.Append(" start error: ").Append(StartError);
            if (StdOut.Length > 0) sb.AppendLine().Append("stdout: ").Append(StdOut.Trim());
            if (StdErr.Length > 0) sb.AppendLine().Append("stderr: ").Append(StdErr.Trim());
            return AssistantLog.Redact(sb.ToString());
        }
    }

    /// <summary>
    /// Runs short, hidden commands asynchronously. Never shows a console window.
    /// Long Claude runs use <see cref="ClaudeRun"/> instead, which survives domain reloads.
    /// </summary>
    public static class ProcessRunner
    {
        public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

        public static Task<ProcessResult> RunAsync(
            string file,
            string args,
            IDictionary<string, string> env = null,
            string workingDir = null,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default,
            string stdin = null)
        {
            return Task.Run(() => Run(file, args, env, workingDir, timeout ?? DefaultTimeout, cancellationToken, stdin));
        }

        static ProcessResult Run(string file, string args, IDictionary<string, string> env, string workingDir, TimeSpan timeout, CancellationToken ct, string stdin)
        {
            var result = new ProcessResult();
            var psi = CreateHiddenStartInfo(file, args, workingDir ?? AssistantPaths.ProjectRoot, env);
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            var stdout = new StringBuilder();
            var stderr = new StringBuilder();
            var outDone = new ManualResetEventSlim(false);
            var errDone = new ManualResetEventSlim(false);

            using (var p = new Process { StartInfo = psi, EnableRaisingEvents = true })
            {
                p.OutputDataReceived += (_, e) => { if (e.Data == null) outDone.Set(); else lock (stdout) stdout.AppendLine(e.Data); };
                p.ErrorDataReceived += (_, e) => { if (e.Data == null) errDone.Set(); else lock (stderr) stderr.AppendLine(e.Data); };
                try
                {
                    if (!p.Start())
                    {
                        result.StartError = "Process did not start";
                        return result;
                    }
                }
                catch (Exception ex)
                {
                    result.StartError = ex.Message;
                    AssistantLog.Warn($"Could not start '{file}': {ex.Message}");
                    return result;
                }

                try
                {
                    if (!string.IsNullOrEmpty(stdin))
                    {
                        var bytes = new UTF8Encoding(false).GetBytes(stdin);
                        p.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                        p.StandardInput.BaseStream.Flush();
                    }
                    p.StandardInput.Close();
                }
                catch { /* the process may not read stdin */ }
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                var deadline = DateTime.UtcNow + timeout;
                while (!p.WaitForExit(100))
                {
                    if (ct.IsCancellationRequested) { result.Cancelled = true; break; }
                    if (DateTime.UtcNow > deadline) { result.TimedOut = true; break; }
                }

                if (result.Cancelled || result.TimedOut)
                {
                    KillTree(p.Id);
                    p.WaitForExit(5000);
                }
                else
                {
                    p.WaitForExit(); // flush async readers
                }

                outDone.Wait(2000);
                errDone.Wait(2000);
                try { result.ExitCode = p.HasExited ? p.ExitCode : -1; } catch { result.ExitCode = -1; }
            }

            lock (stdout) result.StdOut = stdout.ToString();
            lock (stderr) result.StdErr = stderr.ToString();
            return result;
        }

        public static ProcessStartInfo CreateHiddenStartInfo(string file, string args, string workingDir, IDictionary<string, string> env)
        {
            var psi = new ProcessStartInfo
            {
                FileName = file,
                Arguments = args ?? string.Empty,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = workingDir ?? AssistantPaths.ProjectRoot,
            };
            // Always hand children a fresh PATH so they see tools installed after Unity started.
            psi.EnvironmentVariables["PATH"] = WindowsEnvironment.GetFreshPath();
            if (env != null)
            {
                foreach (var kv in env)
                {
                    if (kv.Value == null) psi.EnvironmentVariables.Remove(kv.Key);
                    else psi.EnvironmentVariables[kv.Key] = kv.Value;
                }
            }
            return psi;
        }

        /// <summary>Kills a process and all of its children.</summary>
        public static void KillTree(int pid)
        {
            try
            {
                var psi = CreateHiddenStartInfo(SystemExe("taskkill.exe"), $"/PID {pid} /T /F", null, null);
                using (var p = Process.Start(psi)) p?.WaitForExit(10000);
            }
            catch (Exception ex)
            {
                AssistantLog.Warn($"taskkill failed for {pid}: {ex.Message}");
                try { Process.GetProcessById(pid).Kill(); } catch { /* already gone */ }
            }
        }

        public static string SystemExe(string name) =>
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), name);

        public static string PowerShellExe =>
            System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");

        /// <summary>Runs a PowerShell script hidden, with no profile and no prompts.</summary>
        public static Task<ProcessResult> RunPowerShellAsync(string script, IDictionary<string, string> env = null, TimeSpan? timeout = null, CancellationToken ct = default)
        {
            // -EncodedCommand avoids every quoting problem with the script text.
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var args = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded;
            // If Unity was started from PowerShell 7, the inherited PSModulePath points at pwsh modules and
            // Windows PowerShell 5.1 then fails to load its own (e.g. Get-AuthenticodeSignature). Without the
            // variable, 5.1 falls back to its default module path.
            var fullEnv = new Dictionary<string, string> { ["PSModulePath"] = null };
            if (env != null) foreach (var kv in env) fullEnv[kv.Key] = kv.Value;
            return RunAsync(PowerShellExe, args, fullEnv, null, timeout, ct);
        }

        /// <summary>Quotes one argument using the Windows CommandLineToArgvW rules.</summary>
        public static string QuoteArg(string arg)
        {
            if (arg == null) return "\"\"";
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"', '\n' }) < 0) return arg;
            var sb = new StringBuilder("\"");
            int backslashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\') { backslashes++; continue; }
                if (c == '"') { sb.Append('\\', backslashes * 2 + 1); sb.Append('"'); }
                else { sb.Append('\\', backslashes); sb.Append(c); }
                backslashes = 0;
            }
            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public static string JoinArgs(IEnumerable<string> args)
        {
            var sb = new StringBuilder();
            foreach (var a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(QuoteArg(a));
            }
            return sb.ToString();
        }
    }
}
