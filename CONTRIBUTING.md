# Contributing

Thanks for helping out! Bug reports, ideas and pull requests are all welcome.

## Reporting a bug

Open an issue with:

- what you asked the AI to do and what happened instead,
- your SMAPI log (upload it at <https://smapi.io/log> and paste the link),
- game, SMAPI and mod versions.

## Pull requests

1. Fork the repo and create a branch from `main`.
2. Build with `dotnet build` in `mod/StardewMCP` and try the change in game.
3. Run the [tests](#tests) that don't need the game.
4. Keep changes focused; match the style of the surrounding code.
5. Describe what you changed and how you tested it.

## Build

```bash
cd mod/StardewMCP
dotnet build -c Release                                       # builds, deploys to Mods/, makes the zip
dotnet build -p:EnableModDeploy=false -p:EnableModZip=false   # compile check only
```

## Tests

Two test suites run without Stardew Valley:

```bash
dotnet test mod/StardewMCP.Tests                                  # C#: xUnit, .NET 6 SDK
pip install pytest && python -m pytest -q mod/tests                 # Python: tool schema lint, overlay i18n, fishing and crop math
```

The mod project itself needs the game's DLLs (ModBuildConfig finds them in your game folder), so it
can't be built on GitHub's runners or on a machine without the game. CI builds it only on a self-hosted runner: register
one labelled `stardew` on a machine with the game and SMAPI and set the repository variable `STARDEW_BUILD_RUNNER` to
`true`; until then that job is skipped. It runs for pushes and for pull requests from branches of this repository, never
for forks (a fork's code would run on your machine). `mod/StardewMCP.Tests` therefore does **not**
reference it. It compiles the mod's game-free source files directly (see the `<Compile Include=...>`
list in its `.csproj`) and tests them: route search on text maps, tool argument helpers, the rules for
tool schemas, MCP request handling with a fake seat.

When you add logic that could run without `Game1`, `GameLocation` or `Farmer`, put it in a file of its
own that uses no game types, link that file from the test project and add a test. Keep the move small:
leave a one-line forwarder where the old code was. Logic that does need the game is checked in game.

## Don't break

- The HTTP API (`/api/*`) and tool names: add to them, don't rename or remove. Other
  programs drive the mod through them. A change a client has to know about (a field's meaning, a timing rule) raises
  `ApiContract.ApiVersion` and gets a line in [docs/api.md](docs/api.md#versions).
- Another repository reads this source by path (moving to `/api/contract`, but keep it working until then): keep `Reasons` (with `Reasons.All`) in
  `mod/StardewMCP/Agent/ToolResult.cs` above `CallContext`, and keep tool definitions in the top-level
  files of `mod/StardewMCP/Agent/`.
- No game files, saves, logs or personal paths; no code copied from other mods unless their license
  allows it (credit them if so).
- New game features follow [docs/coverage.md](docs/coverage.md): reuse the game's own entry points and
  update the feature's row in the same PR.

## How the mod is put together

- **Game thread only.** Everything that touches the game runs on a screen's `UpdateTicked`. An HTTP request reaches the
  game either as a tool call (`AgentRuntime.Enqueue(tool, args, CallSource.X)`) or as work posted to
  `GameThread.Host.Run(...)`; it never reads `Game1` itself. The request thread only reads snapshots (`StateJson`).
- **One answer per call.** A `PendingCall` is answered through `PendingCall.Answer(...)` only, by whoever ends it
  (its lane, run control, `ReplyDeadline`); never complete `Done` directly.
- **Who called.** `CallSource` says whether a call came from the AI (`Agent`, `Brain`), from a program reading the API
  (`Runner`) or from the test hooks (`Debug`); run control holds and refuses only the AI's calls.
- **State that belongs to a save** (queues, inboxes, per-seat counters kept in static fields) registers its reset with
  `GameSession.OnEnd(name, reset)` in `ModEntry`, so the next save starts clean. An AI's call is admitted only while a
  save is open (`GameSession.TryAdmit`) and is dropped if that save closes before the call starts.
- **Browser pages** may read but not change anything (`OriginPolicy`).

## Keep the docs in step

A PR that changes behaviour updates its page in the same PR:

| Change | Update |
|---|---|
| A tool added or changed | `docs/tools.md` and `docs/tools.th.md` |
| An endpoint, a result field or a log file | `docs/api.md` |
| A `config.json` setting | `docs/configuration.md` |
| Something a player would notice | `docs/features.md` and `docs/features.th.md`, plus its row in `docs/coverage.md` |
| A new term | `CONTEXT.md` |

English leads: `README.md` is English and `README.th.md` its Thai twin, and release notes and announcements
put English first and Thai after it. The READMEs stay a short landing page without reference
tables. English and Thai pages are twins with the same sections; write the Thai as natural Thai, not word
for word.

## Adding an agent tool

Tools live in the top-level `mod/StardewMCP/Agent/*Tools.cs` files. Most of these are parts of the
`AgentTools` partial class (for example `FarmTools.cs` and `NpcTools.cs`); `SocialTools.cs`, `JournalTools.cs`,
`EconomyTools.cs` and `KnowledgeTools.cs` are classes of their own. Put a new tool in the file of its area and make sure
`AgentTools.All()` in `AgentTools.cs` reaches it: a tool that is missing there is never offered to the AI.
Helper logic may be in another top-level file, as `EggHunt.cs` is for the festival tools in `CalendarTools.cs`.

Each tool is a `ToolDef` with a name, description, JSON input schema and a coroutine that runs on the
game thread. Mark a tool `Instant` if it only reads state, so game time stays frozen while it runs.
Every other tool takes a `reason` string so viewers can read why the AI does it. Names are snake_case,
and `required` may only list declared properties; `ToolContract` (logged at startup) and
`mod/tests/test_tool_sources.py` check this.

Add the tool to [docs/tools.md](docs/tools.md) and its Thai twin [docs/tools.th.md](docs/tools.th.md)
(`mod/tests/test_docs.py` fails until both list it), and to [docs/features.md](docs/features.md) /
[docs/features.th.md](docs/features.th.md) when players would notice it. Use the words in [CONTEXT.md](CONTEXT.md).

By contributing you agree that your contribution is licensed under the [MIT License](LICENSE).
