# Session store format (v1)

The session history is kept outside any project, per Windows user, so every host tool shows
the same history: Unity today, and other add-ins later (for example Blender). It is plain
JSON, so any language can read and write it.

```
%LOCALAPPDATA%\AgentSessions\
  settings.json                                   user preferences shared by all tools
  projects\
    <projectId>\
      project.json                                the project and its folder tree
      sessions\
        <sessionId>\
          session.json                            the session: settings + full history
          active-run.json                         only while an answer is running
          runs\<runId>\                           raw agent input/output per question (last 10 kept)
            prompt.txt  system-prompt.md  settings.json  out.jsonl  err.log
```

Deleting a session moves its `<sessionId>` folder to the Windows Recycle Bin. Restoring it from
the Recycle Bin brings it back; if its folder no longer exists it shows at the project's top level.

## Rules for writers

- **Write atomically**: write `name.json.tmp`, then replace `name.json`. Readers may poll.
- **One writer per session**: the host that started a run owns that session until
  `active-run.json` is gone. Other hosts treat it as read-only meanwhile.
- **Keep unknown fields**: read-modify-write must preserve fields you don't understand.
- Times are ISO 8601 UTC (`2026-12-09T11:52:03.1234567Z`). Ids are opaque strings.
- `schema` is `1`. A reader should skip files with a higher major schema it doesn't know.

## `projects\<projectId>\project.json`

`projectId` is `<tool>-<name>-<8 hex>`, where the hex is the start of the SHA-1 of the lower-case
full path. For example: `unity-MyGame-1a2b3c4d`.

| Field | Meaning |
|---|---|
| `schema` | `1` |
| `id` | the folder name |
| `tool` | host tool: `unity`, later `blender`, ... |
| `name`, `path` | display name and full path of the project |
| `toolVersion` | e.g. the Unity version |
| `createdAt`, `lastActivityAt` | projects are listed by `lastActivityAt` (or their newest session) |
| `folders[]` | `{ id, name, parentId, createdAt }`. `parentId` is empty at the top level; folders nest. |

## `sessions\<sessionId>\session.json`

| Field | Meaning |
|---|---|
| `schema`, `id`, `projectId` | |
| `title` | shown in the tree (defaults to the first question) |
| `folderId` | empty for the project's top level |
| `hidden` | hidden from the tree unless "Show Hidden Sessions" is on |
| `createdAt`, `updatedAt` | sessions are listed newest `updatedAt` first |
| `mode`, `model`, `effort` | used for the **next** message: `mode` is `ask` or `doit`; `model` is an alias or full name (empty means the default); `effort` is `low`, `medium`, `high`, `xhigh`, `max` or empty |
| `agent`, `agentSessionId` | `claude-code` and its session id (resumed with `claude --resume <id>`) |
| `state` | `idle`, `running`, `waiting` (the last reply asked a question or offered a Do it action), `error`, `interrupted` |
| `items[]` | the history, in order (below) |

### Items

Every item has `id`, `kind`, `time`, `turnId` and `text`. A turn is a `user` item plus every item
whose `turnId` is that user item's `id`.

| `kind` | Meaning and extra fields |
|---|---|
| `user` | A question. `mode`, `model`, `effort`: what it ran with. `context`: the editor context text sent with it (empty when nothing was selected). `contextRefs[]`: `{ kind: asset\|object\|component, path, label }`. `stats`: `{ inputTokens, cacheReadTokens, cacheCreationTokens, outputTokens, apiMs, durationMs, costUsd, agentTurns }` (`-1` when unknown). `outcome`: `running`, `complete`, `stopped`, `error`, `interrupted`. |
| `assistant` | Reply text as Markdown. `messageId`: the agent's message id. |
| `activity` | A plain-language progress line ("Looking through project files…"). |
| `error` | A plain-language error. `details`: technical text for "Copy details". `action`: `key-setup`, `sign-in`, `try-again`, `blocked` or empty. |
| `notice` | A short note ("Stopped."). |
| `setting` | Mode/model/effort changed from here on. `mode`, `model`, `effort`: the new values. |

### Links in assistant Markdown

Replies link to things in the host with these addresses (spaces as `%20`):

| Address | Meaning |
|---|---|
| `unity://asset/<Assets/...path>` | an asset |
| `unity://object/<Scene/Parent/Child>` | a scene object |
| `unity://component/<Scene/Parent/Child>#<Type>` | a component on an object |
| `doit:` or `doit:<encoded instruction>` | a Do it action; with an empty address the link label is the instruction |

Another host would use its own scheme (for example `blender://object/...`) and ignore schemes it
doesn't understand, showing the label as plain text.

## `settings.json`

| Field | Meaning |
|---|---|
| `defaultModel`, `defaultEffort` | for new sessions |
| `showStats` | show time and token figures under questions and replies |
| `colors` | `questionAsk`, `replyAsk`, `questionDoIt`, `replyDoIt` as `#RRGGBBAA` |
