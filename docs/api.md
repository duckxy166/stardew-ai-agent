# HTTP API

← README: [English](../README.md) | [ภาษาไทย](../README.th.md) | [Tools](tools.md) | [Configuration](configuration.md)

Everything the mod serves, on `http://localhost:8770` (`HttpPort`). Scripts, bots and stream overlays use this API;
nothing else in the mod is a public contract.

## Endpoints

| URL | Use |
|---|---|
| `/mcp`, `/mcp/p1` … `/mcp/p3` | MCP endpoints (streamable HTTP), one per farmer. `/mcp` is `/mcp/p1`. `?breaks=1` turns on [session breaks](configuration.md#long-runs) for that client |
| `/overlay` | Live thoughts and actions; add it to OBS as a browser source (`?player=p2` for one seat, `&mock=1` for sample text without the game, `?lang=English` for the UI language) |
| `/replay` (also `/`) | Day-by-day replay of the logs |
| `/ui/dialogue-box.png`, `/ui/menu-box.png` | The game's dialogue box and small menu box, cut from the menu texture the game has loaded (a recolour mod shows too), as 9-slice images (64 px and 20 px slices) for the overlay strip. `503` until the game has loaded it |
| `/ui/Kanit-SemiBold.ttf` | The overlay strip's font (SIL Open Font License, `assets/fonts/OFL.txt`) |
| `/api/contract` | What a client can rely on: `apiVersion`, `modVersion`, every tool (`name`, `instant`, `instantFor`), every reason code, and the timing to fit client timeouts to (`maxHeldSeconds`, `thinkTimeoutSeconds`, `actionTimeoutSeconds`). See [Versions](#versions) |
| `/api/state` | Game state as JSON (`apiVersion` first): every seat with its current action and thinking time, `connected` (an AI has played it), `attached` (a client is attached now: only then does the seat hold the world) `wokenInBed` (someone talked to it in bed and its AI has sent nothing since) with `wake`, what it was told (who called, and the messages), `nightChoice` (the night needs this seat's AI for a profession choice: the day number may have changed, but its session is not over yet), plus `saveFolder`, `paused`, `stopAfterDay`, `stopNow`. After a day that ended without `go_to_bed` (2:00 AM, health 0), `passOut` says why and `pendingJournalDay` is the day whose journal is still owed until `journal(day=N)` is written |
| `/api/control` | [Run control](#run-control): `POST {"action": "pause" \| "resume" \| "stop_after_day" \| "stop_now" \| "clear_stop"}`; `GET` reads the flags |
| `/api/feed?after=N` | The live log feed the overlay reads: state, thought language, meta and every log entry after id `N` |
| `/api/days` | The day numbers that have a log |
| `/api/day?n=N` | One day's log entries and every AI seat's diary (what the replay reads) |
| `/api/memory` | Each AI seat's lessons, plan and notes (what `journal` wrote) |
| `/api/day_record?player=p2&day=13` | What that farmer really did that day, from the day's log (`logFile`): `record` (one line per thing done, in order, then an `In all:` line) and `totals` (that last line alone). It names the items given to and received from other farmers, chest puts and takes (whose chest), and how many of a harvest came from another farmer's plot. `day` defaults to today. go_to_bed shows the same record when it asks for the journal |
| `/api/relationships` | Every AI farmer's friendships (hearts, birthdays, gift tastes found out) |
| `/api/briefing?seat=p1` | Morning briefing of one AI seat: overnight results, shipping by item, mail, weather, farm |
| `/api/stats` | Daily stats: the days that have a `stats_NNN.json`; `?n=3` returns day 3 of every AI seat |
| `POST /api/release_freeze` | Stop an idle seat from freezing the world (`{"seat": "p1"}`, or `"all"`; `"on": false` takes it back) so game time runs until the farmer passes out. Ends with the farm day |
| `POST /api/meta` | Key/value pairs shown by the overlay and replay (`model`, `modelId`, `session`, `runnerStatus`...); an `event` key also writes a system line to the log |
| `POST /api/debug/*` | Test hooks (warp, set_time, add_item...), only with `EnableDebugApi` |

### Character setup (debug)

Before day 1 a runner can give each farmer the look an AI chose (`/api/debug/p{N}/{op}`, with `EnableDebugApi`):

| Op | Body | What it does |
|---|---|---|
| `look_options` | none | JSON: `slots` (`skin`, `hair`, `shirt`, `pants`, `accessory`), each a list of `{"number", "value"}` where `number` is what the game's character creator shows and `value` is what `set_look` takes; `notes` (accessory 1 is none, and any number shown for more than one shirt or pants); `pets`, the `{"type", "breed"}` pairs the farm creator offers |
| `portrait` | `{"path", "scale": 1-4}` (optional) | Draws this farmer whole, front, side and back, on a plain grey ground, the way the character creator draws it, and saves a PNG (default `%TEMP%/stardew-portrait-<id>.png`). A copy is drawn, so the farmer in the world is not moved or turned: it works while the farmer is in bed and the world is held |
| `catalog` | `{"slot": "hair" \| "skin" \| "accessory" \| "shirt" \| "pants", "values": [...], "first": 1, "female", "columns": 8, "scale": 2, "path"}` | A catalogue page: each value (as `look_options` gives them, at most 60) on a copy of this farmer seen from the front, numbered from `first`, on plain grey. Lets a choice be made by how it looks. Pants are shown in the farmer's pants colour |
| `look` | none | This farmer's look as JSON that `set_look` takes back, including `female`, `favoriteThing` and `name` |
| `set_look` | `{"female", "hair", "hairColor", "skin", "eyeColor", "accessory", "shirt", "shirtColor", "pants", "pantsColor", "favoriteThing", "name"}`, every field optional, colours as `#RRGGBB` | Changes this farmer's look, gender, Favorite Thing and name (each at most 20 characters; a name another farmer has is refused). The name is what villagers call the farmer and what the other farmers and the overlay see; a farmhand's name must stay the same as its seat's `Name` in the config, which is how the mod finds its cabin on the next launch. A farmhand that joins keeps its Favorite Thing; only a blank one becomes "Farming" |
| `new_farm` | `{"name", "farm", "pet": "Cat" \| "Dog", "cabins": 1-3, "separate": false}` from the title screen | Starts a new local co-op farm the way the character creator's OK does: Standard farm, separate wallets, intro skipped, breed 0, Favorite Thing "Farming" (give the real look and pet with `set_look` and `set_pet`). The game saves it as day 1 starts; poll `/api/state` for `ready` and `saveFolder`. Use a Latin host name: it becomes the save folder's name, and `set_look` can rename the host afterwards |
| `set_pet` | `{"type": "Cat" \| "Dog", "breed": "0", "name": "Mochi"}` on `p1` | The farm's pet type, breed and name. A pet that exists changes now; otherwise the choice is saved with the farm and applied within a second of the pet arriving (over the name given in Marnie's scene, or the game's default when scenes are skipped). `name` may be empty to keep the game's |

## Run control

| Want | Do | What happens |
|---|---|---|
| Pause | Press `F8` in the game window (`PauseKey`), or `POST /api/control {"action": "pause"}` | The running action finishes, then the whole world freezes and new AI calls wait. `F8` again (or `resume`) continues |
| Stop after today | `POST /api/control {"action": "stop_after_day"}` | Sets `stopAfterDay` in `/api/state`, so the script driving the AI stops once the day ends in bed. `clear_stop` undoes it |
| Stop now | `POST /api/control {"action": "stop_now"}` | The running action finishes, new calls are refused and the game stays frozen until `resume` |

The SMAPI console command `mcp_freeze [on|off]` turns time freezing on or off while the game runs, and `mcp_brain`
shows the built-in AIs (`mcp_brain stop` / `mcp_brain start` pauses and resumes them).

During a pause, a call that waits longer than 9 minutes is answered with an error (MCP clients time out at 10 minutes),
so the AI simply calls again and no stale call runs after `resume`. A script that watches for hangs should check
`paused` in `/api/state` before it treats a clock that isn't moving as a hang.

If an unknown menu stays open for more than 10 seconds while `go_to_bed` waits for the new day (the shipping screen,
level-ups, the save screen and the ready check are expected), the mod logs its type and closes it instead of letting
the call run into its 5 minute timeout.

## Tool results

Every tool reply keeps its plain text and adds a machine-readable part (MCP `structuredContent`). `isError` is `true`
only when the tool failed.

```json
{ "content": [{ "type": "text", "text": "[partial · low_energy] Stopped: energy too low (2). ..." }],
  "isError": false,
  "structuredContent": { "ok": true, "reason": "low_energy", "partial": true, "data": { "done": 12, "remaining": 28, "skipped": 0 } } }
```

- The text starts with a short tag when the tool did only part of its work (`[partial · reason]`) or failed for a
  known reason (`[no_path]`). Plain successes have no tag.
- `reason` is one of: `ok`, `partial`, `low_energy`, `no_path`, `not_here`, `no_item`, `inventory_full`, `menu_open`,
  `too_late`, `shop_closed`, `wrong_season`, `needs_upgrade`, `interrupted`, `timeout`, plus `no_money`,
  `invalid_args`, `not_found`, `not_ready`, `error` and `other` (a failure that has no specific code yet). `too_late`
  and `wrong_season` are reserved: the game gives no reliable signal, so no tool sets them yet.
- `use_tool`, `plant` and `harvest` are batch tools: they always report `data` (`done`, `remaining` = tiles not
  reached, `skipped` = tiles tried and failed) and set `partial` when `remaining` or `skipped` is above 0. `reason`
  then says why the batch stopped (or, failing that, why tiles were skipped).
- The common failures (`walk_to`, `travel_to`, `use_tool`, `plant`, `harvest`, `interact`, `talk_to`, `buy`, `ship`,
  `eat`, `go_to_bed`, `shop_list`, `think`) have codes; other tools still return text only (`reason` is `other` on failure).
- `walk_to`, `travel_to` and `talk_to` may end their text with a `Seen on the way, still there: ...` line: forage, dig
  spots, berry bushes and dropped items the farmer passed (also when an event stopped the walk). The log's result text has it too.
- Logs: result lines of `day_NNN.jsonl` carry `reason` and `partial` (the text there stays untagged). Next to each
  day's log the mod writes `day_NNN_summary.json` with the failure reasons per tool and per player. The overlay marks
  partial results `◐` and shows the reason, the replay shows a reason badge.

## Files the mod writes

In the log folder (`LogDir`, default `logs/` in the mod folder). P1 (and a single-player run) uses the plain name,
the other seats add `_p2`, `_p3`:

| File | What |
|---|---|
| `day_NNN.jsonl` | Every tool call, result, thought, chat line and event of the day |
| `day_NNN_summary.json` | Failure reasons per tool and per player |
| `diary_NNN.md` | The AI's diary for the day |
| `lessons.md`, `plan.md`, `notes.md` | What `journal` keeps across days |
| `self.md`, `people.md` | The AI's note on who it is, and its line on each other farmer |
| `stats_NNN.json` | Daily stats of the seat's farmer, written at the day rollover (file `version` 2). `wallets` is `separate` or `shared`: only with separate wallets are the money numbers the farmer's own (shared: they are the farm's purse, and the host is paid the whole shipping bin), so don't compare farmers on a shared farm. Money over the day: `money {start, bedtime, end}`; `income {earned, shipped, sold, other, fromFarmers, farmEarned, shippingBin, ...}` (`earned` = shipped + sold + other, `farmEarned` the whole farm's); `spending {total, seeds, tools, shop, buildings, animals, toFarmers, other}` (`shop` includes Clint's geode fee and the movie ticket). With separate wallets income minus spending is the change in cash (`other` holds what no hook saw); with shared wallets income and spending cover only the changes this farmer made itself, not the other farmers' changes to the purse, so they don't add up to the change in cash. `cashChangeExplained` says whether they do (always `true` with separate wallets); `netWorth {total, cash, inventory, chests, crops, cropsOwned, cropsRipe, rule}` the next morning, valued as `rule` says (items at the price a shop or the bin pays, tools not counted; the chests the farmer placed or that stand in its house, fridge included, a chest nobody placed left out; one harvest of every living crop it planted; garden pots and machines left out); `netWorth` is null if reading it failed. `crops {planted, harvested, harvestedFromOthers, owned}` are the farmer's own (`harvested` counts plants picked by any tool or by hand, regrowing ones too); `died`, `growing`, `unwateredAtBedtime` are farm-wide |
| `chests.jsonl` | One line per chest change, all seats in one file: `{day, time, seat, farmer, owner, action: put\|took, item, count, location, x, y, save}`; `save` is the save folder, so farms that share a log folder keep their own chest history. The same changes are `chest` entries in `day_NNN.jsonl` (args `{owner, location, tile, changes}`) |

## Versions

`apiVersion` (in `/api/contract` and `/api/state`) goes up when an endpoint, a result field or a timing rule changes in a
way a client has to know about. Adding a tool or a field does not raise it. A client checks it once at startup instead of
guessing from missing fields. The MCP `initialize` reply reports the mod's version (`manifest.json`) as `serverInfo.version`.

- **5**: the night asks for a profession. When a skill reaches level 5 or 10, `go_to_bed` ends with
  `The night waits for your choice: ...` instead of the morning, other actions are refused with `not_ready`, and
  `choose_profession` makes the choice and returns in the morning (or with the night's next choice). `/api/state` seats have
  `nightChoice`: while it is true, a client must not end that seat's session because `day` went up. If the session is over
  anyway, release the seat with `/api/release_freeze`: the choice then stays open for the next day.
- **4**: story scenes play (`PlayScenes`, on). While one is up its farmer's actions other than `respond` are refused with
  `not_ready`, a running action ends with `You stopped: a story scene ...`, and the scene waits at a question for
  `respond(option)`. While only AIs play, the clock stands for it and the other seats' next actions start when it is over.
  With a `human` seat the world never freezes. New log events (`kind` `event`): `cutscene` (`eventId`, `villagers`, `skipped`)
  and `scene_memory` (`eventId`; the text is the scene's line in `/api/day_record`).
- **3**: `/api/day_record` added. `/api/state` seats have `attached`: false once the MCP client ended its session
  (`DELETE`, or when its call in flight ends) or could not take an answer because it is gone, and such a seat no longer holds
  the world while it "thinks"; any request attaches it again (`connected` keeps its meaning). A client killed while it
  thinks cannot be seen: release the seat with `/api/release_freeze`. `wokenInBed` and `wake` added. `go_to_bed` refuses until a
  journal is written after the farmer's last action of the day (not only once a day). In bed for the night only an
  @mention reaches a farmer: `go_to_bed` is answered (`Still in bed at …`) but keeps the farmer in bed and ready; the AI's
  next `go_to_bed` lies on, any other action gets it up first. `wait` at a festival ends when the festival moves on; `fish`
  can be stopped while its line waits for a bite.
- **2**: `stats_NNN.json` / `/api/stats` file version 2: `income.earned` and `crops.harvested` are the seat's own farmer's
  (they were the farm's total, and harvests by hand in a macro were missed); the farm's total is `income.farmEarned`.
- **1**: first version with `/api/contract`.

## Browser pages

Programs on this machine (scripts, MCP clients, curl) send no `Origin` header and can use everything. A page in a web
browser can read the `GET` endpoints from anywhere (an overlay opened as a local file still works), but every `POST`, and
anything under `/mcp` or `/api/debug`, is refused with 403 unless the page itself comes from `localhost`, `127.0.0.1`
or `[::1]`. Without this, any web site open in the same browser could play your farmers or stop the run.

## Building on top of the mod

Scripts that play many days unattended (one AI session per day, memory between days, save backups, a crash watchdog,
OBS recording) are not part of this repository. Everything such a script needs is above: drive the farmers through
`/mcp/pN`, check `/api/contract`, read `/api/state`, `/api/briefing`, `/api/stats`, `/api/memory` and `/api/relationships`, control the run
with `/api/control` and `/api/release_freeze`, and test with `/api/debug/*`. [recording.md](recording.md) and
[howto-record-day.md](howto-record-day.md) describe one recording setup as an example.

The API only grows: endpoints and tool names are added, never renamed or removed. A live event stream (`/api/events`,
#42) is planned; until it exists, follow `/api/feed?after=N`.
