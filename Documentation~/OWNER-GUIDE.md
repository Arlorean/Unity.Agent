# Unity Agent: owner guide

This is for the person who looks after the tool (the "owner"). Teammates only ever see the assistant window.

## 1. Set up the Claude account (once per studio)

1. Sign in to the **Claude Console** (https://platform.claude.com) with the **company** account. Don't use a personal Claude subscription: the tool uses an API key, and the bill and data controls should belong to the studio.
2. Create a **workspace** just for this tool, for example "Unity Agent".
3. In that workspace, set a **monthly spend limit** you're comfortable with. When it's reached, the assistant tells the user "The AI budget for this month has run out. Please tell Adam."
4. Create an **API key in that workspace**. Copy it once; you'll enter it on each machine (step 5) or put it in a key file.

## 2. Make the package repo reachable

- Unity's Package Manager fetches git packages with the **git command line**, so **every machine needs Git for Windows installed** (https://git-scm.com/download/win). Claude Code itself doesn't need git.
- The package contains **no secrets**, so a **public** GitHub repo is the simplest option.
- A private repo works only if every machine's git can already authenticate to GitHub (for example through Git Credential Manager). Test this on a teammate's machine before relying on it.

## 3. Add the package to a project

In the project's `Packages/manifest.json`, add to `dependencies`:

```json
"com.arlorean.unity-agent": "https://github.com/Arlorean/Unity.Agent.git#v0.3.0"
```

Always **pin to a tag** (`#v0.3.0`). Without a tag, everyone gets whatever is on the default branch when their Unity resolves packages.

## 4. Project setup is automatic

Adding the package is all there is to do. Package Manager installs the **Unity Pipeline** package with it (a dependency; it lets the assistant work with the live Editor through the Unity CLI). The first time Unity loads it in a project, it quietly:

- creates **`CLAUDE.md`** describing the project (Unity version, render pipeline, build target, scenes, top-level folders, how to answer), unless the project already has one;
- creates **`.claude/settings.json`** (Unity plugin and safety rules for anyone who also uses Claude Code in the project), unless the project already has one.

An existing `CLAUDE.md` or `.claude/settings.json` is never changed, replaced or removed. If something can't be done (for example offline), it's retried the next time Unity starts; **Tools > Unity Agent > Diagnostics** lists what happened.

Afterwards, **commit** `CLAUDE.md`, `.claude/settings.json`, `Packages/manifest.json` and `Packages/packages-lock.json`, so teammates get the same. Adding to `CLAUDE.md` (how your key components are wired, naming rules, lighting budget, things never to change) makes answers more specific to your game.

Optional: **Edit > Project Settings > Unity Agent** sets the maximum steps per question, whether **Do it** mode is offered at all, and the monthly AI budget for the budget bar. Commit `ProjectSettings/UnityAgent.json`.

### Git in Do it mode

In **Do it** mode people can ask the assistant to merge, commit and push. It uses the git sign-in already on their computer; if there is none, Git for Windows opens its sign-in window. It can't force a push, push to another branch, amend a commit or reset.

- **Projects set up before 0.3.0:** the `.claude/settings.json` the package created blocks every push. Remove `Bash(git push *)` and `PowerShell(git push *)` from its `deny` list, or pushing stays blocked.
- **Your rules in `CLAUDE.md` still apply.** If it says, for example, never to commit scenes, the assistant follows that in a merge too. Say there what should happen when a merge has a conflict in one.
- To turn this off, turn off **Do it** mode, or add `Bash(git push *)` and `PowerShell(git push *)` to the project's `deny` list to block only pushing.

Note: Claude Code ignores a project's own `.claude/settings.json` *allow* rules in headless runs, so the package passes its permissions on the command line itself.

## 5. Per-machine first run

On each teammate's machine (you can do this for them):

1. Pull the project and open it in Unity. Claude Code, the Unity CLI and Unity's plugin for Claude Code install themselves silently in the background, and so does Git for Windows if it's missing (per user, no admin prompt). Nothing pops up.
2. The Claude button appears in the right-hand group of the main toolbar the first time the package loads in a project (Unity hides custom toolbar buttons by default, so the package turns it on once per project). To hide or show it later, right-click the main toolbar and tick **Unity Agent/Open Assistant**. The menu item **Tools > Unity Agent > Open** always works too.
3. Open the assistant. The first time it asks for the AI key:
   - **Paste key**: paste it into the masked field and press **Save key**, or
   - **Import key file…**: choose the `.aikey` file and type the passphrase.
   The key is checked with Anthropic (no tokens used) and stored in **Windows Credential Manager** for that Windows user. It is never written to the project, Unity's preferences or logs.
4. If the window shows **Sign in to Unity (one time)**, press it and finish signing in in the browser. Until then, the assistant can still answer from files but can't look at the live Editor.

### Sending the key with a key file

1. **Tools > Unity Agent > Create Encrypted Key File**: enter the key (or tick "Use the key already saved on this computer"), choose a passphrase of at least 12 characters, and save the file **outside** the project folder.
2. Send the `.aikey` file over Slack. Tell them the **passphrase by phone or in person**, never in the same channel.
3. After they've imported it, **delete the Slack message**.

## 6. Rotating the key

1. In the Console, **revoke** the old key. The assistant will start saying the key isn't working and offer "Set up the key".
2. Create a new key in the same workspace.
3. Send a new `.aikey` (or paste the key on each machine). To remove a key from a machine manually: **Tools > Unity Agent > Diagnostics > Remove stored key**.

## 7. Releasing a new version

1. Bump `version` in `package.json` (for example `0.1.1`).
2. Add an entry to `CHANGELOG.md`.
3. Commit, then tag and push:
   ```
   git tag v0.1.1
   git push origin main --tags
   ```
4. Update each project's manifest to `#v0.1.1` and commit.

## 8. Managed antivirus / IT

If your machines have managed security software, ask IT to allow:

- The Unity Editor process starting **hidden PowerShell** (`powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden`) to run the official installers from **`https://claude.ai/install.ps1`** and **`https://unity.com/install.ps1`**.
- `%USERPROFILE%\.local\bin\claude.exe` (signed "Anthropic, PBC"), which updates itself in the background.
- `%LOCALAPPDATA%\Unity\bin\unity.exe` or `%LOCALAPPDATA%\UnityAgent\unity-cli\bin\unity.exe` (signed "Unity Technologies SF").
- Outbound HTTPS to `api.anthropic.com`, `claude.ai`, `unity.com`, `public-cdn.cloud.unity3d.com` and `github.com`.

The package checks each binary's Authenticode signature and refuses to use one that isn't validly signed by the expected publisher.

If IT installs and updates the tools itself, set the user or machine environment variable **`UNITY_AGENT_DETECT_ONLY=1`**: the package then only looks for Git, Claude Code, the Unity CLI and the Unity plugin, and never installs or updates anything. The Unity plugin is accepted from any source (for example one your organization syncs from claude.ai).

## 9. When something goes wrong

- **Tools > Unity Agent > Diagnostics** shows every setup step, the paths in use, whether a key is stored (never the key itself), `claude doctor` and `unity doctor` output and the last 200 log lines. **Copy all** puts it on the clipboard. **Re-run setup** starts the background setup again.
- Teammates see "Please tell Adam" plus a **Copy details** button; ask them to paste those details to you.
- Logs: `<project>/Library/AIAssistant/logs/`. Anything that looks like an Anthropic key is redacted before logging.
- Session history: `%LOCALAPPDATA%\AgentSessions\projects\<project>\sessions\<session>\session.json`, with each question's raw agent output under `runs\` (the last 10 per session are kept). Right-click a session > **Show in Explorer** to jump there. The format is in `SESSION-STORE.md`.
- Deleted sessions are in the Windows Recycle Bin; restore the folder and it reappears in the tree.

## 10. Costs

- Each question costs what Claude uses for it; the figures under each reply show tokens and cost (turn them off in **Preferences > Unity Agent**).
- **AI search** sends a compact copy of the searched sessions to a small, fast model each time you press Enter with AI on. Plain search is free.
- Several sessions can run at once; each running session is its own Claude process and costs separately.
- The model and effort for new sessions are set per person in **Preferences > Unity Agent** (starting at opus and high). Cost figures are off by default; turn on **Show cost** there to see them.
