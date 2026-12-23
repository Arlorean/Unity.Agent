# Verified facts

Everything this package relies on, checked on **2026-12-09** against current docs and against the tools installed on the build machine (Claude Code 2.1.332, Unity CLI 1.0.1 locally / 1.3.0 latest, Unity 6000.6.11f1). Re-check when upgrading.

Legend: ✅ matches the plan · ⚠️ differs from the plan (what the package does instead is stated)

## 1. Claude Code CLI

Sources: https://code.claude.com/docs/en/cli-reference · https://code.claude.com/docs/en/headless · `claude --help` (2.1.332)

| Item | Result |
|---|---|
| `-p`, `--output-format stream-json`, `--verbose`, `--include-partial-messages`, `--resume <id>`, `--model`, `--max-turns` | ✅ All exist. `--include-partial-messages` requires `-p` + stream-json. Every stream-json example uses `--verbose`; we always pass it. |
| `--allowedTools` / `--disallowedTools` | ✅ Comma- or space-separated. We pass one comma-joined argument each. A bare name in `--disallowedTools` removes the tool from the session entirely (confirmed: `Edit`/`Write` absent from `init.tools`). |
| `--append-system-prompt` | ⚠️ We use **`--append-system-prompt-file <path>`** (also documented) so the prompt text never sits on the command line. |
| System prompt on `--resume` | ⚠️ The system prompt is recorded on a conversation's first request and reused on resume (`--system-prompt-snapshot`, default on). Changing the appended text later has no effect, so the **Ask / Do it rules are sent in the per-message `[Editor context]` header** instead of only in the system prompt. Tool permissions are enforced per run by flags regardless. |
| Prompt on stdin | ✅ "Non-interactive mode reads stdin" when no prompt argument is given (10 MB cap). |
| Permission prompts in `-p` | ⚠️ Since 2.1.302 `-p` starts in manual mode and denies unapproved calls. We pass **`--permission-mode dontAsk`** so anything not pre-approved is denied immediately and nothing waits for a prompt. Verified end to end: a non-`unity` PowerShell command was denied, `unity --version` ran. |
| Project `.claude/settings.json` in `-p` | ⚠️ **Project allow rules and `extraKnownMarketplaces` are ignored by `claude -p` in a folder that was never trusted** (no trust dialog appears in `-p`). So all allow rules go on the command line, deny rules go in a per-run `--settings` file, and the Unity plugin is installed at **user** scope by the bootstrapper. The project template is still useful for interactive Claude Code sessions. |
| stream-json `system/init` | ✅ Fields used: `session_id`, `model`, `apiKeySource`, `claude_code_version`, `tools[]`, `plugins[] {name, path, source}`. Recorded sample: `Tests/Editor/Fixtures~/read-file-success.jsonl`. May be preceded by `system/plugin_install` and hook events. |
| `assistant` | ✅ `message.id`, `message.content[]` of `text` / `tool_use {id,name,input}`; one `assistant` line per completed content block; optional top-level `error` (`authentication_failed`, `billing_error`, …); subagent output has non-null `parent_tool_use_id`. |
| `user` tool results | ✅ `message.content[]` of `tool_result {tool_use_id, content, is_error?}`. |
| `stream_event` | ✅ `event.type == content_block_delta` with `delta.type == text_delta`; top-level `api_message_id` ties deltas to the final `assistant` message (used to avoid duplicating text). |
| `result` | ✅ `subtype` (`success`, `error_max_turns`, `error_during_execution`, `error_max_budget_usd`, …), `is_error` (can be true with `success`), `session_id`, `total_cost_usd`, `result` (absent on error subtypes, which carry `errors[]`), `permission_denials[]`. |
| `system/api_retry` | ✅ `error` is one of `authentication_failed`, `billing_error`, `rate_limit`, … (used for error mapping). |
| Exit code | ✅ 0 even for in-run failures (they are reported in the `result`), so we rely on the stream, not the exit code. |

## 2. Permission rules

Source: https://code.claude.com/docs/en/permissions · https://code.claude.com/docs/en/tools-reference

| Item | Result |
|---|---|
| Bash rules | ✅ `Bash(unity *)` (preferred; `Bash(unity:*)` is equivalent legacy syntax). The space matters. |
| PowerShell tool | ✅ Tool name `PowerShell`, rules `PowerShell(unity *)`, same shape as Bash, case-insensitive, aliases canonicalised. Enabled automatically on Windows without Git Bash; on by default for Console accounts with Git Bash too. **Gotcha:** with Git Bash installed, denying any `Bash(...)` turns the PowerShell tool off unless a scoped `PowerShell(...)` rule exists; we always include `PowerShell(unity *)`. |
| Read rules | ✅ gitignore-style paths: `Read(./**/*.aikey)` is relative to the working directory; `~/` is the home folder. |
| Skills | ✅ `Skill` allows all skills; `Skill(name)` / `Skill(name *)` narrow it. We allow `Skill` (skills are instructions; actions still go through the tool rules). |
| `--dangerously-skip-permissions` / `bypassPermissions` | Never used (unit test asserts it). |

## 3. Plugins

Sources: https://code.claude.com/docs/en/plugins/cli-reference · https://code.claude.com/docs/en/settings-reference · https://code.claude.com/docs/en/env-vars · https://github.com/Unity-Technologies/unity-agent-plugin

| Item | Result |
|---|---|
| `claude plugin marketplace add <owner/repo>` | ✅ Default scope user. |
| `claude plugin install <plugin@marketplace> --scope user` | ✅ "Already installed" exits 0. Non-TTY installs of plugins that run a marketplace-declared command need `-y`; we **don't** pass `-y` (we never auto-accept commands). |
| `claude plugin list --json` | ✅ Items have `id`, `version`, `scope`, `enabled`, `installPath`. Used for detection. |
| `claude plugin marketplace update <name>` | ✅ Plus `claude plugin update <id> --scope user` to pick up a new plugin version. |
| `extraKnownMarketplaces` / `enabledPlugins` | ✅ Format as in the plan (`{"source":{"source":"github","repo":"…"}}`). |
| `CLAUDE_CODE_SYNC_PLUGIN_INSTALL=1` | ✅ Exists: in `-p` mode waits for plugin installation before the first query (emits `system/plugin_install` events). |
| Unity plugin id | ✅ Marketplace `unity-agent-plugin`, plugin `unity`, id **`unity@unity-agent-plugin`** (v0.1.10-beta). |
| Unity plugin contents | ⚠️ No MCP servers and no commands. One entry skill `using-unity` indexing ~35 reference skills, plus a `SessionStart` hook telling the agent to load it. It drives the Editor through the **Unity CLI**, so the agent needs `unity` on PATH (we add it) and the Pipeline package in the project. |

## 4. Authentication

Sources: https://code.claude.com/docs/en/authentication · https://code.claude.com/docs/en/settings-reference#apikeyhelper

| Item | Result |
|---|---|
| `ANTHROPIC_API_KEY` in `-p` | ✅ "In non-interactive mode (`-p`), the key is always used when present." No approval prompt, no trust dialog. We pass it only in the child process environment and clear `ANTHROPIC_AUTH_TOKEN`. |
| `apiKeyHelper` | ✅ A settings string run via `cmd` on Windows; stdout becomes the key; cached 5 min. Lower precedence than `ANTHROPIC_API_KEY`. Not needed given the above; kept as the fallback in the manual test checklist. |

## 5. Claude Code on Windows

Source: https://code.claude.com/docs/en/setup

| Item | Result |
|---|---|
| Installer | ✅ `irm https://claude.ai/install.ps1 \| iex`, no admin. |
| Location | ✅ `%USERPROFILE%\.local\bin\claude.exe` (stated via the uninstall instructions). |
| Auto-update | ✅ Native installs update in the background (takes effect next start). WinGet/Homebrew installs do **not** auto-update. |
| Signature | ✅ "signed by "Anthropic, PBC"". Verified locally: `Valid`, `CN="Anthropic, PBC"`. |
| Git for Windows | ✅ Optional. Without it Claude Code uses the PowerShell tool. |
| `claude doctor` | ✅ Read-only diagnostics, no session. Shown in the Diagnostics window. |

## 6. Unity CLI

Sources: https://docs.unity.com/en-us/unity-cli/use-unity-cli · https://docs.unity.com/en-us/unity-cli/reference/accounts-licenses-cloud-commands · https://docs.unity.com/en-us/unity-cli/reference/output-formats · release notes Sept–Dec 2026 · `unity --help`

| Item | Result |
|---|---|
| Installer | ✅ `irm https://unity.com/install.ps1 \| iex` (served from `public-cdn.cloud.unity3d.com/hub/prod/cli/install.ps1`; verifies SHA-256). |
| `UNITY_CLI_HOME` | ✅ Installs to `<UNITY_CLI_HOME>\bin\unity.exe`. Default is `%LOCALAPPDATA%\Unity\bin` (from the script). |
| Installer side effects | ⚠️ Adds its folder to the user PATH, writes `%APPDATA%\UnityHub\cli-install.json`, and unless `UNITY_CLI_SKIP_SETUP=1` runs `unity plugin --refresh` and `unity skill install --all` (installs Unity's agent skills into detected AI clients). We keep the default behaviour. The **Unity Hub now installs and auto-updates the CLI too**, so most machines will already have it at the default location. |
| `unity self-update` | ✅ Exists (alias `upgrade`). May exit 1 with `UPGRADE_NOT_WRITABLE`, or not apply to WinGet/Hub installs; we log and carry on. |
| `unity auth status` | ⚠️ Exit code **3** when not signed in (`NOT_SIGNED_IN` / `SESSION_EXPIRED` with `--json`, `success:false`); signed-in JSON has `data.loggedIn`. Used for detection. |
| Hub sign-in sharing | ⚠️ Partly shared (same Credential Manager entry once both are signed in), but a Hub-only sign-in does **not** make `unity auth status` succeed by itself. Expect the one-time "Sign in to Unity" step on some machines. |
| `unity auth login` | ✅ Browser sign-in. |
| `unity pipeline install` | ✅ Options `--project-path`, `--package-version`, `--force`. Refuses Unity 6000.5.0–6000.5.2. |
| `unity doctor` | ✅ Diagnostic snapshot; shown in the Diagnostics window. |
| Global flags | `--json`, `--non-interactive`, `--no-banner`, env `UNITY_NON_INTERACTIVE`, `UNITY_NO_BANNER`, `UNITY_NO_PAGER`. Exit codes: 0 ok, 1 general, 2 usage, 3 auth, 4 config, 6 failed, 7 unreachable. |
| Signer | ⚠️ Not stated in the docs. Verified locally: `Valid`, **`CN=Unity Technologies SF`** (DigiCert issuer); release notes name the same publisher. The package requires a valid signature whose subject contains `Unity Technologies`. |

## 7. Unity Pipeline package

Sources: https://docs.unity.com/en-us/unity-cli/unity-pipeline/unity-pipeline-package · https://docs.unity3d.com/Packages/com.unity.pipeline@1.0/index.html

✅ `com.unity.pipeline` (1.0.1): a local HTTP API the Unity CLI uses to control the running Editor (`unity command`). Minimum **Unity 6.0**; 6000.5.0–6000.5.2 unsupported. Available from Unity's public registry (packages.unity.com). ⚠️ Since 0.2.1 it is a **dependency of this package** (changed from the plan at the owner's request, so installing the package needs no setup step); `unity pipeline install` is no longer used.

## 8. Unity 6.6 main toolbar API

Sources: https://docs.unity.com/en-us/engine/6000.3/script-reference/unityeditor/toolbars/maintoolbarelementattribute · Unity 6000.6.11f1 `UnityEditor.CoreModule.xml` / `UnityEditor.EditorToolbarModule.xml` · https://docs.unity.com/en-us/engine/6000.7/manual/extending-the-editor/toolbar-custom-controls-lp/toolbar-add-button.md

| Item | Result |
|---|---|
| API | ✅ `[MainToolbarElement(path, defaultDockPosition = …, defaultDockIndex = …)]` on a static method returning `MainToolbarElement`; `new MainToolbarButton(MainToolbarContent, Action)`; `MainToolbarContent(string text, Texture2D image, string tooltip)`. Present in 6000.6.11f1; the package compiles against it. |
| Dock index | ⚠️ Indices ≤ 100 are reserved for built-in elements; we use 200 on the right. |
| Visibility | ⚠️ **Unity hides custom toolbar elements until the user turns them on** (right-click the main toolbar, or its ⋮ menu, and tick "Unity Agent/Open Assistant"). There's no public API to show it automatically, so the README and owner guide include this step and the `Tools/Unity Agent/Open` menu item always works. |

## 9. Anthropic API key check

Sources: https://platform.claude.com/docs/en/api/models/list · https://platform.claude.com/docs/en/api/versioning · https://platform.claude.com/docs/en/api/errors

| Item | Result |
|---|---|
| `GET https://api.anthropic.com/v1/models` | ✅ Costs no tokens. We add `?limit=1`. |
| Headers | ⚠️ `x-api-key` still works but is now called the legacy header (preferred: `Authorization: Bearer`); `anthropic-version: 2023-06-01` is still valid (latest is `2026-10-21`; the header is optional for this endpoint). We keep `x-api-key` + `2023-06-01`, as planned; both are supported. |
| Invalid key | ✅ 401 `authentication_error`. |
| Out of credit / spend limit | ⚠️ Not pinned down in the docs: 402 `billing_error`, 400 `invalid_request_error` ("credit balance is too low" or workspace spend limit), or 429 with `enforced_spend_limit_reached`. We treat 402, or any body mentioning credit balance / billing / spend limit, as "budget has run out". |

## 10. Found during testing on the build machine

- **PowerShell module path**: when Unity is started from a PowerShell 7 session, child `powershell.exe` (5.1) processes inherit pwsh's `PSModulePath` and fail to load `Microsoft.PowerShell.Security`, so `Get-AuthenticodeSignature` is "not found". The package clears `PSModulePath` for every PowerShell child process.
- **WinGet installs** of Claude Code live behind a symlink in `%LOCALAPPDATA%\Microsoft\WinGet\Links`; the signature check resolves the link first. WinGet installs don't auto-update.
- **Unity plugin from claude.ai**: an organization can sync the Unity plugin to users as `unity@synced`. The package accepts any enabled `unity@…` plugin and only runs updates for its own `unity@unity-agent-plugin` install.
- **Headless permission check** (Claude Code 2.1.332, Ask mode flags): `unity --version` ran via the Bash tool; `Edit`/`Write` were absent from the session's tools; a `PowerShell` `Get-ChildItem` call was denied by `dontAsk`.
- **Bad key**: with an invalid `ANTHROPIC_API_KEY`, the stream contains an `assistant` message with `"error":"authentication_failed"` and text "Invalid API key · Fix external API key", then a `result` with `is_error:true`. The window shows the friendly "key isn't working" message and the key setup.

## 11. Added for sessions (0.2.0), checked 2026-12-09

| Item | Result |
|---|---|
| `--effort <level>` | ✅ In `claude --help` (2.1.332): low, medium, high, xhigh, max. Passed per run, so it can change mid-session. |
| `--model` on `--resume` | ✅ Each run passes its own flags; a resumed session runs with the new model. |
| Concurrent runs | One `claude -p` process per session, each with its own `--resume` id and output folder. Two runs never resume the same session at once (the window blocks it). |
| Resume after reboot | ✅ Claude Code keeps sessions on disk (per working directory); `--resume <id>` from the project folder continues them. A run that was cut off by a reboot has no `result` line; the window marks it interrupted. |
| Usage figures | ✅ The `result` line carries `usage.input_tokens`, `cache_read_input_tokens`, `cache_creation_input_tokens`, `output_tokens`, `duration_api_ms`, `duration_ms`, `num_turns`, `total_cost_usd` (fixture test). |
| AI search | `claude --bare -p --output-format json --model haiku --tools "" --max-turns 1 --no-session-persistence`, prompt on stdin. `--bare` reads only `ANTHROPIC_API_KEY` and skips plugins, hooks and CLAUDE.md, which keeps it fast and cheap. |
| UI Toolkit rich-text links | ⚠️ `<link="id">` tags with `PointerUpLinkTagEvent`, `PointerOverLinkTagEvent` and `PointerOutLinkTagEvent` are in the **`UnityEngine.UIElements.Experimental`** namespace in 6000.6. They work (checked in the Editor), but may change in a later Unity version; the buttons under each reply are the fallback. |
| `TreeView` | ✅ `SetRootItems`, `selectionType = Multiple`, `selectedIds`, `SetSelectionByIdWithoutNotify`, `ExpandItem`, `ScrollToItemById` in 6000.6. `selectionChanged` also fires after a rebuild, so the window ignores re-selection of the session it already shows. |
| Recycle Bin | `SHFileOperationW` with `FO_DELETE` + `FOF_ALLOWUNDO` (P/Invoke). Restoring the folder from the Recycle Bin brings the session back. |
| Claude icon | From `https://claude.ai/images/claude_app_icon.png`: the spark cut out onto transparency at 16/32/64 px, loaded at runtime from `Icons~`. Claude and the spark are Anthropic trademarks. |

## 12. Models API metadata (checked 2026-12-09)

`GET /v1/models` returns, per model: `id`, `display_name` ("Claude Opus 5.5"), `line` (the family alias Claude Code accepts, e.g. `opus`), `created_at`, `max_input_tokens`, `max_tokens`, `deprecated_at`, `retires_at`, `lifecycle`, and `capabilities` including `effort.{low,medium,high,xhigh,max}.supported`. There are no descriptions, so tooltips show the id, release date and limits. The window fetches the list when it opens and caches it in `%LOCALAPPDATA%\AgentSessions\models.json`; each run passes the exact id of the newest model in the chosen family, so what's shown is what runs.

## 13. Budget, Inspector and Hierarchy details (checked 2026-12-09)

| Item | Result |
|---|---|
| Remaining credit | ⚠️ No endpoint returns a Claude Console organization's credit balance or spend limit to a normal API key. The Usage and Cost Admin API (`/v1/organizations/cost_report`) needs an Admin key; the Spend Limits API is Claude Enterprise only (https://platform.claude.com/docs/en/manage-claude/usage-cost-api, https://platform.claude.com/docs/en/manage-claude/spend-limits-api). The budget bar is therefore an estimate: recorded answer costs on this computer since the renewal day, against the monthly budget entered in Project Settings. |
| Inspector header | Checked 2026-12-17 on 6000.6.0f1. Unity draws the buttons at the right of a header from the internal list `EditorGUIUtility.s_EditorHeaderItemsMethods` (made when the first header is drawn). Each item gets a slot and says whether it used it; if so, the next one moves left. The Claude button is added to the end of that list, because other tools add to it too and some only use their slot in Play mode (vInspector's Save). Checked with vInspector in Edit and Play mode: nothing overlaps and each button gets its own click. If these internals change, the button stops (logged) and the "Ask Unity Agent About This" component menu item still works. |
| Hierarchy icons | 6000.6 uses the new UI Toolkit Hierarchy (`Unity.Hierarchy.Editor.HierarchyWindow`). With component icons on (internal `GameObjectIconUtility.ShouldShowComponentIcons`), a row shows the icon of the first component after Transform (Transform when there is none); custom icons and prefab instance roots take priority. |
| TreeView drag and drop | `reorderable`, `canStartDrag`, `setupDragAndDrop`, `dragAndDropUpdate`, `handleDrop` (events on `BaseVerticalCollectionView`, not in the XML docs). |

## 14. MCP servers and command rules (checked 2026-12-09, Claude Code 2.1.332)

- Without flags, `claude -p` loads every MCP server it can find: the project's `.mcp.json` (a server that isn't running shows as `failed`), plugin servers, and claude.ai connectors. `--strict-mcp-config` with no `--mcp-config` loads none.
- MCP tools are allowed per server with `mcp__<server>` (unanchored `mcp__*` allow rules are ignored).
- `PowerShell(unity *)` allows a single command whose quoted argument spans several lines, but refuses a script that first assigns the code to a variable (`$code = @'…'@`), because each statement is checked separately. A real run that wrapped `unity command script eval` this way was refused; with the rule stated in every message, the model passes the code inline and the command runs.
- A session's system prompt is recorded on its first message and reused on resume, so rules that must reach existing sessions go in the per-message header.

## 15. Git for Windows (checked 2026-12-09)

- Unity's Package Manager runs the Git installed on the computer to clone git-URL packages (`upm.log`: "Cloning git package: Repository: 'https://github.com/…'"); Unity 6.6 ships no `git.exe`. Unity's manual: "make sure you installed the Git client (minimum version 2.14.0) on your computer and that you have added the Git executable path to the PATH system environment variable."
- Latest release from `https://api.github.com/repos/git-for-windows/git/releases/latest`; the installers are `Git-<version>-64-bit.exe` and `Git-<version>-arm64.exe`. The installer and the installed `git.exe` are signed `CN=Johannes Schindelin, O=Johannes Schindelin, L=Bruehl, C=DE`.
- The installer (`installer/install.iss` in git-for-windows/build-extra) has `PrivilegesRequired=none`. Run without admin rights it writes PATH and its registry keys under HKCU, so `/VERYSILENT /NORESTART /NOCANCEL /SP- /SUPPRESSMSGBOXES /o:PathOption=Cmd "/DIR=%LOCALAPPDATA%\Programs\Git"` installs it for the current user without a UAC prompt.
- Not yet run end to end on a machine without Git (this machine already has it); the download, release parsing and signature check were tested.

## 16. When the API can't be reached (checked 2026-12-15, Claude Code 2.1.332)

Measured by running `claude -p` through a local proxy that either never answered or dropped every connection.

| Item | Result |
|---|---|
| Start-up | Claude Code prints nothing for about 30 s when the API doesn't answer (17 s when connections are dropped); normally it takes 1 to 5 s. No setting was found for this. |
| No answer, defaults | Seen on a user's machine with 2.1.340: the first `api_retry` comes about 4 minutes after the request, with `no_response: { waited_ms: 185000, retry_wait_ms: 599000 }`. There is one retry, so it takes about 14 minutes to fail. |
| No answer, `API_TIMEOUT_MS=60000` | Both waits become 59 s. It fails about 2 minutes after the request. |
| Connection dropped | `api_retry` with `error_status: null` and no `no_response`. The wait doubles from 0.6 s up to about 40 s. All 10 default retries take over 3 minutes; `CLAUDE_CODE_MAX_RETRIES=7` takes about 70 s. |
| The failure itself | An `assistant` event with `error: "server_error"`, then a `result` with `subtype: "success"` and `is_error: true`. The text varies ("No response from API…", "Connection dropped (ECONNRESET)…"), so the last `api_retry` is used to recognise it. |

## 17. Git in Do it mode (checked 2026-12-23, Claude Code 2.1.352, Git 2.56.0, Unity 6000.6.11f1)

Checked by running `claude -p` with this package's own flags and prompts in throwaway repositories with a diverged branch.

| Item | Result |
|---|---|
| Read-only git | `git status`, `log`, `diff`, `ls-files`, `stash list` and `branch --show-current` run under `dontAsk` with no allow rule, in both modes. |
| Exact rules | `Bash(git push)` and `Bash(git push origin HEAD)` allow just those commands (also with `2>&1`); `git push origin main` and `git push --force origin HEAD` are refused. `Bash(git add -- *)` allows quoted paths and refuses `git add -A`. |
| Resumed sessions | A session whose recorded system prompt says never to push follows the git rule in the message header instead. |
| UnityYAMLMerge | `merge -h -p --fallback none BASE REMOTE LOCAL MERGED` merges different properties of the same object, where git reports a conflict. When both sides changed one property it exits 1, names the property and leaves git's markers in the file. |
| "Left" and "Right" | Left is the incoming side. The assistant once read it as the user's and offered each side's value as the other's, so the merge command renames them to "Incoming" and "User". |
| Settings for one run | `GIT_CONFIG_COUNT`, `GIT_CONFIG_KEY_n` and `GIT_CONFIG_VALUE_n` set the merge tool for the run without touching anyone's git configuration. |
| Not checked | Signing in to GitHub from a run on a computer with no saved git sign-in. |
