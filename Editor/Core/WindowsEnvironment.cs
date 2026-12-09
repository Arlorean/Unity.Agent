using System;
using System.Collections.Generic;
using System.IO;

namespace UnityAgent
{
    /// <summary>
    /// The Editor's own PATH is frozen when Unity starts, so it is stale after an installer
    /// runs. These helpers read the current Machine + User PATH from the registry instead.
    /// </summary>
    public static class WindowsEnvironment
    {
        public static string GetFreshPath()
        {
            var machine = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? string.Empty;
            var user = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? string.Empty;
            var process = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            return Combine(Expand(machine), Expand(user), process);
        }

        public static string Combine(params string[] paths)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var parts = new List<string>();
            foreach (var p in paths)
            {
                if (string.IsNullOrEmpty(p)) continue;
                foreach (var raw in p.Split(';'))
                {
                    var entry = raw.Trim().Trim('"');
                    if (entry.Length == 0) continue;
                    if (seen.Add(entry.TrimEnd('\\'))) parts.Add(entry);
                }
            }
            return string.Join(";", parts);
        }

        static string Expand(string value) => string.IsNullOrEmpty(value) ? value : Environment.ExpandEnvironmentVariables(value);

        /// <summary>Finds <paramref name="name"/> (with PATHEXT) on the fresh PATH. Returns null if not found.</summary>
        public static string FindExecutable(string name, string extraDirs = null)
        {
            var path = Combine(extraDirs, GetFreshPath());
            var exts = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';');
            var hasExt = Path.HasExtension(name);
            foreach (var dir in path.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    if (hasExt)
                    {
                        var full = Path.Combine(dir, name);
                        if (File.Exists(full)) return full;
                        continue;
                    }
                    // Prefer a real .exe: .cmd shims can't be launched without cmd.exe.
                    var exe = Path.Combine(dir, name + ".exe");
                    if (File.Exists(exe)) return exe;
                    foreach (var ext in exts)
                    {
                        if (string.IsNullOrEmpty(ext)) continue;
                        var full = Path.Combine(dir, name + ext.ToLowerInvariant());
                        if (File.Exists(full)) return full;
                    }
                }
                catch (ArgumentException)
                {
                    // Malformed PATH entry; skip it.
                }
            }
            return null;
        }
    }
}
