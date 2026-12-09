# Manual test checklist

Run on a **clean Windows VM or spare laptop** with only **Unity 6.6** and **Git for Windows** installed. Use a test project that has the package in its manifest and has had Project Setup run and committed.

Record the date, machine, Windows version, Unity version, and the versions of Claude Code and the Unity CLI that got installed (Tools > Unity Agent > Diagnostics > Run checks).

| # | Test | Expected | Result / notes |
|---|---|---|---|
| 1 | Pull the project and open it in Unity. | The package installs; **no errors or warnings** in the Console on load. | |
| 2 | Wait ~2 minutes; open Tools > Unity Agent > Diagnostics. | Claude Code, the Unity CLI and the Unity plugin install **silently in the background**: no console windows or pop-ups. Antivirus doesn't quarantine anything. **Note which antivirus was running and what it did.** | |
| 3 | In Diagnostics, check the "unity-auth" step (or run `unity auth status`). | **Does it show signed in through the Unity Hub?** If not, record that the one-time "Sign in to Unity" step is needed on fresh machines. | |
| 4 | Ask any question. Then open `Library/AIAssistant/runs/<latest>/err.log` and `out.jsonl`. | The run doesn't stall. **Did a `-p` run ask to approve `ANTHROPIC_API_KEY`, or show a workspace-trust prompt?** (Expected: no; `init.apiKeySource` is `ANTHROPIC_API_KEY`.) If yes, switch to the `apiKeyHelper` approach (a helper that reads the Credential Manager entry) and re-test. | |
| 5 | First click on the toolbar button (after ticking it in the toolbar's right-click menu) or Tools > Unity Agent > Open. | Key setup appears. **Paste** works. Remove the key (Diagnostics), then **import an `.aikey`** file: works. A **wrong passphrase** gives a friendly message, not an error dialog. | |
| 6 | Ask each example question: "Select the wall material" · "How do I wire up the Activatable field for this prefab?" (with the prefab selected) · "Have I added too many lights to my scene?" · "Why is this not being lit?" (with an object selected) · "How many doors are there in the level?" | Each gets a short, plain-language answer with grey activity lines. **"Select the wall material" actually selects it** in the Editor (Project window highlights it). "Show …" buttons under answers select the right asset or object. | |
| 7 | Switch to **Do it**. Ask for a small change to a C# script (for example "add a comment to the top of Activatable.cs"). | The window turns orange-accented with the undo reminder. Unity recompiles (domain reload) **mid-answer**; afterwards **the answer keeps streaming and finishes**. | |
| 8 | Ask a long question and press **Stop** while it's answering. | The answer stops within a couple of seconds and shows "Stopped." No `claude.exe` left running in Task Manager. | |
| 9 | Restart Unity. Open the window. Then press **New conversation**. | After restart the conversation is still there. New conversation clears it and switches back to **Ask**. | |
| 10 | Revoke the key in the Console. Ask a question. Then import a new key. | Friendly "The AI key isn't working any more… ask Adam" with **Set up the key**; importing a new key fixes it. | |
| 11 | Search the project folder, `Library/` and the logs for `sk-ant-` (e.g. `findstr /s /m "sk-ant-" *` in the project root). | **No matches** (logs show `sk-ant-[REDACTED]` at most, and only if something echoed a key). Also check: not in `EditorPrefs` (registry `HKCU\Software\Unity Technologies\Unity Editor 5.x`), not in user environment variables. | |
| 12 | Settings: turn off **Offer "Do it" mode** in Project Settings > Unity Agent. | The mode toggle disappears; questions run in Ask mode. | |
| 13 | Out of credit (optional: set a tiny spend limit on a test workspace). | "The AI budget for this month has run out. Please tell Adam." | |
