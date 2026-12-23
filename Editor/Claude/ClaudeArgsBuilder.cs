using System.Collections.Generic;

namespace UnityAgent
{
    /// <summary>
    /// Builds the Claude Code command line for one turn. Never includes the prompt or the key:
    /// the prompt goes in on stdin and the key in the child's environment.
    /// </summary>
    public static class ClaudeArgsBuilder
    {
        /// <summary>Read-only tools plus Unity CLI commands. Used in both modes.</summary>
        public static readonly string[] AskAllowedTools =
        {
            "Read",
            "Glob",
            "Grep",
            "WebSearch",
            "WebFetch",
            "Skill",
            "Bash(unity *)",
            "PowerShell(unity *)",
        };

        public static readonly string[] DoItExtraTools = { "Edit", "Write" };

        public static readonly string[] AskDisallowedTools = { "Edit", "Write", "NotebookEdit" };
        public static readonly string[] DoItDisallowedTools = { "NotebookEdit" };

        /// <summary>
        /// Deny rules passed with --settings in both modes. Project settings allow rules are ignored by
        /// `claude -p` in folders that were never trusted, so we never rely on them.
        /// </summary>
        static readonly string[] s_SharedDenyRules =
        {
            "Read(./**/*.aikey)",
            "Read(./.env)",
            "Read(./.env.*)",
            "Read(~/.claude/.credentials.json)",
            "Bash(git reset --hard *)",
            "Bash(rm -rf *)",
            "PowerShell(git reset --hard *)",
            "PowerShell(Remove-Item * -Recurse *)",
        };

        /// <summary>The deny rules for a mode: the shared ones and the git commands that mode refuses.</summary>
        /// <param name="mode">The mode the run is started in.</param>
        /// <returns>Rules in Claude Code's permission syntax.</returns>
        public static IReadOnlyList<string> DenyRules(AssistantMode mode)
        {
            var list = new List<string>(s_SharedDenyRules);
            list.AddRange(ShellRules(mode == AssistantMode.DoIt ? GitSupport.DoItDeniedCommands : GitSupport.AskDeniedCommands));
            return list;
        }

        /// <summary>Each command as a rule for both shells: Claude Code uses PowerShell where Git Bash is missing.</summary>
        static IEnumerable<string> ShellRules(IEnumerable<string> commands)
        {
            foreach (var command in commands)
            {
                yield return "Bash(" + command + ")";
                yield return "PowerShell(" + command + ")";
            }
        }

        public static IReadOnlyList<string> AllowedTools(AssistantMode mode) => AllowedTools(mode, null);

        public static IReadOnlyList<string> AllowedTools(AssistantMode mode, IEnumerable<string> mcpServers)
        {
            var list = new List<string>(AskAllowedTools);
            if (mode == AssistantMode.DoIt)
            {
                list.AddRange(DoItExtraTools);
                list.AddRange(ShellRules(GitSupport.DoItCommands));
            }
            if (mcpServers != null)
                foreach (var server in mcpServers)
                    if (IsSafeServerName(server)) list.Add("mcp__" + server);
            return list;
        }

        /// <summary>MCP server names go on a cmd.exe command line inside a tool rule; only allow plain identifiers.</summary>
        public static bool IsSafeServerName(string name) =>
            !string.IsNullOrEmpty(name) && System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9_\-]{1,64}$");

        public static IReadOnlyList<string> DisallowedTools(AssistantMode mode) =>
            mode == AssistantMode.DoIt ? DoItDisallowedTools : AskDisallowedTools;

        /// <param name="systemPromptFile">File appended to Claude Code's system prompt.</param>
        /// <param name="settingsFile">Per-run settings JSON with deny rules (may be null).</param>
        public static List<string> Build(ClaudeRunRequest request, string systemPromptFile, string settingsFile)
        {
            var args = new List<string>
            {
                "-p",
                "--output-format", "stream-json",
                "--verbose",
                "--include-partial-messages",
                // Anything not pre-approved below is denied instead of waiting for a prompt nobody can answer.
                "--permission-mode", "dontAsk",
            };

            if (!string.IsNullOrEmpty(systemPromptFile))
            {
                args.Add("--append-system-prompt-file");
                args.Add(systemPromptFile);
            }

            if (!string.IsNullOrEmpty(settingsFile))
            {
                args.Add("--settings");
                args.Add(settingsFile);
            }

            // MCP servers only when asked for: otherwise none at all (not the project's, plugins' or the user's).
            if (!request.UseMcp) args.Add("--strict-mcp-config");

            args.Add("--allowedTools");
            args.Add(string.Join(",", AllowedTools(request.Mode, request.UseMcp ? request.McpServers : null)));
            args.Add("--disallowedTools");
            args.Add(string.Join(",", DisallowedTools(request.Mode)));

            if (!string.IsNullOrEmpty(request.SessionId))
            {
                args.Add("--resume");
                args.Add(request.SessionId);
            }

            if (IsSafeModelName(request.Model))
            {
                args.Add("--model");
                args.Add(request.Model.Trim());
            }

            if (!string.IsNullOrEmpty(request.Effort) && AgentUserSettings.IsValidEffort(request.Effort))
            {
                args.Add("--effort");
                args.Add(request.Effort);
            }

            if (request.MaxTurns > 0)
            {
                args.Add("--max-turns");
                args.Add(request.MaxTurns.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            return args;
        }

        /// <summary>Model names go on a cmd.exe command line, so only allow plain identifiers.</summary>
        public static bool IsSafeModelName(string model) =>
            !string.IsNullOrWhiteSpace(model) &&
            System.Text.RegularExpressions.Regex.IsMatch(model.Trim(), @"^[A-Za-z0-9._:\-\[\]]{1,100}$");

        /// <summary>The JSON written to the per-run settings file.</summary>
        /// <param name="mode">The mode the run is started in; it decides which git commands are refused.</param>
        /// <returns>Claude Code settings holding the deny rules.</returns>
        public static string BuildSettingsJson(AssistantMode mode)
        {
            var settings = new Dictionary<string, object>
            {
                ["permissions"] = new Dictionary<string, object>
                {
                    ["deny"] = new List<object>(DenyRules(mode)),
                },
            };
            return Json.Serialize(settings, pretty: true);
        }
    }
}
