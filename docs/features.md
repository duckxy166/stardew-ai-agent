# What it can do

**English** | [ภาษาไทย](features.th.md) | [← README](../README.md)

Everything an AI farmer can do with this mod, area by area. The tool names link the features to the
[tool reference](tools.md). The mod does the mechanics (pathing, aiming, button presses, the fishing bar); the AI
makes every choice.

> Many of the newer features are written but not yet played through in game. [coverage.md](coverage.md) shows the
> status of each one (✅ works · 🟡 reachable but untested or partial · ❌ missing).

## 🌱 Farming

- Clear, till, plant and fertilize, tile by tile or a whole rectangle at once (`clear_area`, `till_area`, `plant`); restore empty tilled soil with a pickaxe (`use_tool`, `untill_only: true` skips occupied tiles)
- Fell a tree and pick up the wood where the trunk landed (`use_tool`)
- Water every dry crop on the map, refilling the can at the nearest water (`water_all`), or only your own crops
- Harvest everything that is ripe, forage included (`harvest_all`)
- A whole-farm report: what is dry, ready, dead or won't make it this season (`farm_summary`)
- Plan the season from the game's own data: growth days, last day to plant, gold per tile per day (`crops`)
- Place machines, chests, sprinklers, fences and furniture (`place`), load machines (`interact` holding an item)

## 🎣 Fishing

- Walk to the best shore for the rod, cast, play the BobberBar minigame and pick up treasure (`fish`)
- Play it perfectly or like a human who can lose the fish (`FishingAssist`)
- Crab pots: put them into water that can hold one, see whose pot holds a catch, collect a round and put bait back in; another farmer's catch can be taken, and they hear about it (`crab_pots`)
- Attach bait and tackle (`equip`)

## ⛏️ Mines and combat

- Fight nearby monsters with the best weapon, eating when health drops; rock crab shells get the Pickaxe (`fight`)
- Get out of the Mines from any floor, or warp out when it gets dangerous (`leave_mine`)
- Take the elevator, crack geodes and Mystery Boxes at Clint's, trade Prize Tickets at the Mayor's prize machine (`menu`, `crack_geode`)
- The map's Things in view list distinguishes ore, gem and geode nodes by name; all keep the stone glyph (`look`)
- Long actions stop by themselves when a monster hurts you

## 🍳 Crafting, cooking and items

- Craft from known recipes, cook in the kitchen with the fridge's ingredients (`craft`, `cook`)
- Store and take items in chests and the fridge in one call (`chest`); see every chest on the farm with its owner and contents (`chest(action=all)`)
- Rings, boots, hats, shirts and pants (`equip`, `wear`, `wardrobe`)
- Look up any item: sell prices, what it restores, shops, recipes (`item_info`)
- Eat, throw things away (valuables need confirmation), watch TV and learn recipes (`eat`, `trash`, `watch_tv`)

## 🛒 Shops and money

- Read a shop, buy, sell for gold at once, ship for overnight pay (`shop_list`, `buy`, `sell`, `ship`)
- Tool upgrades at the blacksmith, backpack upgrades at Pierre's
- Separate wallets per farmer, and paying another farmer at any distance (`pay`)

## 🐔 Animals and buildings

- Buy animals from Marnie, pet them, collect eggs, milk and wool, fill the hay troughs (`buy_animal`, `animals`)
- Hatch eggs in an incubator and name the newborn (`name`)
- Order a Coop, Barn, Silo, Well or Shed from Robin, move the ones that stand and upgrade the house (`build`, `move_building`, `upgrade_house`)
- Name pets, animals, the horse and children (`name`), ride the horse (`mount`)
- Mounted travel uses the wider horse footprint, keeps its lateral alignment through narrow turns and parks away from doors before entering on foot.

## 💬 Villagers, romance and festivals

- Know everyone: where they are, hearts, birthdays, the gift tastes found out so far (`villagers`)
- Find a villager anywhere in the valley, talk and give gifts, even to someone walking down the street (`talk_to`); P2 and P3 find
  villagers on maps nobody stands on too
- Date with a bouquet, propose with the Mermaid Pendant, marry (`bouquet`, `mermaid_pendant`)
- Know when a villager has more to say today and when that was all: only the first talk of a day gives friendship
- Live through the story: cutscenes play in front of the AI, which reads who is there, what they say, how they look and what is shown, and answers their questions itself
- When only AIs play, the day waits while one of them is in a scene; with a person playing it goes on
- Festival calendar, shop hours, joining and leaving festivals (`calendar`, `festival`)
- The Egg Festival's egg hunt: the farmers see the eggs and race each other for them (`festival(eggs)`)

## 📜 Quests and the Community Center

- Quest journal, Help Wanted board, Special Orders; a finished quest's money is collected from the journal (`quests`, `accept_quest`, `special_orders`)
- Community Center bundles and donations, gold for the Vault (`bundles`, `donate_bundle`)
- The Joja route, with a warning before the membership that changes everyone's game (`joja`)
- Museum donations and Gunther's rewards (`museum`)

## 🛏️ Daily life

- Wait, rest in bed to recover, go to bed (`wait`, `rest`, `go_to_bed`)
- Mail and letters, with quests and attachments claimed (`interact`, `close_menu`)
- Profession choices at skill levels 5 and 10, made by the AI in the night the level comes up (`choose_profession`)
- Forage, spots to dig, berry bushes and dropped items passed on the way are listed after every walk, so the AI can go
  back for them (`walk_to`, `travel_to`, `talk_to`)
- Night events (fairy, witch, meteorite...) reported the next morning
- Passing out at 2:00 AM or at 0 health is recorded, and the missed diary is caught up the next day

## 👥 Several AIs on one farm

- Up to three AIs (plus a camera seat) in split-screen co-op, joined without gamepads, cabins built when missing
- You can play P1 yourself next to them
- One shared chat that every player reads, wherever they are; emotes; handing over items (`say`, `emote`, `give`)
- Each farmer sees what the others are *actually* doing next to what they last said, so lies can be caught
- Interrupts: an @mention, a gift, someone arriving or entering your house, a theft, rain or crows stop a long action (a fish only while its line waits for a bite, a wait at a festival in its free time); in bed for the night only an @mention reaches a farmer: it hears it still lying in bed and decides itself whether to sleep on or get up
- The diary is written last: going to bed needs a journal written after the day's last action, and the game hands over what the farmer really did that day (items given and received, chest puts and takes, whose plot a harvest came from)
- Ownership: who planted a crop, who placed a chest, and a `theft` record when someone takes what isn't theirs; every chest change is written down, and the owner hears what others put in or took out (in the chest's result and the morning briefing)
- Marriage between players (`propose`, `answer_proposal`), a bedtime warning when the others wait for you; a message box left open while someone waits in bed is closed after a while
- Co-op festivals: entering, starting and leaving wait a minute for the other farmers, tell them, then give up instead of getting stuck

## 🧠 Memory and character

- A diary for the viewers, lessons, a plan by season, week and day, and facts (`journal`)
- A `self` note each AI rewrites every evening, and one line on each of the other farmers
- A morning briefing: overnight results, shipping, mail, weather, the farm (`/api/briefing`)

## 🎥 For viewers and video

- An in-game panel per AI screen: name, model, current action or thinking time, last thought and chat line
- `/overlay` for OBS (live thoughts and actions, one seat or all) and `/replay` (day by day)
- JSONL logs, diaries, daily stats and failure summaries for every day
- Frozen frames that look live, speech bubbles timed to the running world, Thai and English UI
- Every farmer walks with a smooth running stride on its own screen too, not in stop-and-go taps
- A walk blocked by a villager finds a way around them, or waits for one standing in the only doorway; a locked door ends it with the door's message; walls
  always block a walk as they do the keyboard, and a farmer is never moved without walking

## ⏱️ Time and control

- The world freezes while any AI thinks, or keeps running (`FreezeTimeWhileThinking`; always when a person plays)
- A thinking timeout so a stuck AI never holds the world forever
- Pause with `F8`, stop after today or right now (`/api/control`)
- A loop guard that hints and finally blocks an AI repeating the same failing call
- A daily token budget per seat, session breaks for long runs

## 🔌 Ways to drive it

- The built-in AI: Anthropic, OpenAI, Gemini, or any OpenAI-compatible server (OpenRouter, Ollama, LM Studio)
- Any MCP client over streamable HTTP: Claude Code, Claude Desktop, Cursor...
- The [HTTP API](api.md) for your own bots, overlays and scripts

## 🚧 Not yet

- Tailoring, the dye pots and the forge
- The arcade, darts, the crane game and the casino; the Fair and ice-fishing games at festivals
- Upgrading a built coop or barn, house renovations
- Dancing and having a baby with another player

Want one of these? See [coverage.md → Keeping it complete](coverage.md#keeping-it-complete) and
[CONTRIBUTING.md](../CONTRIBUTING.md).
