using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.TerrainFeatures;
using StardewValley.Tools;
using SObject = StardewValley.Object;

namespace StardewMCP.Agent;

/// <summary>The actions the AI can take. Mechanics (walking, aiming, button presses) are automated; decisions are the AI's.</summary>
public static partial class AgentTools
{
    /// <summary>Runtime of the seat whose screen is updating (tools run on that screen's tick).</summary>
    public static AgentRuntime Rt => Players.Current.Runtime;

    /// <summary>Shared settings; set once at startup so tool schemas can be built on any thread.</summary>
    public static ModConfig Config = new();
    private static Farmer P => Game1.player;
    private static GameLocation Loc => Game1.currentLocation;

    // ------------------------------------------------------------------ schema helpers

    // Str, Int, Tiles, Obj (schema) and Reason, ArgsForLog, S, I, Has, TileList (arguments) are in ToolArgs.cs.

    /// <summary>Language for text shown to viewers (config ThoughtLanguage).</summary>
    private static string Lang => Config.LanguageName();

    private static string ReasonDesc => Lang.Equals("Thai", StringComparison.OrdinalIgnoreCase)
        ? "Short reason IN THAI, in plain words with no coordinates or numbers (e.g. \"ถางหญ้าเพื่อเตรียมแปลงปลูก\")"
        : $"Short reason IN {Lang.ToUpperInvariant()}, in plain words with no coordinates or numbers";

    private static string StatusText()
    {
        var prof = Professions.PendingText(Rt, P);
        return prof.Length > 0 ? WorldText.Status() + "\n" + prof : WorldText.Status();
    }

    public static string Footer()
    {
        var sb = new StringBuilder($"[{WorldText.FormatTime(Game1.timeOfDay)} · {Loc?.Name} ({P.TilePoint.X},{P.TilePoint.Y}) · energy {(int)P.Stamina}/{P.MaxStamina}{MineHealthFooter()} · {P.Money}g]");
        sb.Append(MineLateWarning());
        var menu = WorldText.MenuState().Trim();
        if (menu.Length > 0) sb.Append('\n').Append(menu);
        var prof = Professions.PendingText(Rt, P);
        if (prof.Length > 0) sb.Append('\n').Append(prof);
        var mail = Briefing.MailHint();
        if (mail.Length > 0) sb.Append('\n').Append(mail);
        var ranch = RanchText.FooterNote();
        if (ranch.Length > 0) sb.Append('\n').Append(ranch);
        var night = NightEvents.PendingText(Rt.Log.Player);
        if (night.Length > 0) sb.Append('\n').Append(night);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ registry

    public static List<ToolDef> All()
    {
        return new List<ToolDef>(SocialTools.All().Concat(JournalTools.All()).Concat(EconomyTools.All()).Concat(KnowledgeTools.All()).Concat(VillagerTools()).Concat(RomanceTools()).Concat(NamingTools()).Concat(Core()).Concat(CraftingToolDefs()).Concat(QolToolDefs()).Concat(CalendarToolDefs()).Concat(CommunityTools()).Concat(JojaTools()).Concat(BuildingToolDefs()).Concat(AnimalToolDefs()).Concat(ClothingToolDefs()).Concat(HorseToolDefs()));
    }

    private static List<ToolDef> Core()
    {
        return new List<ToolDef>
        {
            new()
            {
                Name = "think",
                Description = $"Say what you are thinking/planning, IN {Lang.ToUpperInvariant()}, 2-4 full sentences: what you notice, how you feel about it, what you decide and why. It is your private thought: nobody else in the game sees it. Talk to yourself like a person, with no tile coordinates, decimals or tool names. Before you start something new (an action other than the one you just did), you must call this and say what you decided to do and why: the action is refused until you do. Also call it whenever something surprising happens. Game time is frozen while you think.",
                Schema = Obj(new { text = Str($"Your thought in {Lang}") }, "text"),
                Instant = true, NeedsWorld = false, AppendStatus = false,
                Run = Think
            },
            new()
            {
                Name = "status",
                Description = "Current day, time, weather (and tomorrow's), daily luck, location, position, energy, money, held item and any open dialogue/menu.",
                Schema = Obj(new { }),
                Instant = true, AppendStatus = false,
                Run = (a, c) => Instant(c, StatusText())
            },
            new()
            {
                Name = "look",
                Description = "ASCII map of the area around you with coordinates, plus a list of everything in view (trees, stones, crops, doors, villagers...) with exact (x,y) tiles. Use it to choose targets. " +
                              "Keep it small: the default radius is 8, kinds limits the list to what you need, and diff=true reports only the tiles that changed since your last look (use it to check the result of your work).",
                Schema = Obj(new
                {
                    radius = Int($"Tiles around you, 5-20 (default {Observation.DefaultRadius})"),
                    kinds = new { type = "array", description = $"Only list these kinds of things: {Observation.KindNames} (default: all). The map itself is always complete.", items = new { type = "string" } },
                    diff = new { type = "boolean", description = "Only report the tiles that changed since your last look on this map (falls back to the full view when there is nothing to compare with)" }
                }),
                Instant = true,
                Run = (a, c) => Instant(c, WorldText.Look(Math.Clamp(I(a, "radius", Observation.DefaultRadius), 5, 20), Observation.Kinds(a), Observation.Flag(a, "diff")))
            },
            new()
            {
                Name = "inventory",
                Description = "Your inventory slots, item names, counts, and which items are edible.",
                Schema = Obj(new { }),
                Instant = true,
                Run = (a, c) => Instant(c, WorldText.Inventory())
            },
            new()
            {
                Name = "walk_to",
                Description = "Walk to a tile on the current map (pathfinding is automatic). If the tile is blocked or someone stands on it you stop next to it. Time passes while walking. " +
                              "The result also lists forage, spots to dig and other finds you passed on the way.",
                Schema = Obj(new { x = Int("Tile x"), y = Int("Tile y"), reason = Str(ReasonDesc) }, "x", "y", "reason"),
                Run = WalkToTool
            },
            new()
            {
                Name = "use_tool",
                Description = "Use a tool on one or more tiles, in order. You automatically walk next to each tile, face it and swing. " +
                              "Axe/pickaxe/scythe keep swinging until the target (tree, stone, weeds, stump...) is gone or max_hits is reached. After felling a tree you walk to the wood that fell and pick it up. " +
                              "Hoe tills each tile once. Pickaxe can un-till empty soil; set untill_only=true to skip every non-empty-soil tile safely. Watering can waters each tile once; use it on a water tile (~) to refill. Stops early if energy runs out.",
                Schema = Obj(new
                {
                    tool = Str("Tool name: Axe, Pickaxe, Hoe, Watering Can, Scythe"),
                    tiles = Tiles("List of [x,y] tiles, max 40"),
                    max_hits = Int("Max swings per tile for axe/pickaxe (default 20)"),
                    untill_only = new { type = "boolean", description = "Pickaxe only: swing once at empty unoccupied HoeDirt, never on crops, machines, or other objects. Default false." },
                    reason = Str(ReasonDesc)
                }, "tool", "tiles", "reason"),
                Run = UseTool
            },
            CombatTool(),
            LeaveMineTool(),
            new()
            {
                Name = "plant",
                Description = "Plant seeds (or apply fertilizer) on tilled soil tiles (=). You walk to each tile automatically. " +
                              "Give tiles, or area [x,y,w,h] to fill the empty tilled soil inside it, or neither to fill every empty tilled tile on the map until the seeds run out.",
                Schema = Obj(new
                {
                    item = Str("Seed/fertilizer name, e.g. \"Parsnip Seeds\""),
                    tiles = Tiles("List of [x,y] tilled tiles, max 40"),
                    area = new { type = "array", description = "Alternative to tiles: rectangle [x, y, w, h], x,y = top-left tile", items = new { type = "integer" }, minItems = 4, maxItems = 4 },
                    reason = Str(ReasonDesc)
                }, "item", "reason"),
                Run = PlantTool
            },
            new()
            {
                Name = "harvest",
                Description = "Harvest ready crops (!) or pick up forage items (F) on the given tiles.",
                Schema = Obj(new { tiles = Tiles("List of [x,y] tiles, max 40"), reason = Str(ReasonDesc) }, "tiles", "reason"),
                Run = Harvest
            },
            FarmSummaryTool(), WaterAllTool(), HarvestAllTool(), ClearAreaTool(), TillAreaTool(), // FarmTools.cs
            new()
            {
                Name = "interact",
                Description = "Walk next to a tile and press the action button on it: open doors, shop counters (A tiles), chests, machines, mailbox, read signs, check objects, shake a bush (what falls is picked up for you). " +
                              "With holding, hold that item while pressing: load a machine with it (e.g. Copper Ore into a Furnace), give it to the villager on that tile. " +
                              "With holding and no tile, use the item where you stand (totems, books). Without holding you hold a tool, so nothing is loaded or gifted by accident.",
                Schema = Obj(new
                {
                    x = Int("Tile x"),
                    y = Int("Tile y"),
                    holding = Str("Optional item from your inventory to hold while pressing"),
                    reason = Str(ReasonDesc)
                }, "reason"),
                Run = Interact
            },
            new()
            {
                Name = "respond",
                Description = "Continue the open dialogue box, or answer a question by option number. While a story scene plays: watch it until it asks you something or ends.",
                Schema = Obj(new { option = Int("Option number for questions; omit to just continue"), reason = Str(ReasonDesc) }),
                Run = Respond
            },
            new()
            {
                Name = "close_menu",
                Description = "Close the open menu, shop, letter or dialogue. Closing a letter accepts its quest and hands over its attachments; " +
                              "closing a treasure or gift menu first takes whatever fits in your inventory (chests keep their items).",
                Schema = Obj(new { }),
                Run = CloseMenu
            },
            MenuTool(),
            FishTool(),
            CrabPotsTool(),
            new()
            {
                Name = "travel_to",
                Description = "Walk to another map through doors and exits: Home (your own house or cabin), Farm, FarmHouse, BusStop, Town, SeedShop (Pierre's), Forest (Marnie), Beach, Mountain, Mine, Saloon, Blacksmith, etc. " +
                              "You can also name a shop keeper (Pierre, Clint, Robin, Marnie, Willy, Gus: their shop) or any villager (the map they are in now). " +
                              "Places that open later in the game work the same way once you can reach them. " +
                              "Locked doors stay locked outside opening hours; the failure says when they open. " +
                              "The result also lists forage, spots to dig and other finds you passed on the way.",
                Schema = Obj(new { location = Str("Destination map name, shop keeper or villager"), reason = Str(ReasonDesc) }, "location", "reason"),
                Run = TravelTo
            },
            new()
            {
                Name = "shop_list",
                Description = "List items for sale in the open shop menu with prices.",
                Schema = Obj(new { }),
                Instant = true,
                Run = ShopList
            },
            new()
            {
                Name = "buy",
                Description = "Buy an item from the open shop menu.",
                Schema = Obj(new { item = Str("Item name as listed by shop_list"), quantity = Int("How many"), reason = Str(ReasonDesc) }, "item", "quantity", "reason"),
                Run = Buy
            },
            new()
            {
                Name = "ship",
                Description = "Put items into the farm shipping bin (walks to the bin). Shipped items are sold overnight.",
                Schema = Obj(new { item = Str("Item name"), quantity = Int("How many (default: all)"), reason = Str(ReasonDesc) }, "item", "reason"),
                Run = Ship
            },
            new()
            {
                Name = "eat",
                Description = "Eat an edible item from your inventory to restore energy.",
                Schema = Obj(new { item = Str("Item name"), reason = Str(ReasonDesc) }, "item", "reason"),
                Run = Eat
            },
            EquipTool(), SpecialOrdersTool(),
            new()
            {
                Name = "wait",
                Description = "Let game time pass (e.g. until a shop opens). At a festival, where the clock stands still, it waits until the festival moves on (the main event starts or ends) or about as long as those minutes take.",
                Schema = Obj(new { minutes = Int("Game minutes, 10-240"), reason = Str(ReasonDesc) }, "minutes", "reason"),
                Run = Wait
            },
            new()
            {
                Name = "rest",
                Description = "Lie down on your own bed to get energy and health back while game time passes (in bed the game gives about " +
                              "+14 energy per 10 minutes). Walks home first. A rest, not the night's sleep: it ends when your energy is full, " +
                              "after the minutes you give, or when someone calls you, gives you something or comes into view. go_to_bed ends the day.",
                Schema = Obj(new { minutes = Int("At most this many game minutes, 10-240 (default: until your energy is full)"), reason = Str(ReasonDesc) }, "reason"),
                Run = Rest
            },
            new()
            {
                Name = "choose_profession",
                Description = "Choose a profession: in the night a skill reaches level 5 or 10 (go_to_bed's result asks, and the night waits for you), or a choice still pending in status. It is permanent and changes what pays off, so read both options first.",
                Schema = Obj(new { option = Int("0 or 1, as numbered in status"), skill = Str("Skill name if more than one choice is pending (Farming, Fishing, Foraging, Mining, Combat)"), reason = Str(ReasonDesc) }, "option", "reason"),
                Run = ChooseProfession
            },
            new()
            {
                Name = "go_to_bed",
                Description = "Walk home to your bed and sleep. Night, and the next day, start only once every farmer is in bed; until then you lie awake in bed. Refuses until a journal (the journal tool) is written after your last action of the day. In bed, only someone talking to you (an @mention) reaches you: you hear it still lying ready for the night; go_to_bed then lies on in bed with no walk and no journal check, and any other action gets you up first. Crops grow and shipped items are sold overnight.",
                Schema = Obj(new { reason = Str(ReasonDesc) }, "reason"),
                Run = GoToBed
            }
        };
    }

    // ------------------------------------------------------------------ simple tools

    internal static IEnumerator Instant(CallContext c, string text)
    {
        c.Result = text;
        yield break;
    }

    private static IEnumerator Think(JsonElement a, CallContext c)
    {
        var text = S(a, "text").Trim();
        if (text.Length == 0)
        {
            c.Fail(Reasons.InvalidArgs, "text is empty");
            yield break;
        }
        Rt.Log.Add("think", text: text);
        Rt.Think.Thought(); // only a thought that was written opens the think gate
        c.Result = "ok";
    }

    private static IEnumerator WalkToTool(JsonElement a, CallContext c)
    {
        var target = new Point(I(a, "x", -1), I(a, "y", -1));
        if (Pathfinder.IsWalkable(Loc, target.X, target.Y) && !FarmerOn(Loc, target))
            yield return WalkTo(target, c);
        else
            yield return WalkAdjacent(target, c);
        if (c.Ok)
            c.Result = $"Arrived at ({P.TilePoint.X},{P.TilePoint.Y}).";
    }

    private static IEnumerator Wait(JsonElement a, CallContext c)
    {
        int minutes = Math.Clamp(I(a, "minutes", 30), 10, 240);
        if (FestivalNow().On) // a festival's clock stands still: game minutes never pass there
        {
            yield return FestivalWaitRun(minutes, c);
            yield break;
        }
        int start = Utility.ConvertTimeToMinutes(Game1.timeOfDay);
        int day = Game1.Date.TotalDays;
        while (Game1.Date.TotalDays == day && Utility.ConvertTimeToMinutes(Game1.timeOfDay) - start < minutes)
            yield return null;
        c.Result = $"Waited until {WorldText.FormatTime(Game1.timeOfDay)}.";
    }

    /// <summary>
    /// Walk to the farmer's own home: the FarmHouse for the host, their own cabin for a farmhand. go_to_bed and rest used to
    /// walk every farmer to the host's FarmHouse, so ฟ้า and เขียว slept in ส้ม's house (Season 1, 2026-12-03/04) and an
    /// upgrade of their own cabin would never be lived in.
    /// </summary>
    private static IEnumerator GoHome(CallContext c)
    {
        var home = Utility.getHomeOfFarmer(P);
        if (home == null) { c.Fail(Reasons.NoPath, "You have no home on this farm."); yield break; }
        if (Loc != home)
        {
            var sub = new CallContext();
            yield return TravelTo(home.NameOrUniqueName, sub);
            if (!sub.Ok) { c.Fail(sub.Reason ?? Reasons.NoPath, $"Couldn't get home: {sub.Result}"); yield break; }
            if (Loc != home) { c.Fail(Reasons.NoPath, $"Couldn't get home: ended up in {Loc.Name}."); yield break; }
        }
        c.Result = "home";
    }

    /// <summary>Lie on the bed while time passes: the game itself regenerates a multiplayer farmer standing on a bed tile.</summary>
    private static IEnumerator Rest(JsonElement a, CallContext c)
    {
        // Farmer.Update regenerates a farmer in bed only in multiplayer (and alone, the bed's question would stop the clock)
        if (!Game1.IsMultiplayer)
        {
            c.Fail(Reasons.NotReady, "Lying in bed only gives energy back while other farmers are in the game. Eat something, or go_to_bed to end the day.");
            yield break;
        }
        int minutes = Math.Clamp(I(a, "minutes", 240), 10, 240);
        var home = new CallContext();
        yield return GoHome(home);
        if (!home.Ok) { c.Fail(home.Reason ?? Reasons.NoPath, home.Result ?? "Couldn't get home."); yield break; }
        var walk = new CallContext();
        yield return WalkTo(((FarmHouse)Loc).GetPlayerBedSpot(), walk);
        if (!walk.Ok) { c.Fail(walk.Reason ?? Reasons.NoPath, $"Couldn't reach your bed: {walk.Result}"); yield break; }
        yield return Ticks(10); // the bed's question opens a moment after stepping on it
        DismissBedQuestion();

        int energy = (int)P.Stamina, health = P.health, start = Utility.ConvertTimeToMinutes(Game1.timeOfDay), day = Game1.Date.TotalDays;
        while (Game1.Date.TotalDays == day && Utility.ConvertTimeToMinutes(Game1.timeOfDay) - start < minutes
               && (P.Stamina < P.MaxStamina || P.health < P.maxHealth))
        {
            DismissBedQuestion();
            yield return null;
        }
        c.Result = $"Rested in bed until {WorldText.FormatTime(Game1.timeOfDay)}: energy {energy} → {(int)P.Stamina}/{P.MaxStamina}, " +
                   $"health {health} → {P.health}/{P.maxHealth}.";
    }

    /// <summary>Close the bed's own "Go to sleep for the night?" question (stepping onto a bed opens it): a rest is not the night's
    /// sleep, and an open box would keep every interrupt and early reply away (Perception.SafeToStop).</summary>
    private static void DismissBedQuestion()
    {
        if (Game1.activeClickableMenu is DialogueBox { isQuestion: true } box && Loc.lastQuestionKey == "Sleep")
        {
            box.closeDialogue();
            Game1.dialogueUp = false;
        }
    }

    // ------------------------------------------------------------------ movement helpers

    /// <summary>Wait until the farmer can act again (tool animations, warps, fades).</summary>
    private static IEnumerator WaitIdle(int maxTicks = 600)
    {
        for (int i = 0; i < maxTicks; i++)
        {
            if (!P.UsingTool && P.CanMove && !Game1.isWarping && !Game1.fadeToBlack && !P.isEating && Game1.activeClickableMenu == null)
                yield break;
            if (Game1.activeClickableMenu != null && !P.UsingTool && !Game1.isWarping)
                yield break; // a menu/dialogue opened: let the AI handle it
            yield return null;
        }
    }

    private static IEnumerator Ticks(int n)
    {
        for (int i = 0; i < n; i++) yield return null;
    }

    public static IEnumerator WalkTo(Point target, CallContext c)
    {
        yield return WaitIdle();
        var loc = Loc;
        var start = P.TilePoint;
        if (start == target) yield break;

        var path = new Pathfinder().FindPath(loc, start.ToVector2(), target.ToVector2());
        // The only way may be where a villager stands (Sam in his front door after a talk): walk anyway, the stuck check below
        // waits for them to step aside and names them if they don't.
        path ??= new Pathfinder().FindPathThroughVillagers(loc, start.ToVector2(), target.ToVector2());
        if (path == null)
        {
            c.Fail(Reasons.NoPath, $"No walkable path to ({target.X},{target.Y}) on {loc.Name}." + (StuckNote(loc, start) ?? LockedRoomNote(loc, start)));
            yield break;
        }
        StartWalk(loc, path);

        // Ticks count only while the world runs: a farmer held still while another AI thinks is neither slow nor stuck.
        int limit = 60 * 5 + path.Count * 40;
        int stuck = 0, replans = 0;
        var failedSteps = new HashSet<Point>();
        Point? lastFailedStep = null;
        var last = P.Position;
        var menuAtStart = Game1.activeClickableMenu;
        for (int t = 0; t < limit;)
        {
            if (Game1.currentLocation != loc) { P.controller = null; yield break; } // walked through a warp
            // Stepped onto a warp: stop pushing into it, or the game re-warps (restarting the fade) every tick.
            if (Game1.isWarping) { P.controller = null; yield break; }
            // A message that pops up mid-walk is a locked door the farmer bumped into ("not close enough to enter her room").
            // Ported from Pichaya31847/stardew-ai-agent (MIT, commit 7d4f2fe; their day 56: talk_to pushed a farmer into
            // Pierre's bedroom door for 6 real minutes).
            if (Game1.activeClickableMenu is DialogueBox { isQuestion: false } bump && !ReferenceEquals(bump, menuAtStart))
            {
                var said = (bump.getCurrentString() ?? "").Replace("\n", " ").Replace("^", " ").Trim();
                bump.closeDialogue();
                Game1.dialogueUp = false;
                P.controller = null;
                P.Halt();
                c.Fail(Reasons.NoPath, $"{LockedDoorNote} toward ({target.X},{target.Y}); stopped at ({P.TilePoint.X},{P.TilePoint.Y})." +
                                       (said.Length > 0 ? $" The door said: \"{said}\"" : ""));
                yield break;
            }
            // The game asks the farmers to be ready together (a festival's warp in co-op): the walk is over, the step was taken.
            if (Game1.activeClickableMenu is ReadyCheckDialog ready && !ReferenceEquals(ready, menuAtStart))
            {
                P.controller = null;
                P.Halt();
                c.Fail(Reasons.MenuOpen, $"Stopped at ({P.TilePoint.X},{P.TilePoint.Y}): the game is waiting for every farmer to be ready ({ready.checkName}).");
                yield break;
            }
            if (P.controller == null) break;
            if (WorldClock.Frozen) { yield return null; continue; }
            t++;
            if (Vector2.DistanceSquared(P.Position, last) < 0.01f) stuck++; else stuck = 0;
            last = P.Position;
            if (stuck > 90) // more than the 60 ticks of pushing after which the game lets a farmer through a farm animal
            {
                // Something moved into the way (villager, animal), or the farmer is wedged against a wall: re-plan from where
                // it stands around where villagers stand, up to MaxReplans times. Ported from
                // Pichaya31847/stardew-ai-agent (MIT, commit 7d4f2fe; their days 10 and 28: every walk out of Robin's house
                // stopped under Maru's locked door without moving, 21 times).
                if (++replans > MaxReplans) break;
                var failed = (P.controller as WalkController)?.NextStep;
                P.controller = null;
                P.Halt();
                if (Game1.activeClickableMenu is DialogueBox { isQuestion: false } msg) { msg.closeDialogue(); Game1.dialogueUp = false; }
                var here = P.TilePoint;
                if (failed is not Point step) break;
                lastFailedStep = step;
                // The same step failing twice is a wall, unless a villager stands on it, or half on the farmer's own tile
                // (Sam in his front door): they step aside in a while.
                bool villager = (VillagerOn(loc, step) ?? VillagerOn(loc, here)) != null;
                if (!failedSteps.Add(step) && !villager) break;

                var avoid = new HashSet<Point>(loc.characters.Select(n => n.TilePoint).Where(p => p != target && p != here));
                avoid.UnionWith(failedSteps);
                var re = new Pathfinder().FindPath(loc, here.ToVector2(), target.ToVector2(), avoid);
                stuck = 0;
                if (re == null && villager)
                {
                    // The only way is through them: walk up and wait, with the other failed steps still blocked.
                    var others = new HashSet<Point>(failedSteps);
                    others.Remove(step);
                    re = new Pathfinder().FindPathThroughVillagers(loc, here.ToVector2(), target.ToVector2(), others);
                    stuck = -200;
                }
                if (re == null || re.Count == 0) break;
                StartWalk(loc, re);
            }
            yield return null;
        }
        P.controller = null;
        P.Halt();
        if (P.TilePoint != target && Game1.currentLocation == loc)
        {
            var blocker = lastFailedStep is Point at ? VillagerOn(loc, at) ?? VillagerOn(loc, P.TilePoint) : BlockingVillager(loc, P.TilePoint);
            c.Fail(Reasons.NoPath, $"Could not reach ({target.X},{target.Y}); stopped at ({P.TilePoint.X},{P.TilePoint.Y})." +
                                   (blocker != null ? $" {blocker.displayName} is standing in the way at ({blocker.TilePoint.X},{blocker.TilePoint.Y}): wait a little, then try again."
                                    : lastFailedStep is Point wall ? $" The step onto ({wall.X},{wall.Y}) is blocked: clear what stands there or go another way." : ""));
        }
    }

    /// <summary>A villager on a tile next to <paramref name="here"/>: who a walk that stopped there is most likely blocked by.</summary>
    private static NPC? BlockingVillager(GameLocation loc, Point here) =>
        loc.characters.FirstOrDefault(n => !n.IsMonster && !n.IsInvisible && WalkMath.Steps(here, n.TilePoint) == 1);

    /// <summary>A villager whose body is on this tile, also one halfway between two tiles.</summary>
    private static NPC? VillagerOn(GameLocation loc, Point tile) =>
        loc.characters.FirstOrDefault(n => !n.IsMonster && !n.IsInvisible &&
            n.GetBoundingBox().Intersects(new Rectangle(tile.X * 64, tile.Y * 64, 64, 64)));

    /// <summary>How a walk that ran into a locked door fails.</summary>
    internal const string LockedDoorNote = "A locked door is in the way";

    /// <summary>
    /// " A locked door is in the way: ..." when a villager's bedroom door closes the area the farmer stands in, naming whose
    /// room it is and the 2 hearts it opens at; otherwise "". The stairs into SebastianRoom end at his door (Season 1 day 1).
    /// </summary>
    private static string LockedRoomNote(GameLocation loc, Point start)
    {
        if (Pathfinder.LockedDoorBeside(loc, start) is not { } door) return "";
        var owners = door.Owners.Select(n => Game1.getCharacterFromName(n) is { } npc
            ? $"{npc.displayName} (you have {P.getFriendshipHeartLevelForNPC(n)} hearts)" : n).ToArray();
        return $" {LockedDoorNote}: the door at ({door.Door.X},{door.Door.Y}) is the bedroom of {string.Join(" and ", owners)}" +
               " and opens at 2 hearts of friendship. Talk to them when they are out of their room.";
    }

    /// <summary>
    /// " You are standing on a blocked tile ..." when the farmer stands where the game lets it take no step at all (inside a
    /// wall, none of the four tiles around open), otherwise null. Nothing moves it out: the game doesn't, so neither does a
    /// walk; the day ends for it at 2:00 like for anyone who never gets home.
    /// </summary>
    internal static string? StuckNote(GameLocation loc, Point at)
    {
        if (Pathfinder.IsWalkable(loc, at.X, at.Y) || !Pathfinder.BoxedIn(loc, at)) return null;
        return $" You are standing on a blocked tile at ({at.X},{at.Y}) with no open tile beside it, so the game lets you take no " +
               "step from here and no walk can start. Nothing you do will move you; the day ends at 2:00 and you wake up at home.";
    }

    /// <summary>Times one walk re-plans after standing still for 90 running ticks.</summary>
    private const int MaxReplans = 3;

    /// <summary>
    /// Run along <paramref name="route"/> (the tiles to step on, in order) with a <see cref="WalkController"/>, opening the
    /// doors on it that this farmer may pass. An empty route starts nothing.
    /// </summary>
    internal static void StartWalk(GameLocation loc, IReadOnlyList<Vector2> route)
    {
        if (route.Count == 0) return;
        foreach (var step in route)
        {
            int sx = (int)step.X, sy = (int)step.Y;
            if (Pathfinder.CanPassDoor(loc, sx, sy, P))
                loc.openDoor(new xTile.Dimensions.Location(sx, sy), true);
        }
        var stack = new Stack<Point>();
        for (int i = route.Count - 1; i >= 0; i--) stack.Push(new Point((int)route[i].X, (int)route[i].Y));
        P.controller = new WalkController(stack, P, loc);
        P.setRunning(true, true);
    }

    /// <summary>End a walk where the farmer stands.</summary>
    internal static void StopWalk()
    {
        if (P.controller == null) return;
        P.controller = null;
        P.Halt();
    }

    /// <summary>Another farmer stands on this tile: farmers don't collide in the game, so walking there stacks them.</summary>
    private static bool FarmerOn(GameLocation loc, Point tile) =>
        Game1.getOnlineFarmers().Any(f => f != P && f.currentLocation == loc && f.TilePoint == tile);

    private static readonly Point[] Dirs = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) }; // up right down left

    /// <summary>Walk to the best tile next to target and face it.</summary>
    public static IEnumerator WalkAdjacent(Point target, CallContext c)
    {
        var loc = Loc;
        var me = P.TilePoint;
        int dist = Math.Abs(me.X - target.X) + Math.Abs(me.Y - target.Y);
        if (dist != 1)
        {
            var stands = Dirs.Select(d => new Point(target.X + d.X, target.Y + d.Y))
                .Where(n => !FarmerOn(loc, n));
            var route = new Pathfinder().FindPathToAny(loc, me.ToVector2(), stands);
            if (route == null || route.Count == 0)
            {
                c.Fail(Reasons.NoPath, $"No reachable tile next to ({target.X},{target.Y}).");
                yield break;
            }
            var end = route[route.Count - 1];
            yield return WalkTo(new Point((int)end.X, (int)end.Y), c);
            if (!c.Ok) yield break;
        }
        Face(target);
    }

    private static void Face(Point target)
    {
        var me = P.TilePoint;
        int dx = target.X - me.X, dy = target.Y - me.Y;
        int dir = Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? 1 : 3) : (dy > 0 ? 2 : 0);
        P.faceDirection(dir);
        P.FarmerSprite.StopAnimation();
    }

    // ------------------------------------------------------------------ items

    internal static int FindItem(string name, Func<Item, bool>? filter = null) => FindIn(P.Items, name, filter);

    /// <summary>Index of the item called <paramref name="name"/> (exact name first, else the first partial match), or -1.</summary>
    private static int FindIn(IList<Item> items, string name, Func<Item, bool>? filter = null)
    {
        name = name.Trim().ToLowerInvariant();
        int partial = -1;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (it == null || (filter != null && !filter(it))) continue;
            var dn = it.DisplayName.ToLowerInvariant();
            var n = it.Name.ToLowerInvariant();
            if (dn == name || n == name) return i;
            if (partial < 0 && (dn.Contains(name) || n.Contains(name))) partial = i;
        }
        return partial;
    }

    /// <summary>What an action has added to or taken from the inventory since now, for its interrupt text (CallContext.Progress).</summary>
    internal static Func<string> InventoryProgress()
    {
        var before = Snapshot();
        return () => Diff(before);
    }

    private static Dictionary<string, int> Snapshot() =>
        P.Items.Where(i => i != null).GroupBy(i => i.DisplayName).ToDictionary(g => g.Key, g => g.Sum(i => i.Stack));

    private static string Diff(Dictionary<string, int> before)
    {
        var after = Snapshot();
        var parts = new List<string>();
        foreach (var kv in after)
        {
            before.TryGetValue(kv.Key, out var b);
            if (kv.Value != b) parts.Add($"{kv.Key} {(kv.Value - b > 0 ? "+" : "")}{kv.Value - b}");
        }
        foreach (var kv in before)
            if (!after.ContainsKey(kv.Key)) parts.Add($"{kv.Key} -{kv.Value}");
        return parts.Count == 0 ? "" : "Inventory change: " + string.Join(", ", parts);
    }

    // ------------------------------------------------------------------ tool use

    private enum Target { None, Object, Clump, Tree, Grass, Dirt, Other }

    private static Target TargetAt(GameLocation loc, Point t)
    {
        var v = t.ToVector2();
        if (loc.Objects.ContainsKey(v)) return Target.Object;
        if (loc.resourceClumps.Any(rc => rc.occupiesTile(t.X, t.Y))) return Target.Clump;
        if (loc.terrainFeatures.TryGetValue(v, out var tf))
        {
            if (tf is Tree || tf is FruitTree) return Target.Tree;
            if (tf is Grass) return Target.Grass;
            if (tf is HoeDirt) return Target.Dirt;
            return Target.Other;
        }
        return Target.None;
    }

    private static IEnumerator Swing(Point target, Func<bool>? beforeSwing = null)
    {
        yield return WaitIdle();
        if (beforeSwing != null && !beforeSwing()) yield break;
        Face(target);
        P.lastClick = new Vector2(target.X * 64 + 32, target.Y * 64 + 32);
        P.BeginUsingTool();
        // An upgraded Hoe or Watering Can charges for as long as the use button is held, and no button is held here, so it
        // charged to its full area and stayed there. Let go at once, the way a tap works: one tile, at no power.
        // Ported from Pichaya31847/stardew-ai-agent (MIT, commit 2f21e41; their day 266 with a Copper Watering Can).
        if (P.CurrentTool is Hoe or WateringCan && P.CurrentTool.UpgradeLevel > 0)
        {
            for (int i = 0; i < 10 && !(P.UsingTool && P.canReleaseTool); i++) yield return null;
            P.toolPower.Value = 0;
            if (P.UsingTool && P.canReleaseTool) P.EndUsingTool();
        }
        yield return Ticks(6);
        yield return WaitIdle();
    }

    private static IEnumerator UseTool(JsonElement a, CallContext c)
    {
        var toolName = S(a, "tool");
        var tiles = TileList(a, "tiles").Take(40).ToList();
        int maxHits = Math.Clamp(I(a, "max_hits", 20), 1, 60);
        if (!ToolTargetRules.TryUntillOnly(a, out bool untillOnly))
        { c.Fail(Reasons.InvalidArgs, "untill_only must be a boolean."); yield break; }
        if (tiles.Count == 0) { c.Fail(Reasons.InvalidArgs, "No tiles given."); yield break; }

        int slot = FindItem(toolName, it => it is Tool);
        if (slot < 0) { c.Fail(Reasons.NoItem, $"You don't have a tool called \"{toolName}\". Check inventory."); yield break; }
        P.CurrentToolIndex = slot;
        var tool = (Tool)P.Items[slot];
        if (untillOnly && tool is not Pickaxe)
        { c.Fail(Reasons.InvalidArgs, "untill_only requires a pickaxe."); yield break; }
        bool repeatTool = tool is Axe || tool is Pickaxe;
        var before = Snapshot();
        var lines = new List<string>();
        var loc = Loc;
        var batch = new BatchTally();
        var felled = new HashSet<Debris>(); // what the trees felled by this call dropped
        bool CanUntillAt(Point tile) => TargetAt(loc, tile) == Target.Dirt
            && loc.terrainFeatures.TryGetValue(tile.ToVector2(), out var groundFeature) && groundFeature is HoeDirt bare
            && ToolTargetRules.CanUntill(tool is Pickaxe, bare.crop != null, loc.Objects.ContainsKey(tile.ToVector2()));

        foreach (var t in FarmRoute(tiles, tool))
        {
            if (P.Stamina <= 2)
            {
                lines.Add($"Stopped: energy too low ({(int)P.Stamina}). Eat something or go to bed.");
                batch.Stop = Reasons.LowEnergy;
                break;
            }
            if (Game1.activeClickableMenu != null) { lines.Add("Stopped: a menu/dialogue opened."); batch.Stop = Reasons.MenuOpen; break; }

            if (untillOnly && !CanUntillAt(t))
            { lines.Add($"({t.X},{t.Y}) skipped: not empty unoccupied tilled soil"); batch.Skip(Reasons.NotHere); continue; }
            var sub = new CallContext();
            yield return WalkAdjacent(t, sub);
            if (!sub.Ok) { lines.Add($"({t.X},{t.Y}) skipped: {sub.Result}"); batch.Skip(sub.Reason); continue; }
            P.CurrentToolIndex = slot;

            var (sym, label) = WorldText.Describe(loc, t.X, t.Y);
            var kind = TargetAt(loc, t);

            // The vanilla pickaxe un-tills bare HoeDirt in one swing. Check again after walking and after
            // waiting for the farmer to be idle, immediately before the swing.
            if (kind == Target.Dirt && CanUntillAt(t))
            {
                yield return Swing(t, () => Loc == loc && !Game1.isWarping && Game1.activeClickableMenu == null
                    && WalkMath.Steps(P.TilePoint, t) == 1 && P.CurrentTool is Pickaxe && CanUntillAt(t));
                bool cleared = Loc == loc && TargetAt(loc, t) == Target.None;
                lines.Add(cleared ? $"({t.X},{t.Y}) un-tilled empty soil" : $"({t.X},{t.Y}) could not un-till empty soil");
                if (cleared) batch.Done++; else batch.Skip();
                continue;
            }
            if (untillOnly)
            { lines.Add($"({t.X},{t.Y}) skipped: no longer empty unoccupied tilled soil"); batch.Skip(Reasons.NotHere); continue; }

            if (tool is WateringCan can)
            {
                bool water = loc.isWaterTile(t.X, t.Y) || loc.doesTileHaveProperty(t.X, t.Y, "Water", "Back") != null;
                if (!water && can.WaterLeft <= 0) { lines.Add($"({t.X},{t.Y}) skipped: watering can is EMPTY — refill it on a water tile (~)."); batch.Skip(); continue; }
                yield return Swing(t);
                bool wet = loc.terrainFeatures.TryGetValue(t.ToVector2(), out var tf2) && tf2 is HoeDirt hd && hd.isWatered();
                lines.Add(water ? $"({t.X},{t.Y}) refilled watering can ({can.WaterLeft}/{can.waterCanMax})" : $"({t.X},{t.Y}) watered{(wet ? "" : " (nothing to water here)")} · can {can.WaterLeft}/{can.waterCanMax}");
                if (water || wet) batch.Done++; else batch.Skip(Reasons.NotHere);
                continue;
            }

            if (tool is Hoe)
            {
                if (kind == Target.Dirt) { lines.Add($"({t.X},{t.Y}) already tilled"); batch.Done++; continue; }
                yield return Swing(t);
                var ok = loc.terrainFeatures.TryGetValue(t.ToVector2(), out var tf3) && tf3 is HoeDirt;
                lines.Add(ok ? $"({t.X},{t.Y}) tilled" : $"({t.X},{t.Y}) could not till ({label ?? sym.ToString()}) — clear it first or pick a ',' tile");
                if (ok) batch.Done++; else batch.Skip();
                continue;
            }

            if (!repeatTool)
            {
                yield return Swing(t);
                lines.Add($"({t.X},{t.Y}) used {tool.DisplayName} on {label ?? "tile"}");
                batch.Done++;
                continue;
            }

            if (kind == Target.Object && loc.Objects.TryGetValue(t.ToVector2(), out var loose) && WorldText.IsLoose(loose))
            {
                lines.Add($"({t.X},{t.Y}) {loose.DisplayName} is lying loose: no tool breaks it, pick it up with harvest");
                batch.Skip(Reasons.NotHere);
                continue;
            }
            if (kind == Target.None || kind == Target.Dirt || kind == Target.Grass)
            {
                lines.Add($"({t.X},{t.Y}) nothing for {tool.DisplayName} here ({label ?? sym.ToString()})");
                batch.Skip(Reasons.NotHere);
                continue;
            }

            int hits = 0;
            loc.terrainFeatures.TryGetValue(t.ToVector2(), out var tree);
            bool upright = Upright(tree);
            var lyingBefore = new HashSet<Debris>(loc.debris);
            while (hits < maxHits && TargetAt(loc, t) != Target.None && P.Stamina > 2 && Game1.activeClickableMenu == null)
            {
                if (upright && Falling(tree) && StumpGone(tree)) { yield return null; continue; } // the stump is gone, the trunk still falls: a swing hits nothing
                yield return Swing(t);
                hits++;
            }
            var after = TargetAt(loc, t);
            if (after == Target.None) batch.Done++;
            else batch.Skip(P.Stamina <= 2 ? Reasons.LowEnergy : Game1.activeClickableMenu != null ? Reasons.MenuOpen : kind == Target.Clump ? Reasons.NeedsUpgrade : null);
            lines.Add(after == Target.None
                ? $"({t.X},{t.Y}) {label} cleared in {hits} hits"
                : $"({t.X},{t.Y}) {label} NOT cleared after {hits} hits (still: {WorldText.Describe(loc, t.X, t.Y).label}){(kind == Target.Clump ? " — may need an upgraded tool" : "")}");
            if (upright && !Upright(tree)) yield return CollectFelled(loc, t, tree!, lyingBefore, felled);
        }

        if (!untillOnly) yield return Ticks(45); // let dropped items fly into the inventory
        var diff = Diff(before);
        var ground = LeftOnGround(loc, tiles, felled);
        c.Result = string.Join("\n", lines) + (diff.Length > 0 ? "\n" + diff : "") + (ground.Length > 0 ? "\n" + ground : "");
        batch.Apply(c, tiles.Count);
    }

    /// <summary>
    /// Drops near the worked tiles that the farmer's bag cannot take: they stay on the ground. Without this line a full bag
    /// looked like rocks that gave nothing (a farmer mined three floors and wrote that stone "just vanishes", 2026-11-05).
    /// Asked with the game's own room check, not by watching them: 45 ticks after the hit most drops are still bouncing, and
    /// a settled one gets chunksMoveTowardPlayer whether or not anyone has room (Debris.updateChunks).
    /// </summary>
    private static string LeftOnGround(GameLocation loc, List<Point> tiles, HashSet<Debris> felled)
    {
        var left = new Dictionary<string, (int count, Point at)>();
        var missed = new Dictionary<string, (int count, Point at)>(); // from a felled tree or a shaken bush, where the farmer could not get to
        foreach (var deb in loc.debris)
        {
            if (deb.player.Value != null || WorldText.DroppedItem(deb) is not { } name)
                continue;
            bool room = CanTake(Game1.player, deb), fromTree = felled.Contains(deb);
            var at = TileOf(deb);
            if (room ? !fromTree : !fromTree && !tiles.Any(t => Math.Max(Math.Abs(t.X - at.X), Math.Abs(t.Y - at.Y)) <= 3))
                continue;
            int n = deb.item?.Stack ?? deb.Chunks.Count; // an Item drop is one chunk carrying the whole stack
            var list = room ? missed : left;
            list[name] = list.TryGetValue(name, out var seen) ? (seen.count + n, seen.at) : (n, at);
        }
        static string Items(Dictionary<string, (int count, Point at)> drops) =>
            string.Join(", ", drops.Select(kv => $"{kv.Key} ×{kv.Value.count} at ({kv.Value.at.X},{kv.Value.at.Y})"));
        var lines = new List<string>();
        if (left.Count > 0)
            lines.Add($"Left on the ground, no room in your inventory: {Items(left)}. Free a slot (ship, eat, store in a chest, or trash), then walk onto them.");
        if (missed.Count > 0)
            lines.Add($"Still on the ground, out of your reach: {Items(missed)}.");
        return string.Join("\n", lines);
    }

    private static Point TileOf(Debris deb)
    {
        var p = deb.Chunks[0].position.Value;
        return new Point((int)((p.X + 32) / 64), (int)((p.Y + 32) / 64)); // the middle of the sprite, which the game measures its pickup range from
    }

    // ------------------------------------------------------------------ felled trees

    private static bool Upright(TerrainFeature? tf) => tf switch
    {
        Tree t => t.growthStage.Value >= Tree.treeStage && !t.stump.Value,
        FruitTree f => f.growthStage.Value >= FruitTree.treeStage && !f.stump.Value,
        _ => false,
    };

    private static bool Falling(TerrainFeature? tf) => tf is Tree { falling.Value: true } or FruitTree { falling.Value: true };

    private static bool StumpGone(TerrainFeature? tf) => tf is Tree { health.Value: <= -99f } or FruitTree { health.Value: <= -99f };

    /// <summary>Walks one tree's drops are worth: they lie in one heap by the stump and one by the trunk.</summary>
    private const int MaxSweepWalks = 6;

    /// <summary>
    /// Wait until a felled trunk has hit the ground (it breaks into its wood four tiles to the side) and walk up to the drops
    /// that don't reach the farmer by themselves. Only what fell since <paramref name="lyingBefore"/>, only what the bag has room
    /// for, and never onto a warp. <paramref name="felled"/> gets every one of them, so the result can name what is left.
    /// For a shaken bush there is no <paramref name="tree"/> to wait for and <paramref name="felled"/> is complete already (no
    /// <paramref name="lyingBefore"/>).
    /// </summary>
    private static IEnumerator CollectFelled(GameLocation loc, Point stump, TerrainFeature? tree, HashSet<Debris>? lyingBefore, HashSet<Debris> felled)
    {
        for (int i = 0; i < 300 && Falling(tree) && Loc == loc; i += WorldClock.Frozen ? 0 : 1) yield return null;
        for (int i = 0; i < 50; i += WorldClock.Frozen ? 0 : 1) yield return null; // the drops bounce before they lie still or fly to the farmer

        var stoodBy = new HashSet<Debris>();
        for (int walks = 0; ; walks++)
        {
            if (Loc != loc || Game1.isWarping || Game1.activeClickableMenu != null) yield break;
            foreach (var deb in loc.debris)
                if (lyingBefore?.Contains(deb) == false && WorldText.DroppedItem(deb) != null && WalkMath.Steps(TileOf(deb), stump) <= 10) felled.Add(deb);
            var lying = loc.debris.Where(d => felled.Contains(d) && lyingBefore?.Contains(d) != true && !stoodBy.Contains(d)
                                              && d.player.Value == null && CanTake(P, d)).ToList();
            var me = P.TilePoint;
            stoodBy.UnionWith(lying.Where(d => DropSweep.InReach(me, TileOf(d)))); // they fly in by themselves
            var stands = DropSweep.Stands(lying.Where(d => !stoodBy.Contains(d)).Select(TileOf));
            stands.RemoveWhere(p => WarpOn(loc, p) || FarmerOn(loc, p));
            if (stands.Count == 0 || walks >= MaxSweepWalks) yield break;
            var route = new Pathfinder().FindPathToAny(loc, me.ToVector2(), stands);
            if (route is not { Count: > 0 }) yield break;
            var walk = new CallContext();
            yield return WalkTo(route[^1].ToPoint(), walk);
            if (!walk.Ok) yield break;
            yield return Ticks(20);
        }
    }

    /// <summary>The room check Debris.updateChunks makes before a drop flies to a farmer.</summary>
    private static bool CanTake(Farmer f, Debris deb) =>
        deb.item != null ? f.couldInventoryAcceptThisItem(deb.item)
        : deb.debrisType.Value == Debris.DebrisType.RESOURCE ? f.couldInventoryAcceptThisItem(deb.itemId.Value, 1)
        : f.couldInventoryAcceptThisItem(deb.itemId.Value, 1, deb.itemQuality);

    private static IEnumerator Plant(JsonElement a, CallContext c)
    {
        var name = S(a, "item");
        var tiles = RouteOrder(TileList(a, "tiles").Take(40), P.TilePoint);
        int slot = FindItem(name, it => it is SObject);
        if (slot < 0) { c.Fail(Reasons.NoItem, $"No \"{name}\" in inventory."); yield break; }
        var loc = Loc;
        var lines = new List<string>();
        var batch = new BatchTally();

        foreach (var t in tiles)
        {
            if (P.Items[slot] == null || P.Items[slot].Stack <= 0) { lines.Add("Ran out of seeds."); batch.Stop = Reasons.NoItem; break; }
            if (!loc.terrainFeatures.TryGetValue(t.ToVector2(), out var tf) || tf is not HoeDirt dirt)
            {
                lines.Add($"({t.X},{t.Y}) not tilled soil — use the Hoe first");
                batch.Skip(Reasons.NotHere);
                continue;
            }
            var sub = new CallContext();
            yield return WalkAdjacent(t, sub);
            if (!sub.Ok) { lines.Add($"({t.X},{t.Y}) skipped: {sub.Result}"); batch.Skip(sub.Reason); continue; }

            P.CurrentToolIndex = slot;
            var item = (SObject)P.Items[slot];
            var hadCrop = dirt.crop != null;
            var hadFert = dirt.fertilizer.Value;
            Utility.tryToPlaceItem(loc, item, t.X * 64 + 32, t.Y * 64 + 32);
            yield return Ticks(8);
            bool sown = !hadCrop && dirt.crop != null;
            bool ok = sown || dirt.fertilizer.Value != hadFert;
            if (sown) Rt.Stats.CropsPlanted(1);
            if (ok)
            {
                batch.Done++;
                if (!hadCrop) Ownership.ClaimCrop(dirt, Rt.Log.Player); // fertilizer on another farmer's crop does not make it yours
            }
            else
            {
                lines.Add($"({t.X},{t.Y}) could not plant {item.DisplayName} (occupied, wrong season, or not plantable here)");
                batch.Skip(); // the game gives no way to tell occupied from wrong season, so no reason code
            }
        }
        c.Result = $"Planted {batch.Done}/{tiles.Count} tiles." + (lines.Count > 0 ? "\n" + string.Join("\n", lines) : "");
        batch.Apply(c, tiles.Count);
    }

    private static IEnumerator Harvest(JsonElement a, CallContext c)
    {
        var tiles = RouteOrder(TileList(a, "tiles").Take(40), P.TilePoint);
        var before = Snapshot();
        var loc = Loc;
        var lines = new List<string>();
        var batch = new BatchTally();
        foreach (var t in tiles)
        {
            if (Game1.activeClickableMenu != null) { lines.Add("Stopped: a menu opened (inventory full?)."); batch.Stop = Reasons.MenuOpen; break; }
            var sub = new CallContext();
            yield return WalkAdjacent(t, sub);
            if (!sub.Ok) { lines.Add($"({t.X},{t.Y}) skipped: {sub.Result}"); batch.Skip(sub.Reason); continue; }
            var (_, label) = WorldText.Describe(loc, t.X, t.Y);
            loc.checkAction(new xTile.Dimensions.Location(t.X, t.Y), Game1.viewport, P);
            yield return Ticks(20);
            yield return WaitIdle(120);
            var now = WorldText.Describe(loc, t.X, t.Y);
            lines.Add($"({t.X},{t.Y}) {label ?? "empty"} → now: {now.label ?? "empty"}");
            if (label != now.label) batch.Done++; else batch.Skip(); // the tile looks the same: nothing was picked up
        }
        yield return Ticks(30);
        var diff = Diff(before);
        c.Result = string.Join("\n", lines) + "\n" + (diff.Length > 0 ? diff : "Nothing was collected.");
        batch.Apply(c, tiles.Count);
    }

    /// <summary>True while interact presses the action button; see <see cref="JustRightClick_Prefix"/>.</summary>
    private static bool _pressingAction;

    public static void Apply(IManifest manifest)
    {
        var harmony = new Harmony(manifest.UniqueID + ".input");
        harmony.Patch(AccessTools.Method(typeof(Game1), nameof(Game1.didPlayerJustRightClick)),
            prefix: new HarmonyMethod(typeof(AgentTools), nameof(JustRightClick_Prefix)));
        harmony.Patch(AccessTools.Method(typeof(Game1), "UpdateControlInput"),
            prefix: new HarmonyMethod(typeof(WalkController), nameof(WalkController.ControlInput_Prefix)));
        harmony.Patch(AccessTools.Method(typeof(Character), nameof(Character.shouldCollideWithBuildingLayer)),
            postfix: new HarmonyMethod(typeof(WalkController), nameof(WalkController.BuildingLayer_Postfix)));
        harmony.Patch(AccessTools.Method(typeof(GameLocation), nameof(GameLocation.isCollidingPosition), new[]
            {
                typeof(Rectangle), typeof(xTile.Dimensions.Rectangle), typeof(bool), typeof(int), typeof(bool), typeof(Character),
                typeof(bool), typeof(bool), typeof(bool), typeof(bool),
            }),
            prefix: new HarmonyMethod(typeof(Pathfinder), nameof(Pathfinder.Collision_Prefix)));
    }

    /// <summary>Player chests, the shipping bin, fish ponds, bushes and furniture only answer a fresh action-button press.</summary>
    private static bool JustRightClick_Prefix(ref bool __result)
    {
        if (!_pressingAction) return true;
        __result = true;
        return false;
    }

    /// <summary>Game1.tryToCheckAt with the action button seen as just pressed.</summary>
    private static bool PressAction(Point tile)
    {
        _pressingAction = true;
        try { return Game1.tryToCheckAt(tile.ToVector2(), P); }
        finally { _pressingAction = false; }
    }

    private static Bush? BushAt(GameLocation loc, Point t) =>
        loc.largeTerrainFeatures.OfType<Bush>().FirstOrDefault(b => b.getBoundingBox().Contains(t.X * 64 + 32, t.Y * 64 + 32))
        ?? (loc.terrainFeatures.TryGetValue(t.ToVector2(), out var tf) ? tf as Bush : null);

    /// <summary>
    /// After a bush is shaken: wait for what fell, walk up to what lies out of reach and say where it went. Drops bounce for 0.6 s
    /// before they fly to a farmer, so an answer given at once left the AI guessing whether it had the berries.
    /// </summary>
    private static IEnumerator CollectShaken(GameLocation loc, Point bush, string fruit, HashSet<Debris> fell, CallContext c)
    {
        yield return CollectFelled(loc, bush, null, null, fell);
        for (int i = 0; i < 120 && Loc == loc && loc.debris.Any(d => fell.Contains(d) && CanTake(P, d)); i += WorldClock.Frozen ? 0 : 1) yield return null;
        var ground = LeftOnGround(loc, new List<Point>(), fell);
        c.Result = $"{fruit} fell from the bush. " + (ground.Length > 0 ? ground : "Nothing is left on the ground.");
    }

    /// <summary>The action button, as in Game1.pressActionButton: check the tile with the held item, or use the held item in place.</summary>
    private static IEnumerator Interact(JsonElement a, CallContext c)
    {
        var holding = S(a, "holding").Trim();
        int slot = holding.Length > 0 ? FindItem(holding) : -1;
        if (holding.Length > 0 && slot < 0) { c.Fail(Reasons.NoItem, $"No \"{holding}\" in inventory."); yield break; }
        bool atTile = Has(a, "x") && Has(a, "y");
        if (!atTile && slot < 0) { c.Fail(Reasons.InvalidArgs, "Give the tile (x, y), or holding to use an item where you stand."); yield break; }

        var before = Snapshot();
        var startLoc = Loc;
        var t = new Point(I(a, "x", -1), I(a, "y", -1));
        if (atTile)
        {
            yield return WalkBeside(t, c); // the action button reaches a corner too (a crab pot in a bend of the shore)
            if (!c.Ok) yield break;
        }
        else
            yield return WaitIdle();

        // Without holding, put away a held object so nothing gets loaded or gifted by accident.
        if (slot >= 0) P.CurrentToolIndex = slot;
        else if (P.ActiveObject != null) P.CurrentToolIndex = FirstToolSlot();
        var held = P.CurrentItem?.DisplayName;
        var was = atTile ? WorldText.Describe(Loc, t.X, t.Y).label : null;
        var bush = atTile ? BushAt(Loc, t) : null;
        var fruit = bush != null && !bush.townBush.Value && bush.readyForHarvest() && bush.inBloom() && bush.GetShakeOffItem() is { } drop
            ? ItemRegistry.GetData(drop)?.DisplayName ?? drop : null;
        var fell = new HashSet<Debris>();

        string what;
        if (atTile)
        {
            var lyingBefore = new HashSet<Debris>(Loc.debris);
            what = PressAction(t) ? $"Interacted with ({t.X},{t.Y})" : $"Nothing happened at ({t.X},{t.Y})";
            // Berries fall within the press itself, so what another farmer drops nearby later is never counted. (A Golden Walnut may
            // come a moment later, but it flies to the farmer from anywhere.)
            if (fruit != null) fell.UnionWith(Loc.debris.Where(d => !lyingBefore.Contains(d) && WorldText.DroppedItem(d) != null));
        }
        else if (P.ActiveObject is { } obj and not StardewValley.Objects.Furniture && obj.performUseAction(Loc))
        {
            // Secret notes and journal scraps open a letter but stay in the pack (#55); other usable items are consumed.
            if (obj.QualifiedItemId is not ("(O)79" or "(O)842")) P.reduceActiveItemByOne();
            what = $"Used {held}";
        }
        else
        {
            c.Fail(Reasons.NotHere, $"{held} can't be used where you stand.");
            yield break;
        }
        yield return Ticks(30);
        yield return WaitIdle(atTile ? 180 : 600);
        if (!atTile)
        {
            // After its animation a totem hides the farmer and warps after a delayed fade.
            for (int i = 0; i < 600 && (!Game1.displayFarmer || Game1.globalFade || P.freezePause > 0); i++) yield return null;
            yield return WaitIdle();
        }

        if (slot >= 0 && atTile) what += $" holding {held}";
        var shaken = new CallContext();
        if (fruit != null && Loc == startLoc && !bush!.readyForHarvest()) yield return CollectShaken(Loc, t, fruit, fell, shaken);
        else if (bush != null && fruit == null) shaken.Result = "There is nothing on this bush to shake off now.";
        var now = atTile && Loc == startLoc ? WorldText.Describe(Loc, t.X, t.Y).label : was;
        var changed = now != was ? $" Now: {now ?? "empty"}." : "";
        var moved = Loc != startLoc ? $" You are now in {Loc.Name}." : "";
        c.Result = string.Join(" ", new[] { $"{what}.{changed}{moved}", shaken.Result, Diff(before) }.Where(s => !string.IsNullOrEmpty(s)));
    }

    // talk_to lives in NpcTools.cs (TalkToNpc).

    private static int FirstToolSlot()
    {
        for (int i = 0; i < P.Items.Count; i++) if (P.Items[i] is Tool) return i;
        return 0;
    }

    private static IEnumerator Respond(JsonElement a, CallContext c)
    {
        // A story event plays and asks nothing: watch it until it does, or until it ends (StoryWatcher.cs).
        if (Rt.Story.Active && Game1.activeClickableMenu is null or DialogueBox { isQuestion: false }) { yield return Rt.Story.WaitForNext(Rt, c); yield break; }
        if (Game1.activeClickableMenu is not DialogueBox box)
        {
            c.Fail("No dialogue is open.");
            yield break;
        }
        var startText = box.getCurrentString();
        bool question = box.isQuestion;
        int option = I(a, "option", -1);
        if (question && (box.responses == null || option < 0 || option >= box.responses.Length))
        {
            c.Fail($"This is a question; pass option 0-{(box.responses?.Length ?? 1) - 1}.");
            yield break;
        }
        var answer = question ? box.responses![option].responseText : null;
        bool clicked = false;
        for (int i = 0; i < 40; i++)
        {
            if (Game1.activeClickableMenu != box) break;
            if (!box.transitioning)
            {
                if (question) box.selectedResponse = option;
                if (answer != null && !clicked) Rt.Story.Answered(Rt, answer); // a box still opening takes no answer yet
                clicked = true;
                box.receiveLeftClick(0, 0);
            }
            yield return Ticks(10);
            if (Game1.activeClickableMenu != box || box.getCurrentString() != startText || (question && clicked && box.transitioning)) break;
        }
        // an answered box still shows its options while it folds up: wait for that, or the answer looks as if it did not count
        for (int i = 0; i < 120 && question && Game1.activeClickableMenu == box && box.transitioning; i++) yield return null;
        yield return Ticks(30);
        c.Result = Game1.activeClickableMenu == null ? "Dialogue closed." : "Dialogue continued.";
    }

    private static IEnumerator CloseMenu(JsonElement a, CallContext c)
    {
        if (Game1.activeClickableMenu == null) { c.Result = "No menu open."; yield break; }
        // The box that waits for a proposal's answer comes back unless the proposal itself is cancelled, and the other
        // farmer's game has to confirm that. Ported from Pichaya31847/stardew-ai-agent (MIT, commit 464e777; their day 68:
        // 77 close_menu calls answered "closed" while the box stayed).
        if (Game1.activeClickableMenu is PendingProposalDialog waiting)
        {
            waiting.cancelProposal(P);
            for (int i = 0; i < 300 && Game1.activeClickableMenu == waiting; i++) yield return null;
            if (Game1.activeClickableMenu == waiting)
                c.Fail(Reasons.MenuOpen, "The proposal could not be withdrawn yet: the other farmer's game has not confirmed it. Try close_menu again in a moment.");
            else
                c.Result = "Proposal withdrawn. Menu closed.";
            yield break;
        }
        var notes = new List<string>();
        yield return LeaveMapView();
        if (OnMapView)
        {
            // closed now, the farmer would stay on the wrong map without the menu that can bring them back
            c.Fail(Reasons.MenuOpen, "The menu is still going back from the farm map. Try close_menu again in a moment.");
            yield break;
        }
        yield return ClaimBeforeClose(Game1.activeClickableMenu, notes);
        if (Game1.activeClickableMenu != null)
        {
            if (Game1.activeClickableMenu is DialogueBox box)
                box.closeDialogue();
            else
                Game1.activeClickableMenu.exitThisMenu();
            yield return Ticks(20);
            if (Game1.activeClickableMenu != null) Game1.exitActiveMenu();
        }
        c.Result = string.Join(" ", notes.Prepend("Menu closed."));
    }

    // ------------------------------------------------------------------ travel

    private static IEnumerator TravelTo(JsonElement a, CallContext c)
    {
        var asked = S(a, "location").Trim();
        if (IsSkullCavernName(asked)) { yield return TravelToSkullCavern(c); yield break; }
        if (asked.Equals("Home", StringComparison.OrdinalIgnoreCase))
        {
            yield return GoHome(c);
            if (c.Ok) c.Result = $"Arrived home ({Loc.Name}) at ({P.TilePoint.X},{P.TilePoint.Y}).";
            yield break;
        }
        var (dest, note) = NpcInfo.ResolvePlace(asked); // map names, shop keepers (Pierre = SeedShop), villagers (where they are now)
        var target = dest == null ? null : Game1.getLocationFromName(dest);
        if (target == null)
        {
            c.Fail(Reasons.NotFound, $"Unknown location \"{asked}\". Use a map name (Farm, Town, SeedShop...), a shop keeper's name (Pierre, Clint, Robin, Marnie, Willy, Gus) or any villager's name.");
            yield break;
        }
        if (target.Name == "Club" && !P.hasClubCard)
        {
            c.Fail(Reasons.ShopClosed, "The casino is behind the Oasis back door and the bouncer only lets in holders of the Club Card.");
            yield break;
        }
        if (target.Name == "MovieTheater" && !Game1.MasterPlayer.hasOrWillReceiveMail("ccMovieTheater"))
        {
            c.Fail(Reasons.ShopClosed, "The movie theater is not restored yet. Complete the Movie Theater bundle in the Community Center, or buy it from Joja.");
            yield break;
        }
        yield return TravelTo(target.NameOrUniqueName, c);
        if (c.Ok && !(Game1.eventUp && Game1.CurrentEvent is { isFestival: true })) c.Result = $"Arrived in {Loc.Name} at ({P.TilePoint.X},{P.TilePoint.Y}).{(note.Length > 0 ? " " + note : "")}";
    }

    /// <summary>A way out of a map: a door/building door (press action on it) or an edge warp (walk off the map).</summary>
    private record Exit(string Target, Point Tile, bool IsDoor, Warp? Warp);

    private static List<Exit> Exits(GameLocation loc)
    {
        var list = new List<Exit>();
        foreach (var kv in loc.doors.Pairs)
            list.Add(new Exit(kv.Value, kv.Key, true, null));
        foreach (var b in loc.buildings)
        {
            var inside = b.GetIndoorsName();
            if (!string.IsNullOrEmpty(inside) && b.humanDoor.Value.X >= 0)
                list.Add(new Exit(inside, b.getPointForHumanDoor(), true, null));
        }
        foreach (var w in loc.warps)
            list.Add(new Exit(w.TargetName, new Point(w.X, w.Y), false, w));
        return list;
    }

    /// <summary>Breadth-first search over maps connected by exits.</summary>
    private static List<string>? FindRoute(string from, string to)
    {
        var prev = new Dictionary<string, string> { [from] = "" };
        var queue = new Queue<string>();
        queue.Enqueue(from);
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (cur.Equals(to, StringComparison.OrdinalIgnoreCase))
            {
                var route = new List<string>();
                for (var n = cur; n != ""; n = prev[n]) route.Insert(0, n);
                return route;
            }
            var loc = Game1.getLocationFromName(cur);
            if (loc == null) continue;
            foreach (var e in Exits(loc))
            {
                if (prev.ContainsKey(e.Target) || Game1.getLocationFromName(e.Target) == null) continue;
                if (IsBackwoodsTunnel(cur, e.Target)) continue;
                prev[e.Target] = cur;
                queue.Enqueue(e.Target);
            }
            // Paid rides (bus, boat) connect maps that have no door or warp between them.
            foreach (var t in TransitTargets(cur))
            {
                if (prev.ContainsKey(t) || Game1.getLocationFromName(t) == null) continue;
                prev[t] = cur;
                queue.Enqueue(t);
            }
        }
        return null;
    }

    private static IEnumerator TravelTo(string dest, CallContext c)
    {
        yield return WaitIdle();
        var route = FindRoute(Loc.NameOrUniqueName, dest);
        if (route == null) { c.Fail(Reasons.NoPath, $"No known route from {Loc.Name} to {dest}."); yield break; }
        // Already in that corner of Backwoods: the only way out is back through the Tunnel.
        if (Loc.Name == "Backwoods" && route.Count > 1
            && !Exits(Loc).Any(e => e.Target == route[1] && ExitReachable(Loc, P.TilePoint, e))
            && Exits(Loc).Any(e => e.Target == "Tunnel" && ExitReachable(Loc, P.TilePoint, e))
            && FindRoute("Tunnel", dest) is { } viaTunnel)
            route = viaTunnel.Prepend("Backwoods").ToList();

        for (int hop = 1; hop < route.Count; hop++)
        {
            yield return WaitIdle();
            var loc = Loc;
            var next = route[hop];
            if (IsTransit(loc.Name, next))
            {
                var transit = new CallContext();
                yield return TakeTransit(next, transit);
                if (!transit.Ok) { c.Fail(transit.Reason ?? Reasons.NoPath, transit.Result); yield break; }
                if (Loc.Name != next) { c.Fail(Reasons.NoPath, $"The ride ended in {Loc.Name} instead of {next}."); yield break; }
                yield return Ticks(20);
                continue;
            }
            var me = P.TilePoint;
            var exits = Exits(loc).Where(e => e.Target == next)
                .OrderBy(e => Math.Abs(e.Tile.X - me.X) + Math.Abs(e.Tile.Y - me.Y)).ToList();
            if (exits.Count == 0) { c.Fail(Reasons.NoPath, $"No exit from {loc.Name} to {next}."); yield break; }
            // The nearest way out can sit behind a locked bedroom door, so the ways a walking route reaches come first and
            // the next one is tried when a walk fails. Ported from Pichaya31847/stardew-ai-agent (MIT, commit 7d4f2fe; their
            // day 21: a farmer walked into the bedroom door of Robin's house until bedtime).
            if (exits.Count > 1)
                exits = exits.OrderBy(e => ExitReachable(loc, me, e) ? 0 : 1).Take(MaxExitTries).ToList(); // a stable sort: nearest first within each group

            // A failure names the first way out that was walked to and why that walk failed. A warp with no tile to stand on
            // near it (Beach (67,-1) to Town, behind the rocks) is only reported when no way out could be walked to at all:
            // it used to overwrite the real reason, so a farmer stuck at Beach (29,32) read "Can't find a walkable tile near
            // the exit to Town (tried 4 ways)" instead of why the walk to (38,0) failed (Season 1 day 1).
            var exit = exits[0];
            string? walkFail = null, walkReason = null, noStand = null;
            bool went = false;
            foreach (var cand in exits)
            {
                exit = cand;
                var sub = new CallContext();
                if (exit.IsDoor)
                {
                    // Park short of an action-button door; checkAction otherwise dismounts instead of opening
                    // the door and the horse can intercept the next click from its doorway approach.
                    var d = exit.Tile;
                    if (P.mount != null)
                    {
                        var parking = new CallContext();
                        yield return ParkHorseForDoor(loc, d, parking);
                        if (!parking.Ok)
                        {
                            if (walkFail == null) { walkFail = parking.Result; walkReason = parking.Reason; }
                            continue;
                        }
                    }
                    // Stand below the door and open it on foot; the game checks opening hours/locks.
                    var stand = new Point(d.X, d.Y + 1);
                    if (Pathfinder.IsWalkable(loc, stand.X, stand.Y)) yield return WalkTo(stand, sub);
                    else yield return WalkAdjacent(d, sub);
                    if (Loc == loc)
                    {
                        if (!sub.Ok)
                        {
                            if (walkFail == null) { walkFail = $"Can't reach the door to {next}: {sub.Result}"; walkReason = sub.Reason; }
                            continue;
                        }
                        Face(d);
                        Game1.tryToCheckAt(d.ToVector2(), P);
                    }
                }
                else
                {
                    // A warp tile (mostly just off the map edge) is taken the game's way: walk onto it, or to an open tile beside it
                    // and take one step toward it, and the game's own movement warps the farmer (Farmer.MovePositionImpl). The
                    // farmer used to be put through with Game1.warpFarmer from wherever the walk ended, up to 3 tiles off and
                    // through walls (the nearest walkable tile in a 7x7 square, or within 1 tile of a walk that failed).
                    var stands = WarpStands(loc, exit.Tile);
                    if (stands.Count == 0)
                    {
                        noStand ??= $"No tile to step onto the exit to {next} at ({exit.Tile.X},{exit.Tile.Y}) from: the game lets nobody walk there.";
                        continue;
                    }
                    var from = P.TilePoint; // an earlier way out may have walked the farmer elsewhere
                    var toStand = new Pathfinder().FindPathToAny(loc, from.ToVector2(), stands);
                    var stand = toStand == null ? stands[0] : toStand.Count == 0 ? from : new Point((int)toStand[^1].X, (int)toStand[^1].Y);
                    yield return WalkTo(stand, sub);
                    // The walk itself may have touched the warp (a wide edge): a festival's ready check is the game taking it.
                    if (!WalkMath.StepAnswered(Loc != loc, Game1.isWarping, Game1.activeClickableMenu is ReadyCheckDialog))
                    {
                        if (!sub.Ok)
                        {
                            if (walkFail == null) { walkFail = $"Can't reach the exit to {next}: {sub.Result}"; walkReason = sub.Reason; }
                            continue;
                        }
                        yield return StepIntoWarp(loc, exit.Tile);
                        if (!WalkMath.StepAnswered(Loc != loc, Game1.isWarping, Game1.activeClickableMenu != null))
                        {
                            if (walkFail == null)
                            {
                                walkFail = $"Can't reach the exit to {next}: walked to ({P.TilePoint.X},{P.TilePoint.Y}) beside it at " +
                                           $"({exit.Tile.X},{exit.Tile.Y}), but the game did not let you step onto it.";
                                walkReason = Reasons.NoPath;
                            }
                            continue;
                        }
                    }
                }
                went = true;
                break;
            }
            if (!went)
            {
                c.Fail(walkReason ?? Reasons.NoPath, (walkFail ?? noStand) + (exits.Count > 1 ? $" (tried {exits.Count} ways out to {next})" : ""));
                yield break;
            }

            for (int i = 0; i < 300 && Loc == loc && Game1.activeClickableMenu is not ReadyCheckDialog; i++) yield return null;
            if (Game1.activeClickableMenu is ReadyCheckDialog { checkName: "festivalStart" })
            {
                // Co-op festivals let the farmers in only together: wait for the others a while, never answer it as a question.
                var together = new CallContext();
                yield return WaitReadyCheck($"travel_to {next}", together);
                if (!together.Ok) { c.Fail(together.Reason ?? Reasons.NotReady, $"Couldn't go from {loc.Name} to {next}: {together.Result}"); yield break; }
                for (int i = 0; i < 300 && Loc == loc; i++) yield return null;
            }
            yield return WaitIdle();
            if (Loc == loc)
            {
                var msg = Game1.activeClickableMenu != null ? WorldText.MenuState().Trim() : "the door may be locked (check opening hours)";
                c.Fail(Game1.activeClickableMenu != null ? Reasons.MenuOpen : Reasons.ShopClosed, $"Couldn't go from {loc.Name} to {next}: {NpcInfo.DoorHours(loc, exit.Tile, next)}{msg}");
                yield break;
            }
            // a cabin's Name is "Cabin" for every cabin: the route names each one by its unique name
            // Going into a festival puts the farmer in the festival's own map ("Temp"), not the town map it is held in.
            if (Game1.eventUp && Game1.CurrentEvent is { isFestival: true } && CalendarData.Today() is { } fest)
            {
                c.Result = $"You are at the {fest.Name} in {next} with the other farmers. {fest.Tip} " +
                           "talk_to villagers and booths here; festival(start) at Lewis begins the main event, festival(leave) goes home.";
                yield break;
            }
            if (Loc.Name != next && Loc.NameOrUniqueName != next) { c.Fail($"Ended up in {Loc.Name} instead of {next}."); yield break; }
            yield return Ticks(20);
        }
    }

    /// <summary>How many ways out to the next map one hop tries. A wide map edge is many warp tiles side by side.</summary>
    private const int MaxExitTries = 4;

    /// <summary>
    /// The Tunnel opens into a corner of Backwoods that is walled off from the rest of that map, so no route goes through
    /// it in either direction; the Tunnel itself is reached from the Bus Stop. Ported from Pichaya31847/stardew-ai-agent
    /// (MIT, commit 464e777; their days 58-101: 36 failed trips, one farmer shut in there until 2:00).
    /// </summary>
    private static bool IsBackwoodsTunnel(string from, string to) =>
        (from == "Tunnel" && to == "Backwoods") || (from == "Backwoods" && to == "Tunnel");

    /// <summary>Ride to a reachable parking tile outside the door's interaction range, then use the game's dismount.</summary>
    private static IEnumerator ParkHorseForDoor(GameLocation loc, Point door, CallContext c)
    {
        var from = P.TilePoint;
        var route = new Pathfinder().FindPathToAny(loc, from.ToVector2(),
            MountedPathSearch.ParkingTiles(door).Where(p => !FarmerOn(loc, p)));
        if (route is { Count: > 0 })
        {
            var end = route[^1];
            var walk = new CallContext();
            yield return WalkTo(new Point((int)end.X, (int)end.Y), walk);
        }
        if (Loc != loc || Game1.isWarping)
        {
            c.Fail(Reasons.NoPath, "The horse left this map while approaching the door.");
            yield break;
        }
        if (!MountedPathSearch.ClearOfDoor(P.TilePoint, door))
        {
            c.Fail(Reasons.NoPath, $"No safe horse parking near the door at ({door.X},{door.Y}); ride away from the doorway before dismounting.");
            yield break;
        }
        // No reachable parking tile? If we're already clear of the door, just leave the horse here
        // and walk the remaining distance. Don't run through a narrow path while mounted.
        yield return Dismount(default, c);
    }

    /// <summary>A walking route exists from <paramref name="from"/> to where this exit is used.</summary>
    private static bool ExitReachable(GameLocation loc, Point from, Exit e)
    {
        Point? goal;
        if (e.IsDoor)
        {
            if (P.mount != null)
                return new Pathfinder().FindPathToAny(loc, from.ToVector2(),
                    MountedPathSearch.ParkingTiles(e.Tile).Where(p => !FarmerOn(loc, p))) != null;
            var below = new Point(e.Tile.X, e.Tile.Y + 1);
            goal = Pathfinder.IsWalkable(loc, below.X, below.Y) ? below
                : Dirs.Select(d => new Point(e.Tile.X + d.X, e.Tile.Y + d.Y)).Where(n => Pathfinder.IsWalkable(loc, n.X, n.Y)).Cast<Point?>().FirstOrDefault();
        }
        else
            return new Pathfinder().FindPathToAny(loc, from.ToVector2(), WarpStands(loc, e.Tile)) != null;
        if (goal == null) return false;
        return goal.Value == from || new Pathfinder().FindPath(loc, from.ToVector2(), goal.Value.ToVector2()) != null;
    }

    /// <summary>Where the farmer can stand to take this warp the game's way (<see cref="WalkMath.WarpStands"/>).</summary>
    private static List<Point> WarpStands(GameLocation loc, Point warp) =>
        WalkMath.WarpStands(warp, (x, y) => Pathfinder.IsWalkable(loc, x, y) && !FarmerOn(loc, new Point(x, y)));

    /// <summary>Ticks of running world one step toward a warp may take before the game is taken to have refused it.</summary>
    private const int WarpStepTicks = 120;

    /// <summary>
    /// From a tile beside a warp (or on it), walk toward the warp tile with a <see cref="WalkController"/>: the game's own
    /// movement takes the farmer through when its next step touches the warp, as a held key would. Ends when the warp starts,
    /// or after <see cref="WarpStepTicks"/> running ticks without one (the farmer is left where it stands).
    /// </summary>
    private static IEnumerator StepIntoWarp(GameLocation loc, Point warp)
    {
        var step = new Stack<Point>();
        step.Push(warp);
        P.controller = new WalkController(step, P, loc);
        P.setRunning(true, true);
        for (int t = 0; t < WarpStepTicks;)
        {
            if (WalkMath.StepAnswered(Loc != loc, Game1.isWarping, Game1.activeClickableMenu != null)) { StopWalk(); yield break; }
            if (P.controller == null) break;
            if (!WorldClock.Frozen) t++;
            yield return null;
        }
        StopWalk();
    }

    // ------------------------------------------------------------------ shop / ship / eat

    private static IEnumerator ShopList(JsonElement a, CallContext c)
    {
        if (Game1.activeClickableMenu is not ShopMenu shop) { c.Fail(Reasons.NotHere, "No shop is open. interact with a shop counter (A tile) during opening hours first."); yield break; }
        var cur = CurrencyUnit(shop.currency);
        var sb = new StringBuilder($"Shop {shop.ShopId} — you have {ShopMenu.getPlayerCurrencyAmount(P, shop.currency)}{cur}\n");
        foreach (var s in shop.forSale)
        {
            if (!shop.itemPriceAndStock.TryGetValue(s, out var st)) continue;
            var stock = st.Stock == int.MaxValue ? "" : $" (stock {st.Stock})";
            var trade = st.TradeItem != null ? $" + {st.TradeItemCount ?? 5}x {ItemRegistry.GetData(st.TradeItem)?.DisplayName}" : "";
            var recipe = s.IsRecipe ? " [recipe: buying teaches it]" : "";
            sb.AppendLine($"  {s.DisplayName}: {st.Price}{cur}{trade}{stock}{recipe}");
        }
        c.Result = sb.ToString().TrimEnd();
    }

    private static string CurrencyUnit(int currency) => currency switch
    {
        1 => " star tokens",
        2 => " Qi coins",
        4 => " Qi gems",
        _ => "g"
    };

    /// <summary>Buys through the game's own ShopMenu.tryToPurchaseItem, so recipes are learned, trade items
    /// are consumed, purchase actions run and limited stock is synced, exactly like a click in the menu.</summary>
    private static IEnumerator Buy(JsonElement a, CallContext c)
    {
        if (Game1.activeClickableMenu is not ShopMenu shop) { c.Fail(Reasons.NotHere, "No shop is open."); yield break; }
        if (shop.readOnly) { c.Fail("This shop menu is read-only; nothing can be bought here."); yield break; }
        var name = S(a, "item").Trim().ToLowerInvariant();
        int qty = Math.Clamp(I(a, "quantity", 1), 1, 999);
        var sal = shop.forSale.FirstOrDefault(s => s.DisplayName.ToLowerInvariant() == name)
                  ?? shop.forSale.FirstOrDefault(s => s.DisplayName.ToLowerInvariant().Contains(name));
        if (sal == null || !shop.itemPriceAndStock.TryGetValue(sal, out var st)) { c.Fail(Reasons.NotFound, $"\"{name}\" is not sold here. Use shop_list."); yield break; }
        if (shop.canPurchaseCheck != null && !shop.canPurchaseCheck(shop.forSale.IndexOf(sal))) { c.Fail($"{sal.DisplayName} can't be bought right now."); yield break; }

        // Friendly pre-checks; the game's purchase would only play a "cancel" sound.
        if (sal.IsRecipe) qty = 1;
        qty = Math.Min(qty, st.Stock);
        if (qty <= 0) { c.Fail(Reasons.NoItem, $"{sal.DisplayName} is sold out."); yield break; }
        var cur = CurrencyUnit(shop.currency);
        int have = ShopMenu.getPlayerCurrencyAmount(P, shop.currency);
        if (have < st.Price * qty) { c.Fail(Reasons.NoMoney, $"Not enough money: {qty}x {sal.DisplayName} costs {st.Price * qty}{cur}, you have {have}{cur}."); yield break; }
        if (st.TradeItem != null)
        {
            int need = (st.TradeItemCount ?? 5) * qty;
            if (!shop.HasTradeItem(st.TradeItem, need)) { c.Fail(Reasons.NoItem, $"{sal.DisplayName} also needs {need}x {ItemRegistry.GetData(st.TradeItem)?.DisplayName ?? st.TradeItem}."); yield break; }
        }
        // Move the shop's held item into the inventory; whatever doesn't fit is dropped at the player's feet.
        bool dropped = false;
        void PutAwayHeld()
        {
            if (shop.heldItem is not Item held) return;
            shop.heldItem = null;
            if (P.addItemToInventory(held) is Item rest)
            {
                Game1.createItemDebris(rest, P.getStandingPosition(), P.FacingDirection);
                dropped = true;
            }
        }

        // A leftover held item (e.g. from a manual click) would be stacked onto; put it away before the space check.
        PutAwayHeld();
        var probe = sal.GetSalableInstance();
        probe.Stack = qty * sal.Stack;
        if (!sal.IsRecipe && !sal.IsInfiniteStock() && !probe.CanBuyItem(P)) { c.Fail(Reasons.InventoryFull, $"Can't buy {sal.DisplayName}: inventory is full or you can't hold it."); yield break; }

        var purchase = Rt.Helper.Reflection.GetMethod(shop, "tryToPurchaseItem");
        int maxChunk = Math.Max(1, sal.GetSalableInstance().maximumStackSize());
        int bought = 0, spent = 0;
        while (bought < qty)
        {
            int n = Math.Min(qty - bought, maxChunk);
            int before = ShopMenu.getPlayerCurrencyAmount(P, shop.currency), stockBefore = st.Stock;
            bool soldOut = purchase.Invoke<bool>(sal, null, n, 0, 0);
            int paid = before - ShopMenu.getPlayerCurrencyAmount(P, shop.currency);
            if (soldOut)
            {
                // Same bookkeeping the menu does after a click that empties the stock.
                shop.itemPriceAndStock.Remove(sal);
                shop.forSale.Remove(sal);
            }
            // Free items charge nothing: count them only if something visibly happened.
            bool got = paid > 0 || shop.heldItem != null || st.Stock < stockBefore ||
                       (sal.IsRecipe && sal is Item r && (P.cookingRecipes.ContainsKey(r.BaseName) || P.craftingRecipes.ContainsKey(r.BaseName)));
            PutAwayHeld();
            if (!got) break;
            bought += n;
            spent += paid;
            if (soldOut || Game1.activeClickableMenu != shop) break;
        }
        yield return Ticks(10);

        if (bought == 0) { c.Fail($"The shop refused to sell {sal.DisplayName}."); yield break; }
        var left = $"Money left {ShopMenu.getPlayerCurrencyAmount(P, shop.currency)}{cur}.";
        if (sal.IsRecipe)
        {
            var key = (sal as Item)?.BaseName ?? sal.Name;
            bool known = P.cookingRecipes.ContainsKey(key) || P.craftingRecipes.ContainsKey(key);
            c.Result = known ? $"Learned recipe: {key} for {spent}{cur}. {left}" : $"Paid {spent}{cur} for {sal.DisplayName}, but the recipe is not in your recipe list. {left}";
            yield break;
        }
        var note = dropped ? " Inventory was full: the rest was dropped at your feet." : "";
        c.Result = $"Bought {bought * sal.Stack}x {sal.DisplayName} for {spent}{cur}.{note} {left}";
    }

    private static IEnumerator Ship(JsonElement a, CallContext c)
    {
        if (Loc is not Farm farm) { c.Fail(Reasons.NotHere, "The shipping bin is on the Farm. travel_to Farm first."); yield break; }
        var bin = farm.buildings.FirstOrDefault(b => b.buildingType.Value == "Shipping Bin");
        if (bin == null) { c.Fail(Reasons.NotFound, "No shipping bin found."); yield break; }
        var name = S(a, "item");
        int slot = FindItem(name);
        if (slot < 0) { c.Fail(Reasons.NoItem, $"No \"{name}\" in inventory."); yield break; }
        var item = P.Items[slot];
        if (item is Tool || !item.canBeShipped()) { c.Fail($"{item.DisplayName} can't be shipped."); yield break; }

        var binTile = new Point(bin.tileX.Value, bin.tileY.Value);
        var sub = new CallContext();
        yield return WalkAdjacent(binTile, sub);
        if (!sub.Ok) yield return WalkAdjacent(new Point(binTile.X + 1, binTile.Y), sub = new CallContext());
        if (!sub.Ok) { c.Fail(sub.Reason ?? Reasons.NoPath, $"Can't reach the shipping bin: {sub.Result}"); yield break; }

        int qty = Has(a, "quantity") ? Math.Clamp(I(a, "quantity", item.Stack), 1, item.Stack) : item.Stack;
        var toShip = item.getOne();
        toShip.Stack = qty;
        item.Stack -= qty;
        if (item.Stack <= 0) P.Items[slot] = null;
        farm.getShippingBin(P).Add(toShip);
        farm.lastItemShipped = toShip;
        farm.showShipment(toShip, false);
        yield return Ticks(20);
        int value = toShip.sellToStorePrice() * qty;
        c.Result = $"Shipped {qty}x {toShip.DisplayName} (worth about {value}g, paid overnight).";
    }

    private static IEnumerator Eat(JsonElement a, CallContext c)
    {
        var name = S(a, "item");
        int slot = FindItem(name, it => it is SObject o && o.Edibility > -300);
        if (slot < 0) { c.Fail(Reasons.NoItem, $"No edible \"{name}\" in inventory."); yield break; }
        yield return WaitIdle();
        var before = (int)P.Stamina;
        var itemName = P.Items[slot].DisplayName;
        yield return EatSlot(slot);
        c.Result = $"Ate {itemName}: energy {before} → {(int)P.Stamina}.";
    }

    /// <summary>Eat the item in a slot with the game's own <c>Farmer.eatHeldObject</c> and wait for the animation to end (shared by eat and fight's eat_below).</summary>
    internal static IEnumerator EatSlot(int slot)
    {
        P.CurrentToolIndex = slot;
        // eatHeldObject eats the last item picked up, not the held slot: right after a catch it ate that fish and left a 0 stack
        P.mostRecentlyGrabbedItem = P.Items[slot];
        P.eatHeldObject();
        yield return Ticks(30);
        for (int i = 0; i < 400 && P.isEating; i++) yield return null;
        yield return WaitIdle();
    }

    // ------------------------------------------------------------------ sleep

    /// <summary>Press OK on the end-of-day shipping screen once. okClicked restarts the 800 ms outro fade,
    /// so clicking again during the outro (two clickers a second apart) keeps the menu open forever.</summary>
    public static void ClickShippingOk(ShippingMenu sm)
    {
        if (!Rt.Helper.Reflection.GetField<bool>(sm, "outro").GetValue())
            Rt.Helper.Reflection.GetMethod(sm, "okClicked").Invoke();
    }

    private static IEnumerator ChooseProfession(JsonElement a, CallContext c)
    {
        if (Professions.Asked(Rt) is { } night)
        {
            yield return ChooseAtNight(a, c, night);
            yield break;
        }
        var pending = Rt.PendingProfessions;
        if (pending.Count == 0) { c.Fail("No profession choice is pending. They come with skill levels 5 and 10."); yield break; }
        var skillName = S(a, "skill");
        Point choice;
        if (skillName.Length > 0)
        {
            int skill = Professions.SkillIndex(skillName);
            var match = pending.Where(p => p.X == skill).OrderBy(p => p.Y).ToList();
            if (match.Count == 0) { c.Fail($"No pending choice for \"{skillName}\". Pending: {string.Join(", ", pending.Select(p => $"{Professions.SkillName(p.X)} {p.Y}"))}."); yield break; }
            choice = match[0];
        }
        else choice = pending.OrderBy(p => p.Y).First();
        var text = Professions.Choose(Rt, P, choice, I(a, "option", -1), out var err);
        if (text == null) { c.Fail(err); yield break; }
        Rt.Log.Add("system", text: $"Profession chosen: {text}");
        c.Result = text;
    }

    /// <summary>The chooser the night waits at: make the choice, then sleep on until the morning (or the next choice), as go_to_bed would have.</summary>
    private static IEnumerator ChooseAtNight(JsonElement a, CallContext c, Professions.NightChoice night)
    {
        var asked = $"{Professions.SkillName(night.Choice.X)} {night.Choice.Y}";
        var skill = S(a, "skill");
        if (skill.Length > 0 && Professions.SkillIndex(skill) != night.Choice.X) { c.Fail($"The night asks about {asked}, not \"{skill}\"."); yield break; }
        var text = Professions.Choose(Rt, P, night.Choice, I(a, "option", -1), out var err);
        if (text == null) { c.Fail(err); yield break; }
        Rt.Log.Add("system", text: $"Profession chosen: {text}");
        Professions.Close(night.Menu, Rt);

        var sleep = new CallContext();
        Rt.SleepsOn = true;
        try { yield return SleepUntilMorning(sleep, night.MoneyBefore, night.DayBefore); }
        finally { Rt.SleepsOn = false; }
        // the choice is made whatever the rest of the night does
        c.Result = text + "\n" + sleep.Result;
    }

    /// <summary>Walk home to the bed and ask to sleep (the sleep ready check opens). <paramref name="first"/>: tonight's first time,
    /// which also takes the morning briefing's snapshot and starts the sleep stats.</summary>
    private static IEnumerator LieDown(CallContext c, bool first)
    {
        // A menu left open (a shop after a failed buy) would block the walk home and hold the others' sleep check.
        if (Game1.activeClickableMenu != null)
            yield return CloseMenu(default, new CallContext());

        var home = new CallContext();
        yield return GoHome(home);
        if (!home.Ok) { c.Fail(home.Reason ?? Reasons.NoPath, home.Result ?? "Couldn't get home."); yield break; }
        var house = (FarmHouse)Loc;
        var spot = house.GetPlayerBedSpot();
        var walk = new CallContext();
        yield return WalkTo(spot, walk);
        if (Game1.activeClickableMenu is DialogueBox db)
            db.closeDialogue();
        else if (Game1.activeClickableMenu != null)
            Game1.exitActiveMenu();
        Game1.dialogueUp = false;
        if (first)
            Briefing.CaptureForSleep();
        P.isInBed.Value = true;
        if (first)
            Rt.Stats.OnSleepStart();
        house.answerDialogueAction("Sleep_Yes", Array.Empty<string>());
        Rt.Log.Add("system", text: "Sleeping...");
        c.Result = "In bed";
    }

    private static IEnumerator GoToBed(JsonElement a, CallContext c)
    {
        // Still lying ready for the night (someone talked to it and it lies on, SleepRules): no walk, no checks, back to waiting.
        bool stillInBed = Perception.SleepCheckCancelable() && P.isInBed.Value;
        if (stillInBed)
        {
            Rt.Log.Add("system", text: "Lying on in bed, still ready for the night");
            yield return SleepUntilMorning(c, P.Money, Game1.Date.TotalDays);
            yield break;
        }

        // A journal written after the farmer's last action of the day (BedJournal.cs); the refusal hands over the day's real
        // record so the diary is written from the log, not from memory (Season 1: a diary had ส้ม at the egg festival).
        if (Rt.Bed.Refusal(AgentLog.FarmDay, Rt.Log.HasJournal(AgentLog.FarmDay)) is { } notYet)
        {
            var record = Rt.Log.DayRecord(AgentLog.FarmDay);
            c.Fail(Reasons.NotReady, notYet + (record.Length > 0
                ? "\nWhat you did today, from the game's log:\n" + record
                : "\nThe game's log has nothing done by you today."));
            yield break;
        }

        // Bed before 17:00 is a choice: once a day the farmer gets the facts of that choice, and rest as the way to get energy back
        // without ending the day, then confirms it. It used to ask only with energy to spare, so a farmer worn out by 10:50 went
        // straight to bed (Season 1 day 1, เขียว at 58/270); user 2026-12-04 lifted the 2026-12-03 facts-only rule for this.
        if (Game1.timeOfDay < 1700 && Rt.EarlyBedDay != AgentLog.FarmDay)
        {
            Rt.EarlyBedDay = AgentLog.FarmDay;
            c.Fail(Reasons.NotReady, $"It is {WorldText.FormatTime(Game1.timeOfDay)} and your energy is {(int)P.Stamina}/{P.MaxStamina}. " +
                                     "The day runs until 2:00 AM, and night starts only when every farmer is in bed: until then you lie awake in bed. " +
                                     "rest lies down on your bed and gives energy back without ending the day. " +
                                     "Call go_to_bed again to go to bed now.");
            yield break;
        }

        int moneyBefore = P.Money;
        Professions.ResolveDefaults(Rt, P, "not chosen before bed");
        Naming.ResolveDefaults(Rt, "not named before bed");
        var lie = new CallContext();
        yield return LieDown(lie, first: true);
        if (!lie.Ok) { c.Fail(lie.Reason ?? Reasons.NoPath, lie.Result ?? "Couldn't get to bed."); yield break; }
        yield return SleepUntilMorning(c, moneyBefore, Game1.Date.TotalDays);
    }

    /// <summary>In bed and ready for the night: wait for the new day, clicking through the end-of-day screens.</summary>
    private static IEnumerator SleepUntilMorning(CallContext c, int moneyBefore, int dayBefore)
    {
        // Wait for the new day; click through end-of-day screens.
        var menuWatch = new UnknownMenuWatch(); // an unexpected menu open for 10 s is closed (RunControl.cs)
        int outOfBed = 0;
        try
        {
            // An early sleeper waits out the others' whole day (about 15 running minutes up to 2:00 AM): giving up after 5 got it
            // out of bed for good once its session had ended (day 9). An hour of running time is only a safety net.
            for (int t = 0; t < 60 * 60 * 60; t++)
            {
                // Woken up into a story scene: the night is over, and the next session's AI watches it and answers what it asks.
                if (Rt.Story.Holds && Game1.Date.TotalDays > dayBefore) break;
                menuWatch.Tick(Rt);
                switch (Game1.activeClickableMenu)
                {
                    case ShippingMenu sm when t % 60 == 0:
                        ClickShippingOk(sm);
                        break;
                    case LevelUpMenu { isActive: true, isProfessionChooser: false } lm when t % 60 == 0:
                        lm.okButtonClicked();
                        break;
                }
                // A question or a naming box in the night (a child): hand it to the AI instead of waiting on it (#53). An AI already
                // told its day is over (ReplyDeadline) has gone and can't answer: the night answers for it.
                // (A profession it can't be asked about is kept for the morning: Professions.WatchNight.)
                if (t > 30 && Rt.CurrentCall?.Answered == true)
                    AnswerNightAlone(Rt, t);
                else if (Professions.Ask(c, Rt, dayBefore, moneyBefore))
                    yield break;
                else if (t > 30 && (Romance.NightQuestion(c, Rt, t) || Naming.NightPrompt(c)))
                    yield break;
                if (Game1.Date.TotalDays > dayBefore && Context.IsWorldReady && Game1.activeClickableMenu == null && !Game1.fadeToBlack && !Game1.newDay && P.CanMove)
                    break;
                // Pulled out of bed by something else (a town cutscene took a sleeper away on day 7): lie down again.
                bool up = Game1.Date.TotalDays == dayBefore && !P.isInBed.Value && Game1.activeClickableMenu == null && !Game1.eventUp &&
                          !Game1.fadeToBlack && !Game1.newDay && !Game1.isWarping && P.CanMove;
                outOfBed = up ? outOfBed + 1 : 0;
                if (outOfBed > 120)
                {
                    outOfBed = 0;
                    Rt.Log.Add("system", text: $"Out of bed at {Loc.Name}: going back to bed");
                    yield return LieDown(new CallContext(), first: false);
                }
                yield return null;
            }
            yield return Ticks(60);
        }
        finally
        {
            // Ended while waiting for the others: to lie on in bed (a woken sleeper's go_to_bed, SleepRules), the ready check stays
            // open; otherwise the farmer gets up the way the ready check's Cancel button does it. Never once the night has begun
            // (the check is no longer cancelable then).
            if (Game1.activeClickableMenu is ReadyCheckDialog { checkName: "sleep" } check && check.isCancelable() && !Rt.StayInBed)
            {
                check.cancel();
                Briefing.Unseal();
                Rt.Stats.OnSleepCancelled();
                Rt.Log.Add("system", text: "Got out of bed");
            }
            Rt.StayInBed = false;
        }

        if (Game1.Date.TotalDays <= dayBefore) { Briefing.Unseal(); c.Fail("Tried to sleep but the day did not change."); yield break; }
        Rt.Log.Add("system", text: $"New day: farm day {AgentLog.FarmDay}");
        c.Result = $"Good morning! It's now farm day {AgentLog.FarmDay}. Money {moneyBefore}g → {P.Money}g (shipping income {P.Money - moneyBefore}g). Your day is over — stop here.";
    }

    /// <summary>The night of a farmer whose AI was already told its day is over: a naming box gets a random name and a question
    /// the game's last answer ("No" comes last), so the night never waits on an AI that has gone.</summary>
    private static void AnswerNightAlone(AgentRuntime rt, int tick)
    {
        switch (Game1.activeClickableMenu)
        {
            case NamingMenu nm:
                Naming.AutoName(rt, nm, "its day was already over");
                break;
            case DialogueBox { isQuestion: true } box when box.responses?.Length > 0:
                if (tick % 90 != 0 || box.transitioning) break;
                box.selectedResponse = box.responses.Length - 1;
                rt.Log.Add("system", text: $"Night question answered \"{box.responses[^1].responseText}\": its day was already over");
                box.receiveLeftClick(0, 0);
                break;
            default:
                Romance.NightQuestion(new CallContext(), rt, tick); // a text-only box is read out to the log and clicked through
                break;
        }
    }
}
