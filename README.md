# Unity Agent

An in-Editor AI assistant for **Unity 6.6 on Windows**, powered by **Claude Code**. Teammates click a toolbar button and ask questions in plain language:

- "Select the wall material"
- "How do I wire up the Activatable field for this prefab?"
- "Have I added too many lights to my scene?"
- "Why is this not being lit?"
- "How many doors are there in the level?"

The assistant looks at the project files and the live Editor (through the Unity CLI and Unity's plugin for Claude Code), answers briefly, and selects the things it mentions. In **Ask** mode (the default) it only looks; in **Do it** mode it can also change files.

Everything it needs (Claude Code, the Unity CLI, the Unity plugin) installs and updates itself in the background, the way Package Manager resolves `manifest.json`.

## Requirements

- Windows 10 1809+ / Windows 11, Unity **6000.6** or newer.
- **Git for Windows** on every machine (Unity's Package Manager needs it to fetch git packages).
- A Claude Console (API) key from the studio's account. See the owner guide.

## Install

Add to `Packages/manifest.json`:

```json
"com.arlorean.unity-agent": "https://github.com/Arlorean/Unity.Agent.git#v0.2.0"
```

Then, once per project, run **Tools > Unity Agent > Project Setup** and commit what it creates. See **[Documentation~/OWNER-GUIDE.md](Documentation~/OWNER-GUIDE.md)** for the full setup, key distribution and releasing.

## Using it

- **Open**: Tools > Unity Agent > Open, or the Claude button on the main toolbar (the package turns it on the first time; right-click the toolbar to hide or show it).
- **First use**: paste the AI key, or import the `.aikey` file you were sent and type its passphrase.
- **Sessions**: the project chooser at the top left shows this project (by its Player Settings Product Name; hover for its path), another project, or **All projects**. Below it, sessions are listed newest first, in folders you can create. The window opens with just the chat; the ⇤ / ⇥ button left of the session title hides or shows the session list, and Unity remembers your choice. The **+** button at the top right starts a new session in the selected folder. Drag sessions onto a folder to move them (within a project). The bar at the bottom of the list estimates how much of the monthly AI budget is left (hover for when it renews; the owner sets the budget in Project Settings). Rename a session or folder with F2, or by clicking it again when it's already selected. Right-click to move, hide/unhide, show hidden, or delete (sessions go to the Recycle Bin, so you can restore them). A spinning mark means a session is working; an orange dot means it's waiting for you. Several sessions can work at once, and they carry on after Unity or Windows restarts.
- **Ask**: type a question and press Enter (Shift+Enter or Ctrl+Enter for a new line). Drag the line above the prompt to make it bigger. Context items show as buttons under the prompt: your current selection (one button, however many things are selected) and anything you drag into the window from the Hierarchy, Project window or Inspector. They're sent as references, not instructions, so you can select an object and ask "how does this work?" (scripts on it are included). Click a button's ✕ to leave it out. Your own scripts (not packages, no help link) also get a small Claude button in the Inspector, where the help (?) icon would be, which adds that component to the next message; the component's ⋮ menu has "Ask Unity Agent About This" too.
- **Do it**: lets the assistant change files. Switch at any time with the toggle above the prompt; replies in Ask mode offer changes as orange **Do it** buttons, which ask you to **Confirm Do it** in a small menu (click away or press Esc to cancel). Undo with Ctrl+Z, or ask the owner to revert in git.
- **Model and effort**: pick them above the prompt; a change applies from the next message on. Names and versions come from Anthropic's model list; the menus mark your default with "(default)". Defaults for new sessions are in **Preferences > Unity Agent**, along with the block colours, whether time and token figures are shown, and whether cost is shown (off by default).
- **Links**: names in replies link to assets, objects and components. Hover to highlight, click to select.
- **Search**: type in the box above the tree to filter sessions as you type and step through matches with Previous/Next (or Enter / Shift+Enter). Turn on **AI** and press Enter to search by meaning (uses a little AI credit). Search covers the project picked in the chooser, or all projects.
- **Stop** ends the current answer.

Session history is stored per Windows user in `%LOCALAPPDATA%\AgentSessions`, in a tool-neutral format described in [Documentation~/SESSION-STORE.md](Documentation~/SESSION-STORE.md).

## Menu

| Menu | Who | What |
|---|---|---|
| Tools > Unity Agent > Open | everyone | The assistant window |
| Tools > Unity Agent > Project Setup | owner | One-time project setup |
| Tools > Unity Agent > Create Encrypted Key File | owner | Make an `.aikey` to send the key safely |
| Tools > Unity Agent > Diagnostics | owner | Status, versions, logs, re-run setup, remove key |
| Project Settings > Unity Agent | owner | Model, max turns, Do it mode on/off, cost display |

## Security

- The API key is stored only in **Windows Credential Manager**. It never goes into project files, `EditorPrefs`, `SessionState`, logs, process command lines or user environment variables; it is passed to the Claude Code process through that process's environment only.
- Claude Code and the Unity CLI must carry valid Authenticode signatures from Anthropic, PBC and Unity Technologies respectively.
- Permissions are passed explicitly on every run with `--permission-mode dontAsk`: anything not pre-approved is denied. Ask mode can't edit or write files; neither mode can run arbitrary shell commands (only `unity …`). `--dangerously-skip-permissions` is never used.

## Development

- `Documentation~/VERIFIED.md`: every external fact the package relies on, with sources and the date checked.
- `Documentation~/MANUAL-TEST-CHECKLIST.md`: the clean-machine test pass.
- Tests: add `"testables": ["com.arlorean.unity-agent"]` to a project's manifest and run the EditMode tests.
