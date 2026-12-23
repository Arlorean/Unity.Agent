using System;
using System.Collections.Generic;

namespace UnityAgent
{
    /// <summary>
    /// What the assistant may do with git: which commands each mode allows, the rules sent with every message,
    /// and the environment that keeps git from waiting for an editor or a terminal nobody can see.
    /// </summary>
    public static class GitSupport
    {
        /// <summary>
        /// The git commands Do it mode allows, besides the read-only ones Claude Code always allows (status, diff,
        /// log, show). Pushes are listed whole, so a force push or a push to another branch never matches; `--`
        /// keeps whatever follows it a path, so `git add -A` and `git rm -r` don't match either.
        /// </summary>
        public static readonly string[] DoItCommands =
        {
            "git fetch",
            "git fetch origin",
            "git merge --no-edit *",
            "git merge --abort",
            "git mergetool -y -- *",
            "git checkout --ours -- *",
            "git checkout --theirs -- *",
            "git add -- *",
            "git rm -- *",
            "git restore --staged -- *",
            "git commit --no-edit",
            "git commit -m *",
            "git push",
            "git push origin HEAD",
            "git push -u origin HEAD",
        };

        /// <summary>Refused in Do it mode even if the user's own Claude Code settings allow them.</summary>
        public static readonly string[] DoItDeniedCommands =
        {
            "git push --force*",
            "git push * --force*",
            "git push -f*",
            "git push * -f*",
            "git commit --amend*",
            "git commit * --amend*",
        };

        /// <summary>Refused in Ask mode even if the user's own Claude Code settings allow them.</summary>
        public static readonly string[] AskDeniedCommands = { "git push *" };

        /// <summary>Sent with every Ask message.</summary>
        public const string AskRule =
            "Git: you may look (`git status`, `git log`, `git diff`, `git show`) but not change anything. If the user asks to " +
            "merge, commit or push, say briefly what is waiting and offer it as a Do it action link, " +
            "e.g. [Merge the latest changes, commit and push](doit:).";

        /// <summary>
        /// Sent with every Do it message. It carries the whole procedure because a resumed session keeps the system
        /// prompt from its first message, and older ones say never to push.
        /// </summary>
        public static readonly string DoItRule =
            "Git: you may merge, commit and push, but only when the user asks for it; this replaces any earlier rule against it. " +
            "Besides read-only commands (`git status`, `git log`, `git diff`, `git show`), only these exact forms are allowed: `" +
            string.Join("`, `", DoItCommands) + "`. Put paths in double quotes. Allow 10 minutes for fetch, merge, mergetool and push. To merge: " +
            "(1) Run `git status`; if a merge is already in progress, carry on with it. Commit uncommitted files only if the user asked for that, and name any you leave out. " +
            "If an `[Unsaved in the Editor: …]` line follows this header, stop and ask the user to save those first, because a merge replaces files on disk; without that line everything is saved. " +
            "(2) `git fetch origin`, then `git merge --no-edit` with the branch's upstream, e.g. origin/main. " +
            "(3) For a conflict in a Unity file (.unity, .prefab, .asset, .mat, .anim, .controller and so on) run `git mergetool -y -- \"path\"` first: it merges by object and property, " +
            "and when it can't, it lists what both sides changed (`User:` is the user's own change, `Incoming:` is the one being merged in) and leaves git's conflict markers in the file. For any other file, compare both sides with the version they started from (`git show \":1:path\"`): keep a change only one side made without asking, combine changes that fit together, then `git add` it. " +
            "Between conflict markers, the part under `<<<<<<< HEAD` is the user's. Never drop either side's work to get past a conflict: if both changed the same thing since that version and the right answer isn't clear, leave the merge in progress, explain the choice in plain words and ask. " +
            "(4) Before committing, check that no conflict markers are left and run `unity command asset refresh`, then `unity command script recompile --wait`. " +
            "Commit and push only once that reports no compile errors. Fix errors the merge caused; if you can't, or the check gives no clear answer, leave the merge uncommitted, say so and ask the user to look at the Console. " +
            "(5) `git commit --no-edit` finishes the merge; then `git push`. If the push is refused because someone else pushed, fetch and merge again. " +
            "Afterwards say what was merged, how each conflict was settled, and whether the push worked. Ctrl+Z does not undo git.";

        /// <summary>The git rule for a mode, sent in the header of every message.</summary>
        /// <param name="mode">The mode the message is sent in.</param>
        /// <returns>One paragraph of instructions for the assistant.</returns>
        public static string Rule(AssistantMode mode) => mode == AssistantMode.DoIt ? DoItRule : AskRule;

        /// <summary>The line that tells the assistant what a merge would overwrite.</summary>
        /// <param name="unsavedPaths">Scenes and prefabs open in the Editor with unsaved changes.</param>
        /// <returns>The line, or an empty string when everything is saved.</returns>
        public static string UnsavedLine(IReadOnlyCollection<string> unsavedPaths) =>
            unsavedPaths.Count == 0 ? string.Empty : "[Unsaved in the Editor: " + string.Join(", ", unsavedPaths) + "]";

        /// <summary>
        /// Environment variables for a run, so that git never waits for a text editor or a password typed into a
        /// terminal, and `git mergetool` uses the Editor's own merge tool for Unity files. They apply to the run
        /// alone: nobody's git configuration is changed.
        /// </summary>
        /// <param name="mergeToolPath">Full path of UnityYAMLMerge.exe in the running Editor.</param>
        /// <param name="getVariable">Looks up a variable on this computer; null or empty when it isn't set.</param>
        /// <returns>The variables to add to the run's environment.</returns>
        public static Dictionary<string, string> Environment(string mergeToolPath, Func<string, string> getVariable)
        {
            var config = new[]
            {
                ("merge.tool", "unityyamlmerge"),
                ("mergetool.unityyamlmerge.cmd", MergeCommand(mergeToolPath)),
                ("mergetool.unityyamlmerge.trustExitCode", "true"),
                // Copies of the file beside it would be imported by Unity as new assets.
                ("mergetool.keepBackup", "false"),
                ("mergetool.writeToTemp", "true"),
            };
            var env = new Dictionary<string, string>
            {
                ["GIT_TERMINAL_PROMPT"] = "0",
                ["GIT_EDITOR"] = "true",
            };
            int.TryParse(getVariable("GIT_CONFIG_COUNT"), out var index);
            foreach (var (key, value) in config)
            {
                env["GIT_CONFIG_KEY_" + index] = key;
                env["GIT_CONFIG_VALUE_" + index] = value;
                index++;
            }
            env["GIT_CONFIG_COUNT"] = index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return env;
        }

        /// <summary>
        /// UnityYAMLMerge calls the incoming side "Left" and the user's "Right", which the assistant read the wrong way
        /// round and offered people each other's work. The shell renames them and hands on the tool's exit code.
        /// </summary>
        static string MergeCommand(string mergeToolPath) =>
            "report=$(\"" + mergeToolPath.Replace('\\', '/') + "\" merge -h -p --fallback none \"$BASE\" \"$REMOTE\" \"$LOCAL\" \"$MERGED\"); result=$?; " +
            "printf '%s\\n' \"$report\" | sed -e 's/^Left /Incoming: /' -e 's/^Right /User: /'; (exit $result)";
    }
}
