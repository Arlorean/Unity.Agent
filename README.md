# Unity Agent

**Install:** in Unity 6.6+, open **Window > Package Manager > + > Install package from git URL…** and paste:

```
https://github.com/Arlorean/Unity.Agent.git#v0.3.0
```

or add this line to `dependencies` in your project's `Packages/manifest.json`:

```json
"com.arlorean.unity-agent": "https://github.com/Arlorean/Unity.Agent.git#v0.3.0"
```

That's all: the project sets itself up. Open the assistant with the Claude button on the main toolbar, or **Tools > Unity Agent > Open**.

---

An AI assistant inside the Unity Editor, powered by [Claude Code](https://code.claude.com). Ask about your project in plain language: "Select the wall material", "Have I added too many lights?", or select an object and ask "How does this work?". It looks at your files and the live Editor, answers briefly, and links to the things it mentions so you can select them.

![The Unity Agent window](Documentation~/images/unity-agent-window.png)

## Requirements

- Windows 10 or 11, Unity **6000.6** or newer.
- [Git for Windows](https://git-scm.com/download/win) (Unity needs it to install git packages).
- A Claude Console API key (from your studio's account).

Claude Code, the Unity CLI and Unity's plugin for Claude Code are installed and kept up to date automatically in the background. If Git is missing it's installed too, silently and just for the current user. The first time you open the window it asks for the API key, which is stored in Windows Credential Manager.

## Using it

- **Ask** (the default) looks, explains and selects things; it never changes your project. **Do it** lets it make changes; undo with Ctrl+Z.
- In **Do it** mode you can also ask it to use git: "merge, commit, push" gets the latest changes, settles conflicts, checks that the project compiles and pushes. It merges scenes and prefabs with Unity's own merge tool, asks you when both sides changed the same thing, and never forces a push. Ctrl+Z doesn't undo a commit or a push.
- Your current selection, and anything you drag into the window, is sent along as context. Click a context button's ✕ to leave it out.
- Names in replies link to assets, objects and components: hover to highlight, click to select. Orange **Do it** buttons offer changes, with a confirmation.
- Sessions are kept per project, can be searched (plain or AI search), organised in folders, hidden, and continued after restarting Unity.
- Pick the model and effort above the prompt; set defaults, colours and figures in **Preferences > Unity Agent**.
- Select and copy any text, or hover a question or reply and press its Copy button. Right-click a session (in the list, or its title) to copy the whole session.
- The assistant works with the live Editor through the Unity CLI. To let it use a project's MCP servers (`.mcp.json`) as well, turn on **Use MCP servers** in Preferences (off by default).

## Preferences

**Edit > Preferences > Unity Agent** sets the default model and effort for new sessions, whether MCP servers are used, which figures appear under questions and replies, and the block colours. These settings apply to every project on the computer. The About section at the bottom shows where they're saved, the installed version, and a link back here.

![Preferences > Unity Agent](Documentation~/images/unity-agent-preferences.png)

## For the project owner

There's nothing to set up: the Unity Pipeline package comes along as a dependency, and on first load the package creates `CLAUDE.md` and `.claude/settings.json` if the project doesn't already have them (existing files are never changed). Commit those. See [the owner guide](Documentation~/OWNER-GUIDE.md) for the Claude account, key distribution and releases, and [the session store format](Documentation~/SESSION-STORE.md) for sharing history with other tools.

## License

[MIT](LICENSE.md) © Adam Davidson. Claude and the Claude logo are trademarks of Anthropic, PBC.
