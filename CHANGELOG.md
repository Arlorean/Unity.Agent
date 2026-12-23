# Changelog

All notable changes to this package are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the package uses
[Semantic Versioning](https://semver.org/).

## [0.3.0] - 2026-12-23

### Added
- Do it mode can use git when you ask it to, for example "merge, commit, push" after a push was refused because
  someone else had pushed first. It fetches, merges, settles the conflicts, checks that the project compiles,
  commits and pushes. This also works in sessions started with an earlier version.
  - Conflicts in scenes, prefabs and other Unity files are merged with the Editor's own merge tool (UnityYAMLMerge).
    Nobody's git configuration is changed.
  - It asks which to keep when both sides changed the same thing, and asks you to save first when an open scene or
    prefab has unsaved changes.
  - Force pushes, pushes to another branch and amended commits stay blocked.
- In Ask mode it can look at git, and offers a merge or a push as a Do it button.

### Changed
- The `.claude/settings.json` created in new projects no longer blocks every `git push`, only forced ones. A project
  that already has the file keeps it: remove its two `git push *` lines to allow pushing (see the owner guide).

## [0.2.10] - 2026-12-17

### Fixed
- The Claude button in a component's header no longer overlaps buttons that other tools put there, such as
  vInspector's Save button, which only appears in Play mode. It is now one of Unity's own header items, so it
  moves along to the next free place.

## [0.2.9] - 2026-12-15

### Added
- While an answer is on its way the chat says what is happening and for how long ("Starting…", "Waiting for
  Claude… 12s", "Thinking…", "Writing…", "Working…") instead of always "Thinking…". If Claude can't be reached it
  says so and shows that it is trying again.
- A **Try again** button when Claude couldn't be reached or was too busy. It sends the question again with the same
  context.

### Changed
- A question that can't reach Claude gives up with a clear message after about two minutes. Before, it could sit on
  "Thinking…" for nearly 15. To wait longer (for example behind a proxy that holds replies back), set the
  `API_TIMEOUT_MS` or `CLAUDE_CODE_MAX_RETRIES` environment variable on the computer.
- The log says why each API retry happened: no reply, couldn't connect, or the HTTP status.

## [0.2.8] - 2026-12-14

### Fixed
- A "Do it" button in a reply no longer spills past its edge when the window is narrow. Its text is cut short
  with "…", so the ⚡ and the start of the action still show, and the tooltip gives the full text.

## [0.2.7] - 2026-12-11

### Fixed
- The chat no longer gets stuck on "Thinking…" after Unity moves its window to another panel (for example when
  it is docked or maximized). The answer had arrived, but the chat had stopped listening for changes, so it only
  appeared when the next question was sent, and Stop did nothing because the run had already finished.

## [0.2.6] - 2026-12-09

### Fixed
- Links show the pointer (hand) cursor instead of the text cursor: links in replies (now that reply text is
  selectable) and the path and web links in the settings pages.
- The GitHub link's underline in Preferences stops at the end of the link.

### Changed
- The settings file location is shown as `%LOCALAPPDATA%\AgentSessions\settings.json` (the full path is in the
  tooltip, and still opens and copies).
- README: a screenshot of Preferences > Unity Agent.

## [0.2.5] - 2026-12-09

### Changed
- Preferences > Unity Agent: where the settings are saved is now in a new About section at the bottom, with the
  installed package version and a link to the GitHub repository (click opens it, right-click copies it).

## [0.2.4] - 2026-12-09

### Added
- Setup now checks that Git is installed (Unity's Package Manager needs it for git-URL packages). If it isn't,
  the latest Git for Windows is downloaded from GitHub, its signature is checked (Johannes Schindelin), and it is
  installed silently for the current user into %LOCALAPPDATA%\Programs\Git with no admin prompt, and added to the
  user PATH. `UNITY_AGENT_DETECT_ONLY=1` turns this off like the other installs.

## [0.2.3] - 2026-12-09

### Fixed
- Objects named in a reply without a link (for example a plain list of names from a scene query) now become links
  with Hierarchy-icon buttons, when the name matches exactly one object in the open scenes. This also applies to
  earlier replies. Names used by more than one object are left as text.
- Every message now also asks the assistant to link what it mentions, and to return hierarchy paths from scene
  queries so it can.

## [0.2.2] - 2026-12-09

### Fixed
- Questions about the live scene could fail with "commands are being blocked": the assistant wrapped Unity CLI
  calls in PowerShell variables, which the permission rules refuse. It is now told (in every message, so existing
  sessions get it too) to run each Unity CLI call as one `unity …` command with C# passed inline.

### Added
- Preferences > Unity Agent > Use MCP servers (off by default). Off: runs ignore all MCP servers
  (`--strict-mcp-config`), so a server that isn't running can't get in the way. On: the tools of the servers in the
  project's `.mcp.json` are allowed.
- When commands are refused, the reply says so, with the exact commands under Copy details.
- Selectable question and reply text, a Copy button on each question and reply (on hover), and Copy Session in the
  session list's and the session title's right-click menus.

## [0.2.1] - 2026-12-09

### Changed
- Project setup is automatic: the Unity Pipeline package (`com.unity.pipeline`) is now a package dependency,
  and on first load `CLAUDE.md` (generated from the project) and `.claude/settings.json` are created when
  missing. Existing files are never changed.
  The Project Setup window and the "Project not set up" message are gone.
- The toolbar button is turned on once per project (it didn't appear in a second project) and sits in the
  right-hand group of tools.
- The session list starts hidden in every new project; shown/hidden is remembered per project.

## [0.2.0] - 2026-12-09

### Added
- Session history for every project, shared per Windows user in `%LOCALAPPDATA%\AgentSessions`
  in a tool-neutral format (see `Documentation~/SESSION-STORE.md`), shown as a tree of projects,
  nested folders and sessions, newest first.
- Several sessions can run at once. Sessions continue after script reloads, Editor restarts and
  reboots (`claude --resume`). The tree shows which are running and which are waiting for you.
- Hide and unhide sessions; delete sessions and folders to the Windows Recycle Bin.
- Search as you type across a project or all projects, with match highlighting and Previous/Next
  across sessions; optional AI search that matches meaning and misspellings.
- Mode (Ask / Do it), model and effort per session, changeable at any point (applies from then on).
- Time, token and cost figures under each question and reply (can be turned off).
- Preferences > Unity Agent: default model and effort for new sessions, block colours, figures on/off.
- Replies render Markdown, including tables. Links to assets, scene objects and components select
  them; hovering highlights them in the Project/Hierarchy windows and Scene view. Do it actions
  appear as distinct orange buttons.
- The current selection is sent only when something is selected, and shown under the question.
- Claude icon for the window, and an icon-only main toolbar button.

- Project chooser (by Player Settings Product Name, with the path as tooltip); inline rename (F2 or click a selected row); new folders start in rename.
- Prompt area is resizable; Ctrl+Enter adds a new line; Ask/Do it, model and effort sit just above it, showing the actual model and effort with * for the default.
- Do it actions and deletions confirm with a small menu at the click point instead of a dialog.
- The toolbar button is turned on automatically the first time.
- The old single conversation (0.1) is imported as a session.
- Context items under the prompt: the selection (one button) and anything dragged into the window, sent as references with script paths for components; click ✕ to remove.
- Model and effort names, versions, limits and supported effort levels come from the Models API (cached for offline use).
- Question and reply blocks have different colours (background and bar).
- The session tree keeps folders open or closed across refreshes and reloads.
- Collapsible session list (starts hidden; state remembered across Unity runs); + button for new sessions beside the title.
- Drag sessions between folders within a project.
- Estimated AI budget bar under the session list (owner sets the monthly budget and renewal day in Project Settings).
- Claude button in the Inspector header of project scripts without a help link, and "Ask Unity Agent About This" in the component menu, to attach the component to the next message.
- Context and reply buttons show the Project/Hierarchy icon of each item (Hierarchy icons follow Unity 6.3+'s component-icon rule).
- "Saved in" paths in settings are links (click to open, right-click to copy).
- Model menu ordered Fable, Opus, Sonnet, Haiku.

### Changed
- "Conversation" is now "session" throughout.
- All windows and settings pages use UI Toolkit (dropdown items have tooltips).
- New sessions always use an explicit model and effort (defaults: opus, high). Cost display is a separate setting, off by default. The project-level model override is gone (each person sets a default).

## [0.1.0] - 2026-12-09

### Added
- Assistant window (Tools > Unity Agent > Open, and a main toolbar button) that
  answers questions about the open project using Claude Code.
- Ask and Do it modes. Ask can look and select; Do it can also change files.
- Automatic background setup of Claude Code, the Unity CLI and the Unity plugin
  for Claude Code, with Authenticode signature checks.
- API key storage in Windows Credential Manager, paste or encrypted `.aikey`
  import, and key validation without spending tokens.
- Owner tools: Project Setup, Create Encrypted Key File, Diagnostics, and a
  Project Settings page.
