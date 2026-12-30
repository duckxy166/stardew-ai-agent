using Microsoft.Xna.Framework;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace StardewMCP.Agent;

/// <summary>
/// Test hooks for runner/smoke.py, served at POST /api/debug/{op} only when
/// ModConfig.EnableDebugApi is true. They are deliberately not MCP tools, so the player AI
/// never sees them. Each op runs on the game thread through the normal AgentRuntime queue.
/// </summary>
public static class DebugApi
{
    private static string? _pendingLoad;
    private static CharacterSetup.NewFarmSpec? _pendingNewFarm;
    private static bool _exiting;
    private static int _titleTicks;
    private static int _hangSeconds;

    private static string S(JsonElement a, string name, string def = "") =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? def : def;

    private static int I(JsonElement a, string name, int def) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : def;

    private static bool Has(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number;

    private static bool? B(JsonElement a, string name) =>
        a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : null;

    public static Dictionary<string, ToolDef> All()
    {
        ToolDef Op(string name, ToolRunner run, bool needsWorld = true) =>
            new() { Name = name, Description = "debug", Schema = new { }, Instant = true, NeedsWorld = needsWorld, AppendStatus = false, Mail = false, Run = run };

        return new[]
        {
            Op("warp", Warp),
            Op("set_time", SetTime),
            Op("ready_checks", ReadyChecks),
            Op("cinematic", CinematicOp, needsWorld: false),
            Op("face", Face),
            Op("hide", Hide),
            Op("camera", Camera),
            Op("add_item", AddItem),
            Op("clear_items", ClearItems),
            Op("set_money", SetMoney),
            Op("add_mail", AddMail),
            Op("mail_received", AddMailReceived),
            Op("set_power", SetPower),
            Op("set_club_coins", SetClubCoins),
            Op("set_walnuts", SetWalnuts),
            Op("set_bus_ready", SetBusReady),
            Op("set_skill", SetSkill),
            Op("set_health", SetHealth),
            Op("set_stamina", SetStamina),
            Op("open_shop", OpenShop),
            Op("place_object", PlaceObject),
            Op("set_mine_level", SetMineLevel),
            Op("separate_wallets", SeparateWallets),
            Op("makeover", Makeover),
            Op("look", LookOp),
            Op("portrait", Portrait),
            Op("catalog", Catalog),
            Op("walk_area", WalkArea),
            Op("set_look", SetLook),
            Op("look_options", LookOptions),
            Op("set_pet", SetPet),
            Op("set_friendship", RomanceDebug.SetFriendship),
            Op("open_naming", RomanceDebug.OpenNaming),
            Op("last_named", RomanceDebug.LastNamed),
            Op("resolve_naming", RomanceDebug.ResolveNaming),
            Op("load_save", LoadSave, needsWorld: false),
            Op("new_farm", NewFarm, needsWorld: false),
            Op("build_cabins", BuildCabins),
            Op("starting_cabins", StartingCabins),
            Op("save", SaveNow),
            Op("place_chest", PlaceChest),
            Op("grow_crops", GrowCrops),
            Op("capture", Capture, needsWorld: false),
            Op("chat_log", ChatLog),
            Op("disconnect", Disconnect),
            Op("hang", Hang, needsWorld: false),
            Op("perception", PerceptionOp),
            Op("set_display", SetDisplay),
            Op("place_npc", PlaceNpc),
            Op("play_event", PlayEvent),
            Op("play_scenes", PlayScenes),
        }.ToDictionary(t => t.Name);
    }

    // ------------------------------------------------------------------ ops

    private static IEnumerator Warp(JsonElement a, CallContext c)
    {
        var name = S(a, "location");
        if (Game1.getLocationFromName(name) == null) { c.Fail($"Unknown location \"{name}\""); yield break; }
        int x = I(a, "x", 0), y = I(a, "y", 0);

        if (Game1.activeClickableMenu != null) Game1.exitActiveMenu();
        Game1.warpFarmer(name, x, y, false);
        for (int i = 0; i < 600 && (Game1.isWarping || Game1.fadeToBlack || Game1.currentLocation?.Name != name); i++)
            yield return null;
        if (Game1.currentLocation?.Name != name) { c.Fail($"Warp to {name} did not finish"); yield break; }
        yield return null;
        c.Result = $"Warped to {name} ({Game1.player.TilePoint.X},{Game1.player.TilePoint.Y})";
    }

    /// <summary>Trailer shots: while on, every screen draws no HUD, no farmer names, no chat and no mod panel (ModEntry ticks it).</summary>
    public static bool Cinematic { get; private set; }

    private static IEnumerator CinematicOp(JsonElement a, CallContext c)
    {
        Cinematic = B(a, "on") ?? !Cinematic;
        if (!Cinematic) Game1.displayHUD = true;
        c.Result = $"Cinematic mode {(Cinematic ? "on: no HUD, names, chat or panel on any screen" : "off")}.";
        yield break;
    }

    /// <summary>Hide or show this seat's farmer (on: true hides it), e.g. for a clean background plate of a trailer shot.</summary>
    private static IEnumerator Hide(JsonElement a, CallContext c)
    {
        bool on = B(a, "on") ?? true;
        Game1.player.hidden.Value = on;
        c.Result = on ? "Hidden." : "Shown.";
        yield break;
    }

    /// <summary>The screen whose camera is locked, and the top-left pixel it is held at (ModEntry re-applies it every tick).</summary>
    public static (int Screen, int X, int Y)? CameraLock { get; private set; }

    /// <summary>Lock this screen's camera with its top-left at pixel (x, y) of the map (off: true lets it follow the farmer again).</summary>
    private static IEnumerator Camera(JsonElement a, CallContext c)
    {
        if (B(a, "off") == true)
        {
            CameraLock = null;
            Game1.viewportFreeze = false;
            c.Result = "Camera follows the farmer again.";
            yield break;
        }
        CameraLock = (Context.ScreenId, I(a, "x", Game1.viewport.X), I(a, "y", Game1.viewport.Y));
        ApplyCameraLock();
        c.Result = $"Camera locked at ({CameraLock.Value.X},{CameraLock.Value.Y}), view {Game1.viewport.Width}x{Game1.viewport.Height}.";
        yield break;
    }

    public static void ApplyCameraLock()
    {
        if (CameraLock is not { } cam || cam.Screen != Context.ScreenId) return;
        Game1.viewportFreeze = true;
        Game1.viewport.X = cam.X;
        Game1.viewport.Y = cam.Y;
    }

    /// <summary>Turn this seat's farmer: dir 0 up, 1 right, 2 down (toward the camera), 3 left.</summary>
    private static IEnumerator Face(JsonElement a, CallContext c)
    {
        int dir = Math.Clamp(I(a, "dir", 2), 0, 3);
        Game1.player.Halt();
        Game1.player.faceDirection(dir);
        c.Result = $"Facing {dir}.";
        yield break;
    }

    /// <summary>The game's open co-op ready checks on this screen: name, ready/required, and on the host the farmers each
    /// waits for ("everyone" when the game counts every farmer online). The camera farmer must never be listed.</summary>
    private static IEnumerator ReadyChecks(JsonElement a, CallContext c)
    {
        var cameras = Players.CameraFarmerIds();
        string Who(HashSet<long> ids) => ids.Count == 0 ? "everyone" :
            string.Join("+", ids.Select(id => (Game1.GetPlayer(id)?.Name ?? id.ToString()) + (cameras.Contains(id) ? "(camera!)" : "")));
        c.Result = "open: " + string.Join(", ", Bedtime.OpenChecks().Select(k =>
                       $"{k.name} {Game1.netReady.GetNumberReady(k.name)}/{Game1.netReady.GetNumberRequired(k.name)}" +
                       (Context.IsMainPlayer ? $" [{Who(k.required)}]" : ""))) +
                   $"; camera: {string.Join("+", cameras.Select(id => Game1.GetPlayer(id)?.Name))}" +
                   $"; menu: {(Game1.activeClickableMenu is StardewValley.Menus.ReadyCheckDialog r ? r.checkName : "none")}";
        yield break;
    }

    private static IEnumerator SetTime(JsonElement a, CallContext c)
    {
        int t = I(a, "time", -1);
        if (t < 600 || t > 2600 || t % 10 != 0 || t % 100 >= 60) { c.Fail("time must be HHMM in 600..2600 (e.g. 900, 1830)"); yield break; }
        Game1.timeOfDay = t;
        c.Result = $"Time set to {WorldText.FormatTime(t)}";
    }

    private static IEnumerator ClearItems(JsonElement a, CallContext c)
    {
        var items = Game1.player.Items;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is StardewValley.Tools.Axe or StardewValley.Tools.Hoe or StardewValley.Tools.Pickaxe or StardewValley.Tools.WateringCan or StardewValley.Tools.MeleeWeapon)
                continue;
            items[i] = null;
        }

        var farm = Game1.getFarm();
        if (farm != null)
        {
            var allDirt = farm.terrainFeatures.Pairs
                .Where(kv => kv.Value is StardewValley.TerrainFeatures.HoeDirt)
                .Select(kv => kv.Key).ToList();
            foreach (var pos in allDirt) farm.terrainFeatures.Remove(pos);

            var toRemove = farm.Objects.Pairs
                .Where(kv => kv.Value is StardewValley.Objects.Chest or StardewValley.Object { Name: "Furnace" or "Wood Fence" }
                             || (Math.Abs(kv.Key.X - 64) <= 8 && Math.Abs(kv.Key.Y - 17) <= 6 && kv.Value is StardewValley.Object { IsSpawnedObject: true }))
                .Select(kv => kv.Key).ToList();
            foreach (var pos in toRemove) farm.Objects.Remove(pos);
        }

        c.Result = "Pack cleared (starter tools kept, farm clutter cleaned)";
        yield break;
    }

    private static IEnumerator AddItem(JsonElement a, CallContext c)
    {
        var id = S(a, "id").Trim();
        int qty = Math.Max(1, I(a, "qty", 1));
        if (id.Length == 0) { c.Fail("id is required (e.g. \"(O)472\" or \"472\")"); yield break; }
        if (!id.StartsWith("(")) id = "(O)" + id;

        Item? item;
        try { item = ItemRegistry.Create(id, qty); }
        catch (Exception ex) { c.Fail($"Cannot create {id}: {ex.Message}"); yield break; }
        if (item == null) { c.Fail($"Cannot create {id}"); yield break; }

        if (Has(a, "quality")) item.Quality = Math.Clamp(I(a, "quality", 0), 0, 4);
        if (!Game1.player.addItemToInventoryBool(item)) { c.Fail("Inventory is full"); yield break; }
        c.Result = $"Added {qty} x {item.DisplayName}";
        yield break;
    }

    private static IEnumerator SetMoney(JsonElement a, CallContext c)
    {
        if (!Has(a, "n")) { c.Fail("n is required"); yield break; }
        Game1.player.Money = Math.Max(0, I(a, "n", 0));
        c.Result = $"Money set to {Game1.player.Money}g";
        yield break;
    }

    /// <summary>Put a letter in the mailbox (any id works for the briefing and footer checks; opening it needs a real Data/Mail id).</summary>
    private static IEnumerator AddMail(JsonElement a, CallContext c)
    {
        var id = S(a, "id").Trim();
        if (id.Length == 0) { c.Fail("id is required (a mail id, e.g. \"smoke_letter\")"); yield break; }
        Game1.player.mailbox.Add(id);
        c.Result = $"Mailbox now holds {Game1.player.mailbox.Count} letter(s)";
        yield break;
    }

    /// <summary>Add a mail flag (a world flag such as ccVault or willyBoatFixed) for late-game smoke setup (#55).</summary>
    private static IEnumerator AddMailReceived(JsonElement a, CallContext c)
    {
        var id = S(a, "id").Trim();
        if (id.Length == 0) { c.Fail("id is required (a mail flag, e.g. \"ccVault\")"); yield break; }
        Game1.MasterPlayer.mailReceived.Add(id);
        Game1.player.mailReceived.Add(id);
        if (id.Equals("willyBoatFixed", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var flag in new[] { "willyBoatTicketMachine", "willyBoatHull", "willyBoatAnchor" })
            {
                Game1.MasterPlayer.mailReceived.Add(flag);
                Game1.player.mailReceived.Add(flag);
            }
        }
        c.Result = $"Mail flag {id} set";
        yield break;
    }

    /// <summary>Turn on a late-game power (skull_key, club_card, magnifying_glass) for smoke setup (#55).</summary>
    private static IEnumerator SetPower(JsonElement a, CallContext c)
    {
        var name = S(a, "name").Trim().ToLowerInvariant().Replace(" ", "_");
        bool on = I(a, "on", 1) != 0;
        switch (name)
        {
            case "skull_key": Game1.player.hasSkullKey = on; break;
            case "club_card": Game1.player.hasClubCard = on; break;
            case "magnifying_glass": Game1.player.hasMagnifyingGlass = on; break;
            default: c.Fail("name must be skull_key, club_card or magnifying_glass"); yield break;
        }
        c.Result = $"{name} {(on ? "on" : "off")}";
        yield break;
    }

    private static IEnumerator SetClubCoins(JsonElement a, CallContext c)
    {
        if (!Has(a, "n")) { c.Fail("n is required"); yield break; }
        Game1.player.clubCoins = Math.Max(0, I(a, "n", 0));
        c.Result = $"Qi coins set to {Game1.player.clubCoins}";
        yield break;
    }

    private static IEnumerator SetWalnuts(JsonElement a, CallContext c)
    {
        if (!Has(a, "n")) { c.Fail("n is required"); yield break; }
        int found = Math.Clamp(I(a, "n", 0), 0, 130);
        Game1.netWorldState.Value.GoldenWalnutsFound = found;
        Game1.netWorldState.Value.GoldenWalnuts = found;
        c.Result = $"Golden walnuts set to {found}/130";
        yield break;
    }

    /// <summary>Let the bus run without waiting for Pam's schedule (for smoke cases only).</summary>
    private static IEnumerator SetBusReady(JsonElement a, CallContext c)
    {
        Game1.netWorldState.Value.canDriveYourselfToday.Value = true;
        c.Result = "The bus can be driven now";
        yield break;
    }

    /// <summary>Open a shop by id even when its owner is away (set_time does not move NPCs).</summary>
    private static IEnumerator OpenShop(JsonElement a, CallContext c)
    {
        var id = S(a, "id");
        if (Game1.activeClickableMenu != null) Game1.exitActiveMenu();
        if (!Utility.TryOpenShopMenu(id, Game1.currentLocation, forceOpen: true) || Game1.activeClickableMenu is not ShopMenu)
        {
            c.Fail($"Could not open shop \"{id}\"");
            yield break;
        }
        c.Result = $"Opened shop {id}";
    }

    private static readonly int[] XpForLevel = { 0, 100, 380, 770, 1300, 2150, 3300, 4800, 6900, 10000, 15000 };

    private static IEnumerator SetSkill(JsonElement a, CallContext c)
    {
        var skill = S(a, "skill").ToLowerInvariant();
        int level = Math.Clamp(I(a, "level", 0), 0, 10);
        var p = Game1.player;
        int index, old = skill switch
        {
            "farming" => p.farmingLevel.Value, "fishing" => p.fishingLevel.Value, "foraging" => p.foragingLevel.Value,
            "mining" => p.miningLevel.Value, "combat" => p.combatLevel.Value, _ => 0
        };
        switch (skill)
        {
            case "farming": index = 0; p.farmingLevel.Value = level; break;
            case "fishing": index = 1; p.fishingLevel.Value = level; break;
            case "foraging": index = 2; p.foragingLevel.Value = level; break;
            case "mining": index = 3; p.miningLevel.Value = level; break;
            case "combat": index = 4; p.combatLevel.Value = level; break;
            default: c.Fail("skill must be farming, fishing, foraging, mining or combat"); yield break;
        }
        p.experiencePoints[index] = XpForLevel[level];
        // Queue tonight's level-up screens (profession choices at 5 and 10) for the levels gained, like real play.
        for (int l = old + 1; l <= level; l++)
            if (!p.newLevels.Contains(new Microsoft.Xna.Framework.Point(index, l)))
                p.newLevels.Add(new Microsoft.Xna.Framework.Point(index, l));
        c.Result = $"{skill} level set to {level}";
        yield break;
    }

    private static IEnumerator SetHealth(JsonElement a, CallContext c)
    {
        if (!Has(a, "n")) { c.Fail("n is required"); yield break; }
        Game1.player.health = Math.Clamp(I(a, "n", 0), 1, Game1.player.maxHealth);
        c.Result = $"Health set to {Game1.player.health}/{Game1.player.maxHealth}";
        yield break;
    }

    private static Func<bool>? _makeoverOpen;
    private static Action? _makeoverDone;

    /// <summary>Open the full character creator (the farmhand one: shirts and pants included, no farm options) on P1's
    /// screen for a human, with the mouse and keyboard unlocked until it closes (Tick puts the lock back). Name and
    /// favourite thing are restored then, so only the look changes. Farmhands can't take mouse input, so their look is
    /// made here, read with look and given to them with set_look.</summary>
    private static IEnumerator Makeover(JsonElement a, CallContext c)
    {
        if (Context.ScreenId != 0) { c.Fail("makeover only works on p1 (the only screen with a mouse); then look + set_look to the farmhand"); yield break; }
        if (_makeoverDone != null) { c.Fail("the creator is already open on p1"); yield break; }
        var p = Game1.player;
        (string name, string fav) saved = (p.Name, p.favoriteThing.Value);
        if (string.IsNullOrEmpty(p.favoriteThing.Value)) p.favoriteThing.Value = "-"; // OK refuses an empty favourite thing
        HostUnlock.Hold("makeover");
        var menu = new CharacterCustomization(CharacterCustomization.Source.NewFarmhand);
        Game1.activeClickableMenu = menu;
        _makeoverOpen = () => Game1.activeClickableMenu == menu;
        _makeoverDone = () =>
        {
            p.Name = saved.name;
            p.displayName = saved.name;
            p.favoriteThing.Value = saved.fav;
            p.ConvertClothingOverrideToClothesItems();
            HostUnlock.Release("makeover");
        };
        c.Result = "Character creator open on P1's screen: mouse unlocked until OK";
    }

    /// <summary>This seat's look as JSON that set_look takes back, so a look made with makeover survives restarts and save
    /// restores (the game only writes looks at the end of a day).</summary>
    /// <summary>walk_area: whether the farmer's own tile counts as walkable and how many tiles it can walk to (up to 2000):
    /// what the route search sees from where the farmer stands (a farmer stuck by a wall or in a pocket).</summary>
    private static IEnumerator WalkArea(JsonElement a, CallContext c)
    {
        var p = Game1.player;
        var loc = p.currentLocation;
        var start = p.TilePoint;
        var seen = new HashSet<Point> { start };
        var queue = new Queue<Point>(seen);
        while (queue.Count > 0 && seen.Count < 2000)
        {
            var t = queue.Dequeue();
            foreach (var n in new[] { new Point(t.X + 1, t.Y), new Point(t.X - 1, t.Y), new Point(t.X, t.Y + 1), new Point(t.X, t.Y - 1) })
                if (!seen.Contains(n) && Pathfinder.IsWalkable(loc, n.X, n.Y)) { seen.Add(n); queue.Enqueue(n); }
        }
        c.Result = JsonSerializer.Serialize(new
        {
            location = loc.Name, x = start.X, y = start.Y, startWalkable = Pathfinder.IsWalkable(loc, start.X, start.Y),
            area = seen.Count, tiles = seen.Take(40).Select(t => $"{t.X},{t.Y}").ToArray(),
        });
        yield break;
    }

    private static IEnumerator LookOp(JsonElement a, CallContext c)
    {
        var p = Game1.player;
        c.Result = JsonSerializer.Serialize(new
        {
            female = !p.IsMale, hair = p.hair.Value, hairColor = Hex(p.hairstyleColor.Value), skin = p.skin.Value,
            eyeColor = Hex(p.newEyeColor.Value), accessory = p.accessory.Value,
            shirt = p.shirtItem.Value?.ItemId, shirtColor = p.shirtItem.Value is { } s ? Hex(s.clothesColor.Value) : null,
            pants = p.pantsItem.Value?.ItemId, pantsColor = p.pantsItem.Value is { } t ? Hex(t.clothesColor.Value) : null,
            favoriteThing = p.favoriteThing.Value, name = p.Name,
        });
        yield break;
    }

    /// <summary>Draw this farmer whole, as the character creator shows it, from the front, the side and the back on a
    /// plain grey ground, and save it as PNG: {"path"} (default %TEMP%/stardew-portrait-&lt;id&gt;.png), {"scale"} 1-4
    /// (default 3: three times the size the game draws it). A copy of the farmer is drawn, so the real one stays
    /// where it is (in bed, mid-walk) and nothing on screen changes.</summary>
    private static IEnumerator Portrait(JsonElement a, CallContext c)
    {
        int scale = Math.Clamp(I(a, "scale", 3), 1, 4);
        var path = S(a, "path");
        if (path.Length == 0) path = Path.Combine(Path.GetTempPath(), $"stardew-portrait-{Game1.player.UniqueMultiplayerID}.png");
        var who = Game1.player.CreateFakeEventFarmer();
        // front, side, back: the creator's own turn buttons show the same three
        var size = DrawFarmers(path, new[] { (who, 2), (who, 1), (who, 0) }, columns: 3, scale, firstLabel: 0);
        c.Result = $"{path} ({size}, front, side, back)";
        yield break;
    }

    /// <summary>A catalogue page: every value given for one slot, each on a copy of this farmer seen from the front and
    /// numbered, so a choice can be made by how it looks. {"slot": "hair"|"skin"|"accessory"|"shirt"|"pants",
    /// "values": [1-60 values as look_options gives them], "first" (the number of the first, default 1), "female"
    /// (the body to dress, default this farmer's), "columns" 1-12 (default 8), "scale" 1-4 (default 2), "path"}.
    /// Pants are shown in this farmer's pants colour; shirts in their own colour.</summary>
    private static IEnumerator Catalog(JsonElement a, CallContext c)
    {
        var slot = S(a, "slot");
        if (slot is not ("hair" or "skin" or "accessory" or "shirt" or "pants")) { c.Fail("slot must be hair, skin, accessory, shirt or pants"); yield break; }
        if (!a.TryGetProperty("values", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is 0 or > 60)
        { c.Fail("values: a list of 1-60 values from look_options"); yield break; }
        int first = I(a, "first", 1), columns = Math.Clamp(I(a, "columns", 8), 1, 12), scale = Math.Clamp(I(a, "scale", 2), 1, 4);
        var path = S(a, "path");
        if (path.Length == 0) path = Path.Combine(Path.GetTempPath(), $"stardew-catalog-{slot}-{first}.png");
        var female = B(a, "female");
        var cells = new List<(StardewValley.Farmer, int)>();
        foreach (var v in list.EnumerateArray())
        {
            var value = v.ValueKind == JsonValueKind.Number ? v.GetInt32().ToString() : v.GetString() ?? "";
            var who = Game1.player.CreateFakeEventFarmer();
            if (female is bool f) who.changeGender(!f);
            if (!Dress(who, slot, value, out var error)) { c.Fail(error); yield break; }
            cells.Add((who, 2));
        }
        var size = DrawFarmers(path, cells, columns, scale, first);
        c.Result = $"{path} ({size}, {slot} {first}-{first + cells.Count - 1})";
    }

    /// <summary>Put one look_options value of a slot on a farmer, the way set_look does.</summary>
    private static bool Dress(StardewValley.Farmer who, string slot, string value, out string error)
    {
        error = "";
        if (slot is "hair" or "skin" or "accessory")
        {
            if (!int.TryParse(value, out var n)) { error = $"{slot} value {value} is not a number"; return false; }
            if (slot == "hair") who.changeHairStyle(n);
            else if (slot == "skin") who.changeSkinColor(n, force: true);
            else who.changeAccessory(n);
        }
        else if (slot == "shirt")
        {
            if (!ItemRegistry.Exists("(S)" + value)) { error = $"unknown shirt {value}"; return false; }
            who.Equip(new StardewValley.Objects.Clothing(value), who.shirtItem);
            who.shirt.Value = "-1";
        }
        else
        {
            if (!ItemRegistry.Exists("(P)" + value)) { error = $"unknown pants {value}"; return false; }
            var colour = Game1.player.GetPantsColor();
            who.Equip(new StardewValley.Objects.Clothing(value), who.pantsItem);
            who.pants.Value = "-1";
            who.changePantsColor(colour);
        }
        who.UpdateClothing();
        who.FarmerRenderer.MarkSpriteDirty();
        return true;
    }

    /// <summary>Draw farmers in a grid on plain grey and save it as PNG; returns "WxH". Each is drawn the creator's way (scale
    /// 1, FrontToBack: FarmerRenderer puts the eyes, shirt and hair at offsets that ignore its scale argument), then the
    /// whole picture is enlarged with sharp pixels. firstLabel &gt; 0 numbers the cells from it.</summary>
    private static string DrawFarmers(string path, IReadOnlyList<(StardewValley.Farmer who, int direction)> cells, int columns, int scale, int firstLabel)
    {
        const int FigW = 16 * 4, FigH = 32 * 4, CellW = FigW + 16, CellH = FigH + 16;
        int rows = (cells.Count + columns - 1) / columns, cols = Math.Min(columns, cells.Count);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir != null) Directory.CreateDirectory(dir);
        var gd = Game1.graphics.GraphicsDevice;
        var previous = gd.GetRenderTargets();
        using var small = new Microsoft.Xna.Framework.Graphics.RenderTarget2D(gd, CellW * cols, CellH * rows);
        using var target = new Microsoft.Xna.Framework.Graphics.RenderTarget2D(gd, small.Width * scale, small.Height * scale);
        try
        {
            using var b = new Microsoft.Xna.Framework.Graphics.SpriteBatch(gd);
            gd.SetRenderTarget(small);
            gd.Clear(Microsoft.Xna.Framework.Color.Transparent);
            for (int i = 0; i < cells.Count; i++)
            {
                var (who, direction) = cells[i];
                who.faceDirection(direction);
                who.FarmerSprite.StopAnimation();
                b.Begin(Microsoft.Xna.Framework.Graphics.SpriteSortMode.FrontToBack, Microsoft.Xna.Framework.Graphics.BlendState.AlphaBlend,
                    Microsoft.Xna.Framework.Graphics.SamplerState.PointClamp);
                who.FarmerRenderer.draw(b, who.FarmerSprite.CurrentAnimationFrame, who.FarmerSprite.CurrentFrame,
                    who.FarmerSprite.SourceRect, new Microsoft.Xna.Framework.Vector2(i % cols * CellW + 8, i / cols * CellH + 8),
                    Microsoft.Xna.Framework.Vector2.Zero, 0.8f, Microsoft.Xna.Framework.Color.White, 0f, 1f, who);
                b.End();
            }
            gd.SetRenderTarget(target);
            gd.Clear(new Microsoft.Xna.Framework.Color(140, 140, 140));  // plain mid grey: colours read as they are
            b.Begin(Microsoft.Xna.Framework.Graphics.SpriteSortMode.Deferred, Microsoft.Xna.Framework.Graphics.BlendState.AlphaBlend,
                Microsoft.Xna.Framework.Graphics.SamplerState.PointClamp);
            b.Draw(small, new Microsoft.Xna.Framework.Rectangle(0, 0, target.Width, target.Height), Microsoft.Xna.Framework.Color.White);
            if (firstLabel > 0)
                for (int i = 0; i < cells.Count; i++)
                {
                    var label = (firstLabel + i).ToString();
                    var at = new Microsoft.Xna.Framework.Vector2(i % cols * CellW * scale + 4, i / cols * CellH * scale + 2);
                    var box = Game1.smallFont.MeasureString(label);
                    b.Draw(Game1.staminaRect, new Microsoft.Xna.Framework.Rectangle((int)at.X - 2, (int)at.Y, (int)box.X + 8, (int)box.Y),
                        Microsoft.Xna.Framework.Color.Black * 0.75f);
                    b.DrawString(Game1.smallFont, label, at + new Microsoft.Xna.Framework.Vector2(2, 0), Microsoft.Xna.Framework.Color.White);
                }
            b.End();
        }
        finally
        {
            gd.SetRenderTargets(previous);
        }
        using (var fs = File.Create(path))
            target.SaveAsPng(fs, target.Width, target.Height);
        return $"{target.Width}x{target.Height}";
    }

    /// <summary>Apply a look from the look op (every field optional): {"female","hair","hairColor","skin","eyeColor",
    /// "accessory","shirt","shirtColor","pants","pantsColor","favoriteThing","name"}, colours as #RRGGBB.</summary>
    private static IEnumerator SetLook(JsonElement a, CallContext c)
    {
        var p = Game1.player;
        string? newName = null;
        if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("name", out _))
        {
            var others = Game1.getAllFarmers().Where(f => f.UniqueMultiplayerID != p.UniqueMultiplayerID).Select(f => f.Name);
            if (!CharacterSetup.TryFarmerName(S(a, "name"), others, out var name, out var error)) { c.Fail(error); yield break; }
            newName = name;
        }
        if (a.ValueKind == JsonValueKind.Object && a.TryGetProperty("favoriteThing", out _))
        {
            if (!CharacterSetup.TryFavoriteThing(S(a, "favoriteThing"), out var fav, out var error)) { c.Fail(error); yield break; }
            p.favoriteThing.Value = fav;
        }
        if (newName != null) { p.Name = newName; p.displayName = newName; }
        if (B(a, "female") is bool female) p.changeGender(!female);
        if (Has(a, "hair")) p.changeHairStyle(I(a, "hair", 0));
        if (Color(a, "hairColor") is { } hair) p.changeHairColor(hair);
        if (Has(a, "skin")) p.changeSkinColor(I(a, "skin", 0), force: true);
        if (Color(a, "eyeColor") is { } eyes) p.changeEyeColor(eyes);
        if (Has(a, "accessory")) p.changeAccessory(I(a, "accessory", -1));
        if (S(a, "shirt") is { Length: > 0 } shirt)
        {
            if (!ItemRegistry.Exists("(S)" + shirt)) { c.Fail($"unknown shirt {shirt}"); yield break; }
            p.Equip(new StardewValley.Objects.Clothing(shirt), p.shirtItem);
            p.shirt.Value = "-1";
        }
        if (Color(a, "shirtColor") is { } sc && p.shirtItem.Value is { } worn) worn.clothesColor.Value = sc;
        if (S(a, "pants") is { Length: > 0 } pants)
        {
            if (!ItemRegistry.Exists("(P)" + pants)) { c.Fail($"unknown pants {pants}"); yield break; }
            p.Equip(new StardewValley.Objects.Clothing(pants), p.pantsItem);
            p.pants.Value = "-1";
        }
        if (Color(a, "pantsColor") is { } pc) p.changePantsColor(pc);
        p.FarmerRenderer.MarkSpriteDirty();
        c.Result = $"{p.Name}: {(p.IsMale ? "male" : "female")}, hairstyle {p.hair.Value}, shirt {p.shirtItem.Value?.Name ?? "none"}, " +
                   $"pants {p.pantsItem.Value?.Name ?? "none"}, favourite thing {p.favoriteThing.Value}";
    }

    /// <summary>Every value set_look takes for skin, hair, shirt, pants and accessory, each with the number the game's
    /// character creator shows for it, plus the pets the farm creator offers (CharacterSetup.LookOptionsJson). Shirts and
    /// pants are the ones the creator lists (CanChooseDuringCharacterCustomization), in its order.</summary>
    private static IEnumerator LookOptions(JsonElement a, CallContext c)
    {
        static List<(string, int)> Clothes(IEnumerable<string> ids, string prefix) =>
            ids.Select(id => (id, ItemRegistry.GetData(prefix + id)?.SpriteIndex ?? -1)).ToList();

        var shirts = Game1.shirtData.Where(kv => kv.Value.CanChooseDuringCharacterCustomization).Select(kv => kv.Key);
        var pants = Game1.pantsData.Where(kv => kv.Value.CanChooseDuringCharacterCustomization).Select(kv => kv.Key);
        var pets = Game1.petData.SelectMany(kv => kv.Value.Breeds.Where(b => b.CanBeChosenAtStart).Select(b => (kv.Key, b.Id)));
        c.Result = CharacterSetup.LookOptionsJson(StardewValley.Farmer.GetAllHairstyleIndices().ToList(),
            Clothes(shirts, "(S)"), Clothes(pants, "(P)"), pets);
        yield break;
    }

    // The farm's chosen pet, kept on the host farmer (saved with the farm) until the pet exists: Marnie's cutscene is
    // skipped like every other, and the skip names the pet with the game's default, so PetTick renames it afterwards.
    private const string PetTypeKey = "StardewMCP/petType", PetBreedKey = "StardewMCP/petBreed", PetNameKey = "StardewMCP/petName";

    /// <summary>set_pet {"type","breed","name"} on the host: the farm's pet type and breed (what the farm creator's pet
    /// portrait sets) and its name. A pet that already exists is changed now, the way the Wizard's makeover does it;
    /// otherwise the choice is kept and applied when the pet arrives. Name may be empty to leave naming to the game.</summary>
    private static IEnumerator SetPet(JsonElement a, CallContext c)
    {
        if (!Context.IsMainPlayer) { c.Fail("Run set_pet on p1 (the host): the pet belongs to the farm"); yield break; }
        var breeds = Game1.petData.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.Breeds.Select(b => b.Id).ToList());
        if (!CharacterSetup.TryPet(S(a, "type"), S(a, "breed", "0"), S(a, "name"), breeds, out var type, out var name, out var error))
        { c.Fail(error); yield break; }

        var p = Game1.player;
        p.whichPetType = type;
        p.whichPetBreed = S(a, "breed", "0").Trim();
        p.modData[PetTypeKey] = type;
        p.modData[PetBreedKey] = p.whichPetBreed;
        if (name.Length > 0) p.modData[PetNameKey] = name; else p.modData.Remove(PetNameKey);

        if (ApplyPendingPet() is { } pet)
            c.Result = $"Pet changed: {pet.Name} is now a {type} (breed {p.whichPetBreed})";
        else
            c.Result = $"Pet chosen: {type} (breed {p.whichPetBreed}){(name.Length > 0 ? $" named {name}" : "")}; applied when it arrives";
    }

    /// <summary>Host, once a second: give a pet that has just arrived the type, breed and name set_pet chose.</summary>
    private static void PetTick()
    {
        if (Context.IsWorldReady && Context.IsMainPlayer && Game1.player.modData.ContainsKey(PetTypeKey))
            ApplyPendingPet();
    }

    private static StardewValley.Characters.Pet? ApplyPendingPet()
    {
        var p = Game1.player;
        if (p.getPet() is not { } pet) return null;
        if (p.modData.TryGetValue(PetTypeKey, out var type)) pet.petType.Value = type;
        if (p.modData.TryGetValue(PetBreedKey, out var breed)) pet.whichBreed.Value = breed;
        if (p.modData.TryGetValue(PetNameKey, out var name))
        {
            pet.Name = name;
            pet.displayName = name;
        }
        p.modData.Remove(PetTypeKey);
        p.modData.Remove(PetBreedKey);
        p.modData.Remove(PetNameKey);
        Players.Host.Runtime.Log.Add("system", text: $"The farm's pet is {pet.Name}, a {pet.petType.Value} (breed {pet.whichBreed.Value})");
        return pet;
    }

    private static string Hex(Microsoft.Xna.Framework.Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Microsoft.Xna.Framework.Color? Color(JsonElement a, string name)
    {
        string hex = S(a, name).TrimStart('#');
        return hex.Length == 6 && int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out int rgb)
            ? new Microsoft.Xna.Framework.Color((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF) : null;
    }

    private static IEnumerator SetStamina(JsonElement a, CallContext c)
    {
        if (!Has(a, "n")) { c.Fail("n is required"); yield break; }
        Game1.player.Stamina = Math.Clamp(I(a, "n", 0), 0, Game1.player.MaxStamina);
        c.Result = $"Energy set to {(int)Game1.player.Stamina}/{Game1.player.MaxStamina}";
        yield break;
    }

    /// <summary>Put a machine, chest or other placeable item on a tile through the game's own placementAction.</summary>
    private static IEnumerator PlaceObject(JsonElement a, CallContext c)
    {
        var id = S(a, "id").Trim();
        int x = I(a, "x", -1), y = I(a, "y", -1);
        var loc = Game1.currentLocation;
        if (ItemRegistry.Create(id) is not StardewValley.Object obj) { c.Fail($"{id} is not a placeable object (e.g. \"(BC)13\")"); yield break; }
        if (loc.Objects.ContainsKey(new Microsoft.Xna.Framework.Vector2(x, y)) || !obj.placementAction(loc, x * 64, y * 64, Game1.player))
        { c.Fail($"Could not place {obj.DisplayName} at ({x},{y}) on {loc.Name}"); yield break; }
        c.Result = $"Placed {obj.DisplayName} at ({x},{y})";
    }

    /// <summary>Deepest mine floor reached, which decides the elevator's floors.</summary>
    /// <summary>Put a villager on a tile of the current map and hold them still for <c>seconds</c> (default 60): a villager
    /// standing in a doorway, for the walk tests.</summary>
    private static IEnumerator PlaceNpc(JsonElement a, CallContext c)
    {
        var npc = Game1.getCharacterFromName(S(a, "name"));
        if (npc == null) { c.Fail($"No villager called \"{S(a, "name")}\""); yield break; }
        var loc = Game1.currentLocation;
        int x = I(a, "x", 0), y = I(a, "y", 0);
        Game1.warpCharacter(npc, loc, new Microsoft.Xna.Framework.Vector2(x, y));
        npc.controller = null;
        npc.Halt();
        npc.movementPause = I(a, "seconds", 60) * 1000;
        c.Result = $"{npc.Name} placed at ({x},{y}) on {loc.Name}, held for {I(a, "seconds", 60)} s";
        yield break;
    }

    /// <summary>Start a cutscene by its event id, seen before or not, whatever its conditions: {"id": "16", "play": true}. play:
    /// true plays it to its end, false skips and tells it; without it the config's PlayScenes decides.</summary>
    private static IEnumerator PlayEvent(JsonElement a, CallContext c)
    {
        var id = S(a, "id").Trim();
        if (id.Length == 0) { c.Fail("id is required (an event id of Data/Events, e.g. \"16\")"); yield break; }
        if (Game1.eventUp) { c.Fail("An event is up already"); yield break; }
        if (Game1.activeClickableMenu != null) Game1.exitActiveMenu();
        Game1.player.eventsSeen.Remove(id);
        AgentTools.Rt.Story.PlayNext = B(a, "play");
        if (!Game1.PlayEvent(id, checkPreconditions: false, checkSeen: false))
        {
            AgentTools.Rt.Story.PlayNext = null;
            c.Fail($"No event {id}");
            yield break;
        }
        for (int i = 0; i < 600 && Game1.CurrentEvent?.id != id; i++) yield return null;
        if (Game1.CurrentEvent?.id != id)
        {
            AgentTools.Rt.Story.PlayNext = null; // not for whatever scene comes next
            c.Fail($"Event {id} did not start");
            yield break;
        }
        c.Result = $"Event {id} started on {Game1.currentLocation?.Name}";
    }

    /// <summary>Turn PlayScenes on or off for this run, without touching config.json: {"on": false}. A tool's smoke case must not run into a scene.</summary>
    private static IEnumerator PlayScenes(JsonElement a, CallContext c)
    {
        bool on = B(a, "on") ?? true;
        AgentTools.Rt.Config.PlayScenes = on; // every seat has the same config
        c.Result = $"Scenes {(on ? "play" : "are skipped and told")}";
        yield break;
    }

    private static IEnumerator SetMineLevel(JsonElement a, CallContext c)
    {
        StardewValley.Locations.MineShaft.lowestLevelReached = Math.Clamp(I(a, "n", 0), 0, 120);
        c.Result = $"Lowest mine level {StardewValley.Locations.MineShaft.lowestLevelReached}";
        yield break;
    }

    /// <summary>Switch to separate wallets now instead of overnight, the same call the ledger book's choice makes at night.</summary>
    private static IEnumerator SeparateWallets(JsonElement a, CallContext c)
    {
        if (!Context.IsMainPlayer) { c.Fail("Run separate_wallets on p1 (the host)"); yield break; }
        StardewValley.Locations.ManorHouse.SeparateWallets();
        c.Result = Game1.player.team.useSeparateWallets.Value ? $"Separate wallets on; you have {Game1.player.Money}g" : "Wallets are still shared";
    }

    private static IEnumerator LoadSave(JsonElement a, CallContext c)
    {
        var name = S(a, "name").Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains(".."))
        { c.Fail("name must be a save folder name"); yield break; }
        if (!Directory.Exists(Path.Combine(Constants.SavesPath, name))) { c.Fail($"No save folder \"{name}\""); yield break; }

        _pendingLoad = name;
        _exiting = false;
        _titleTicks = 0;
        c.Result = $"Loading {name}; poll /api/state until saveFolder matches and ready is true";
        yield break;
    }

    /// <summary>From the title screen, start a new local co-op farm the way the game's creator does when you press OK:
    /// {"name" (the host), "farm", "pet" Cat|Dog, "cabins" 1-3 (default 3), "separate" (cabin layout, default close)}.
    /// Standard farm, separate wallets, the intro skipped, breed 0 and a Favorite Thing of "Farming" (set_look and set_pet
    /// give the real ones). The game saves the new farm as day 1 starts; split-screen then joins P2-P4 into the cabins.</summary>
    private static IEnumerator NewFarm(JsonElement a, CallContext c)
    {
        if (Context.IsWorldReady || Game1.activeClickableMenu is not TitleMenu) { c.Fail("new_farm runs on the title screen, with no save loaded"); yield break; }
        if (_pendingLoad != null || _pendingNewFarm != null) { c.Fail("a load or a new farm is already on its way"); yield break; }
        if (!CharacterSetup.TryNewFarm(S(a, "name"), S(a, "farm"), S(a, "pet", "Cat"), I(a, "cabins", 3), B(a, "separate") ?? false,
                out var spec, out var error))
        { c.Fail(error); yield break; }
        _pendingNewFarm = spec;
        _titleTicks = 0;
        c.Result = $"Creating the farm {spec.Farm} (host {spec.Name}, {spec.Pet}, {spec.Cabins} cabins, separate wallets); " +
                   "poll /api/state until ready is true and saveFolder is set";
        yield break;
    }

    /// <summary>The creator's own OK path (CharacterCustomization.optionButtonClick("OK") then
    /// TitleMenu.createdNewCharacter), with the fields a player would have filled in.</summary>
    private static void CreateFarm(CharacterSetup.NewFarmSpec spec)
    {
        const System.Reflection.BindingFlags Private = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        Game1.resetPlayer();
        var menu = new CharacterCustomization(CharacterCustomization.Source.HostNewFarm, false);  // local co-op, as the Co-op menu opens it
        TitleMenu.subMenu = menu;
        void Box(string field, string text) => ((TextBox)typeof(CharacterCustomization).GetField(field, Private)!.GetValue(menu)!).Text = text;
        Box("nameBox", spec.Name);
        Box("farmnameBox", spec.Farm);
        Box("favThingBox", "Farming");
        typeof(CharacterCustomization).GetField("skipIntro", Private)!.SetValue(menu, true);

        var p = Game1.player;
        p.Name = spec.Name;
        p.displayName = spec.Name;
        p.farmName.Value = spec.Farm;  // the menu copies the farm box only when it draws
        p.favoriteThing.Value = "Farming";
        Game1.whichFarm = 0;
        Game1.whichModFarm = null;
        Game1.spawnMonstersAtNight = false;
        Game1.startingCabins = spec.Cabins;
        Game1.cabinsSeparate = spec.Separate;
        p.team.useSeparateWallets.Value = true;
        p.whichPetType = spec.Pet;
        p.whichPetBreed = "0";
        typeof(CharacterCustomization).GetMethod("optionButtonClick", Private)!.Invoke(menu, new object[] { "OK" });
    }

    /// <summary>Smoke saves only: add free cabins (with farmhand slots) so split-screen can join P2-P4.</summary>
    private static IEnumerator BuildCabins(JsonElement a, CallContext c)
    {
        if (!Context.IsMainPlayer) { c.Fail("Run build_cabins on p1 (the host)"); yield break; }
        if (SaveFolder.Name?.StartsWith("smoke_", StringComparison.OrdinalIgnoreCase) != true)
        { c.Fail("build_cabins only runs on smoke_* save copies"); yield break; }

        int want = Math.Clamp(I(a, "n", 3), 1, 7);
        var built = Cabins.Build(want);
        if (built.Count < want) { c.Fail($"Built {built.Count} of {want} cabins: {string.Join(" ", built)}"); yield break; }
        c.Result = $"Built {built.Count} cabins at {string.Join(" ", built)}";
    }

    /// <summary>Turn a farm made without starting cabins into a co-op farm, through the game's own new-game builder:
    /// the farm map's starting-cabin spots (Paths tiles 29 close / 30 separate with an Order up to n), then
    /// <see cref="GameLocation.BuildStartingCabins"/>, then a farmhand slot in each. Saved with the farm at the end of the day.</summary>
    private static IEnumerator StartingCabins(JsonElement a, CallContext c)
    {
        if (!Context.IsMainPlayer) { c.Fail("Run starting_cabins on p1 (the host)"); yield break; }
        var farm = Game1.getFarm();
        if (farm.buildings.Any(b => b.GetIndoors() is StardewValley.Locations.Cabin)) { c.Fail("The farm already has cabins"); yield break; }
        int want = Math.Clamp(I(a, "n", 3), 1, 3);
        bool separate = B(a, "separate") ?? false;
        var paths = farm.map.GetLayer("Paths");
        var spots = (List<Microsoft.Xna.Framework.Vector2>)typeof(GameLocation)
            .GetField("_startingCabinLocations", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(farm)!;
        spots.Clear();
        for (int y = 0; paths != null && y < paths.LayerHeight; y++)
            for (int x = 0; x < paths.LayerWidth; x++)
            {
                var tile = paths.Tiles[x, y];
                if (tile != null && tile.TileIndex == (separate ? 30 : 29) && tile.Properties.TryGetValue("Order", out var order)
                    && int.TryParse(order.ToString(), out int n) && n <= want)
                    spots.Add(new Microsoft.Xna.Framework.Vector2(x, y));
            }
        if (spots.Count < want) { c.Fail($"This farm map marks only {spots.Count} starting-cabin spot(s) for {want}"); spots.Clear(); yield break; }
        Game1.startingCabins = want;
        Game1.cabinsSeparate = separate;
        farm.BuildStartingCabins();
        var built = new List<string>();
        foreach (var b in farm.buildings)
            if (b.GetIndoors() is StardewValley.Locations.Cabin cabin)
            {
                if (!cabin.HasOwner) cabin.CreateFarmhand();
                built.Add($"({b.tileX.Value},{b.tileY.Value})");
            }
        c.Result = $"Built {built.Count} starting cabins at {string.Join(" ", built)}; split-screen joins P2-P4 next";
        yield break;
    }

    /// <summary>Write the save now (the game itself saves only overnight): cabins, wallets and looks set up before day 1 stay.
    /// Loading it starts this same day at 6:00. Host only.</summary>
    private static IEnumerator SaveNow(JsonElement a, CallContext c)
    {
        if (!Context.IsMainPlayer) { c.Fail("Run save on p1 (the host)"); yield break; }
        var steps = SaveGame.Save();
        while (steps.MoveNext()) yield return null;
        c.Result = $"Saved {Constants.SaveFolderName} (day {Game1.Date.TotalDays + 1}, {Game1.timeOfDay})";
    }

    /// <summary>Place a chest owned by this seat on the tile (x, y) of its current map, holding 3 Parsnips.</summary>
    private static IEnumerator PlaceChest(JsonElement a, CallContext c)
    {
        var tile = new Microsoft.Xna.Framework.Vector2(I(a, "x", 0), I(a, "y", 0));
        var chest = new StardewValley.Objects.Chest(true, tile);
        chest.owner.Value = Game1.player.UniqueMultiplayerID;
        chest.Items.Add(ItemRegistry.Create("(O)24", 3));
        Game1.currentLocation.objects[tile] = chest;
        c.Result = $"Chest placed at ({tile.X},{tile.Y}), owner {Players.Current.Id}";
        yield break;
    }

    /// <summary>Ripen every crop on the current map.</summary>
    private static IEnumerator GrowCrops(JsonElement a, CallContext c)
    {
        int n = 0;
        foreach (var tf in Game1.currentLocation.terrainFeatures.Values)
            if (tf is StardewValley.TerrainFeatures.HoeDirt { crop: not null } dirt) { dirt.crop.growCompletely(); n++; }
        c.Result = $"{n} crops ripened";
        yield break;
    }

    /// <summary>Forget that an AI is attached to this seat, so an idle seat stops holding the world frozen.</summary>
    private static IEnumerator Disconnect(JsonElement a, CallContext c)
    {
        Players.Current.Disconnect();
        c.Result = $"{Players.Current.Id} disconnected";
        yield break;
    }

    /// <summary>
    /// Test hook for runner/game_watchdog.py: block the whole game loop (every screen) for N seconds, starting on the
    /// next host tick so this call still answers. The HTTP server keeps running, like in a real hang, so /api/state
    /// answers with a stale snapshot whose "heartbeat" stops counting.
    /// </summary>
    private static IEnumerator Hang(JsonElement a, CallContext c)
    {
        _hangSeconds = Math.Clamp(I(a, "seconds", 300), 1, 1800);
        c.Result = $"Blocking the game loop for {_hangSeconds}s from the next tick";
        yield break;
    }

    /// <summary>
    /// Perception switches for the smoke runner: <c>interrupts</c> 0/1 stops/allows events from interrupting running actions
    /// (the runner turns them off so cases that walk past other seats are not cut short), <c>clear</c> 1 drops every seat's pending events.
    /// </summary>
    private static IEnumerator PerceptionOp(JsonElement a, CallContext c)
    {
        Perception.SyncSave(); // so a save change that has not been noticed yet cannot undo this call
        if (Has(a, "interrupts")) Perception.Interrupts = I(a, "interrupts", 1) != 0;
        if (Has(a, "clear") && I(a, "clear", 0) != 0) Perception.Clear();
        c.Result = $"Perception interrupts are {(Perception.Interrupts ? "on" : "off")}";
        yield break;
    }

    /// <summary>What this screen's chat box shows, one line per message (to prove a line reached this player's screen).</summary>
    private static IEnumerator ChatLog(JsonElement a, CallContext c)
    {
        var lines = Game1.chatBox?.messages.Select(m => string.Concat(m.message.Select(sn => sn.message))) ?? Enumerable.Empty<string>();
        c.Result = string.Join("\n", lines) is { Length: > 0 } t ? t : "(chat box is empty)";
        yield break;
    }

    /// <summary>Save the next composed game frame (every screen, never the desktop) as PNG.</summary>
    private static IEnumerator Capture(JsonElement a, CallContext c)
    {
        var path = S(a, "path");
        if (path.Length == 0) path = Path.Combine(Path.GetTempPath(), "stardew-capture.png");
        SplitScreenPatches.LastCapture = null;
        SplitScreenPatches.PendingCapture = path;
        for (int i = 0; i < 120 && SplitScreenPatches.LastCapture == null; i++)
            yield return null;
        var last = SplitScreenPatches.LastCapture;
        if (last == null || last.StartsWith("error")) { c.Fail(last ?? "No frame was drawn"); yield break; }
        c.Result = last;
    }

    /// <summary>The one saved copy of the input lock and clean frames for everything that unlocks P1 (set_display's unlock_input,
    /// makeover). The first hold saves them and the last release puts them back, so interleaved unlocks can't restore each
    /// other's unlocked values. A second hold under the same name counts once.</summary>
    private static class HostUnlock
    {
        private static readonly HashSet<string> Holders = new();
        private static (bool locked, bool clean) _saved;

        public static void Hold(string who)
        {
            var cfg = AgentTools.Config;
            if (Holders.Count == 0)
                _saved = (cfg.LockHostInput, cfg.CleanFrames);
            Holders.Add(who);
            cfg.LockHostInput = false;
            cfg.CleanFrames = false; // the cursor and menus' own hints are needed to adjust anything
        }

        public static void Release(string who)
        {
            if (!Holders.Remove(who) || Holders.Count > 0)
                return;
            (AgentTools.Config.LockHostInput, AgentTools.Config.CleanFrames) = _saved;
        }
    }

    /// <summary>Set music volume, fullscreen and/or resolution (only what is given: fullscreen alone keeps the resolution), or
    /// unlock host input with the cursor shown for adjusting settings (unlock_input:false puts both back).</summary>
    private static IEnumerator SetDisplay(JsonElement a, CallContext c)
    {
        if (a.ValueKind != JsonValueKind.Object) { c.Fail("set_display takes a JSON object, e.g. {\"music\":0.5}"); yield break; }
        var cfg = AgentTools.Config;
        // zoom: this screen's world zoom (1 = the game's default, up to 2), for close trailer shots
        if (a.TryGetProperty("zoom", out var z) && z.ValueKind == JsonValueKind.Number)
            Game1.options.desiredBaseZoomLevel = Math.Clamp((float)z.GetDouble(), 0.75f, 2f);
        if (a.TryGetProperty("music", out var m) && m.ValueKind == JsonValueKind.Number)
        {
            float vol = (float)m.GetDouble();
            Game1.options.musicVolumeLevel = vol;
            try { Game1.musicCategory?.SetVolume(vol); } catch { }
        }
        if (B(a, "unlock_input") is bool unlock)
        {
            if (unlock) HostUnlock.Hold("set_display");
            else HostUnlock.Release("set_display");
        }
        bool hasFullscreen = a.TryGetProperty("fullscreen", out var fs) && fs.ValueKind is JsonValueKind.True or JsonValueKind.False;
        if (Has(a, "w") || Has(a, "h") || hasFullscreen)
        {
            if (Has(a, "w") || Has(a, "h"))
            {
                int w = I(a, "w", Game1.graphics.PreferredBackBufferWidth), h = I(a, "h", Game1.graphics.PreferredBackBufferHeight);
                Game1.options.preferredResolutionX = w;
                Game1.options.preferredResolutionY = h;
                Game1.graphics.PreferredBackBufferWidth = w;
                Game1.graphics.PreferredBackBufferHeight = h;
            }
            if (hasFullscreen)
            {
                bool fullscreen = fs.ValueKind == JsonValueKind.True;
                Game1.options.windowedBorderlessFullscreen = false;
                Game1.options.fullscreen = fullscreen;
                Game1.graphics.IsFullScreen = fullscreen;
            }
            Game1.graphics.ApplyChanges();
        }
        c.Result = $"BackBuffer: {Game1.graphics.GraphicsDevice.PresentationParameters.BackBufferWidth}x{Game1.graphics.GraphicsDevice.PresentationParameters.BackBufferHeight}, FullScreen: {Game1.options.fullscreen}, Music: {Game1.options.musicVolumeLevel}, Zoom: {Game1.options.desiredBaseZoomLevel}, HostLocked: {cfg.LockHostInput}, CleanFrames: {cfg.CleanFrames}";
        yield break;
    }

    // ------------------------------------------------------------------ save switching

    /// <summary>Called every tick from ModEntry: leave the current save, then load the requested one from the title screen.</summary>
    public static void Tick()
    {
        if (_hangSeconds > 0)
        {
            int seconds = _hangSeconds;
            _hangSeconds = 0;
            System.Threading.Thread.Sleep(TimeSpan.FromSeconds(seconds));
        }

        if (_makeoverDone != null && Context.ScreenId == 0 && !_makeoverOpen!())
        {
            _makeoverDone();
            _makeoverDone = null;
            _makeoverOpen = null;
        }

        if (Game1.ticks % 60 == 0)
            PetTick();

        if (_pendingNewFarm != null && !Context.IsWorldReady && Game1.activeClickableMenu is TitleMenu && ++_titleTicks > 60)
        {
            var spec = _pendingNewFarm;
            _pendingNewFarm = null;
            _titleTicks = 0;
            CreateFarm(spec);  // an exception lands in the SMAPI log under this mod's update tick
        }

        if (_pendingLoad == null) return;

        if (Context.IsWorldReady)
        {
            if (!_exiting)
            {
                _exiting = true;
                Game1.ExitToTitle();
            }
            return;
        }

        if (Game1.activeClickableMenu is TitleMenu && ++_titleTicks > 60)
        {
            var name = _pendingLoad;
            _pendingLoad = null;
            _exiting = false;
            SaveFolder.Pending = name;
            SaveGame.Load(name);
            Game1.exitActiveMenu();
        }
    }
}

/// <summary>
/// The folder name of the loaded save. SMAPI's own save name drops everything after the first underscore of a
/// custom folder name (smoke_x_123 becomes smoke_123), so remember what we asked the game to load.
/// </summary>
public static class SaveFolder
{
    /// <summary>Set right before SaveGame.Load; becomes <see cref="Loaded"/> when the save finishes loading.</summary>
    public static string? Pending;
    public static string? Loaded;

    public static string? Name => Context.IsWorldReady ? Loaded ?? Constants.SaveFolderName : null;

    /// <summary>On the host screen only. Constants.SaveFolderName is per screen: on a farmhand screen it reads "_123" instead
    /// of "Farm_123", so with a save loaded by hand (Pending unset) P2's journal and stats keys never matched the farm's.
    /// Remember the host's name for every screen. Ported from Pichaya31847/stardew-ai-agent (MIT, commit efc8be3).</summary>
    public static void OnSaveLoaded()
    {
        Loaded = Pending ?? Constants.SaveFolderName;
        Pending = null;
    }
}
