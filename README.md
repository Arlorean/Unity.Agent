# Unity Agent

**Install:** in Unity 6.6+, open **Window > Package Manager > + > Install package from git URL…** and paste:

```
https://github.com/Arlorean/Unity.Agent.git#v0.2.0
```

or add this line to `dependencies` in your project's `Packages/manifest.json`:

```json
"com.arlorean.unity-agent": "https://github.com/Arlorean/Unity.Agent.git#v0.2.0"
```

Then open it with **Tools > Unity Agent > Open**, or the Claude button on the main toolbar.

---

An AI assistant inside the Unity Editor, powered by [Claude Code](https://code.claude.com). Ask about your project in plain language: "Select the wall material", "Have I added too many lights?", or select an object and ask "How does this work?". It looks at your files and the live Editor, answers briefly, and links to the things it mentions so you can select them.

![The Unity Agent window](Documentation~/images/unity-agent-window.png)

## Requirements

- Windows 10 or 11, Unity **6000.6** or newer.
- [Git for Windows](https://git-scm.com/download/win) (Unity needs it to install git packages).
- A Claude Console API key (from your studio's account).

Claude Code, the Unity CLI and Unity's plugin for Claude Code are installed and kept up to date automatically in the background. The first time you open the window it asks for the API key, which is stored in Windows Credential Manager.

## Using it

- **Ask** (the default) looks, explains and selects things; it never changes your project. **Do it** lets it make changes; undo with Ctrl+Z.
- Your current selection, and anything you drag into the window, is sent along as context. Click a context button's ✕ to leave it out.
- Names in replies link to assets, objects and components: hover to highlight, click to select. Orange **Do it** buttons offer changes, with a confirmation.
- Sessions are kept per project, can be searched (plain or AI search), organised in folders, hidden, and continued after restarting Unity.
- Pick the model and effort above the prompt; set defaults, colours and figures in **Preferences > Unity Agent**.

## For the project owner

Run **Tools > Unity Agent > Project Setup** once per project and commit what it creates. See [the owner guide](Documentation~/OWNER-GUIDE.md) for the Claude account, key distribution and releases, and [the session store format](Documentation~/SESSION-STORE.md) for sharing history with other tools.

## License

[MIT](LICENSE.md) © Adam Davidson. Claude and the Claude logo are trademarks of Anthropic, PBC.
