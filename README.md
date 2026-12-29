# Claudy

A desktop pet overlay that acts as the UI for a human-in-the-loop MCP tool. When Claude Code or Codex needs a decision, a choice among options, or free-text input — especially when you might not be reading the chat right now — it asks through an on-screen popup from Claudy instead of blocking silently.

## Components

- **`index.js`** — Node MCP server ([`@modelcontextprotocol/sdk`](https://www.npmjs.com/package/@modelcontextprotocol/sdk), stdio transport). Registers `ask_user(question, kind: yesno|choice|text, options?, placeholder?, timeoutSeconds?)` and `summon()`, plus a `summon` prompt that Claude Code lists as the slash command `/mcp__ask-user__summon`. Each server process gets its own session id, named pipe, and pet instance, so multiple concurrent sessions, Claude Code or Codex, each get their own independently-clickable Claudy instead of sharing one.
- **`PetOverlay/`** — the pet itself: a C# WPF app (net10.0-windows) that renders as a transparent, always-on-top desktop overlay and talks to `index.js` over a named pipe.
- **`prompt.ps1`** — a plain PowerShell/WPF toast-style popup, used only as a fallback if the pet can't be reached.

## How it works

1. The agent (Claude or Codex) calls the `ask_user` tool.
2. `index.js` connects to (or launches) `PetOverlay.exe` over a named pipe scoped to that session, and sends the question.
3. Claudy shows a prompt window, labelled with who is asking, and waits for you to answer, choose, or type.
4. The answer (or a timeout/dismiss result) is sent back over the pipe and returned to the agent.
5. If the pet can't be reached at all, `index.js` falls back to the plain PowerShell popup.

## Pet features

- Idle animation, 4-direction walking, cursor-follow, and spontaneous wandering.
- Toys: a ball with slingshot-style throw-and-catch physics, and a food treat — both placed by click after arming from the radial menu.
- Patting: rub the cursor back and forth over it and a gloved hand pats its head, petpet-meme style — it squashes with every pat and keeps going for as long as you keep rubbing.
- Crab rave: put on the crab from Clothing and pick Rave. Six small crabs scuttle in and dance with it for about 15 seconds, to an original beat. Picking it again, clicking the pet or a question from the agent stops it.
- Mood/expression bubbles, and social interactions with other running Claudy instances (hangs out, pranks, pokes).
- A Minecraft-style nameplate above/below the pet, renameable via the radial menu.
- A reskin system (`Assets/claudy/skins/<name>/`) for swapping the whole sprite set — first alternate skin is a cat.
- The name and skin you pick are remembered per project folder (`%APPDATA%\Claudy\prefs.json`), so the next session's pet comes back the same.
- Right-click radial menu: Follow, Toy, Prompt, Clothing, Rave (crab only), Pulse, Rename, Fence, Close.
- Summon: `/mcp__ask-user__summon` brings this session's pet on screen — the same pet its `ask_user` prompts go to. If none is running it appears in the middle of the screen; if one is, no second pet starts — it walks to the middle, faces you and says it's already here (or stays put and calls out if it's fenced in). In Codex, just ask it to summon Claudy.
- Fence: pick Fence and drag a box to pen the pet in; it walks inside and only wanders there. Too small to fit and it complains and refuses; it fits but is cramped and it sulks. Pick Fence again to take it down.
- A Pulse HUD radial item showing live Claude Code usage stats (Claude Code only, even on a Codex session's pet).

## Setup

Requires Node.js and the [.NET SDK](https://dotnet.microsoft.com/) (net10.0-windows) on Windows.

```
npm install
cd PetOverlay && dotnet build -c Release
```

Register the MCP server (user-scoped, so it's available in every repo on this machine):

```
claude mcp add ask-user -s user -- node "C:\path\to\Claudy\index.js"
```

### Codex and the ChatGPT desktop app

The Codex CLI, its IDE extension and the ChatGPT desktop app share one MCP setup in `~/.codex/config.toml`, so registering once covers all three:

```
codex mcp add ask-user -- node "C:\path\to\Claudy\index.js"
```

Then add a timeout to the section that creates. Codex gives up on a tool call after 5 minutes unless told otherwise, which is exactly how long `ask_user` waits for you by default (it can be asked to wait up to an hour):

```toml
[mcp_servers.ask-user]
tool_timeout_sec = 3700
```

ChatGPT on the web can't use it: it doesn't read the local Codex config, and Claudy runs on your own desktop.

Art is generated via the [PixelLab](https://pixellab.ai) API. If regenerating assets, put your token in a gitignored `.env` as `PIXELLAB_API_TOKEN`.

## Notes

- `PetOverlay.exe` holds a file lock while running — kill any running instances before rebuilding (`taskkill /IM PetOverlay.exe /F`).
- Editing `index.js` requires a full Claude Code or Codex restart before a live `ask_user` call picks up the change.
- The pet self-closes a few seconds after its parent Claude Code or Codex session exits, so it doesn't linger as an orphan.
- To try a build without stopping running pets, build elsewhere (`dotnet build -c Release -o <dir>`) and set `CLAUDY_PET_EXE` to that `PetOverlay.exe` in the MCP server's environment.

## License

[MIT](LICENSE)
