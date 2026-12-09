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
"com.arlorean.unity-agent": "https://github.com/Arlorean/Unity.Agent.git#v0.1.0"
```

Then, once per project, run **Tools > Unity Agent > Project Setup** and commit what it creates. See **[Documentation~/OWNER-GUIDE.md](Documentation~/OWNER-GUIDE.md)** for the full setup, key distribution and releasing.

## Using it

- **Open**: Tools > Unity Agent > Open, or the main toolbar button. Unity hides custom toolbar buttons until you turn them on: right-click the main toolbar and tick **Unity Agent/Open Assistant**.
- **First use**: paste the AI key, or import the `.aikey` file you were sent and type its passphrase.
- **Ask**: type a question and press Enter (Shift+Enter for a new line). Select things in the Editor first if your question is about "this".
- **Do it**: lets the assistant change files. Undo with Ctrl+Z, or ask the owner to revert in git.
- **Stop** ends the current answer. **New conversation** starts fresh.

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
