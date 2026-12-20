using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using SObject = StardewValley.Object;

namespace StardewMCP.Agent;

/// <summary>
/// Whose thing is it? Chests and machines already carry the game's own <c>Object.owner</c> (the farmer who
/// placed them); a crop is owned by the seat that planted it (kept in the soil's modData, so it is saved with
/// the game). Taking from another seat's chest or harvesting its crop is allowed, as in the game, but writes a
/// <c>theft</c> entry to the thief's log stream for perception (#40) and the story log (#42); so does taking the catch out
/// of another seat's crab pot, or the pot itself. <see cref="ChestLedger"/>
/// also writes down every put and take, so the owner learns what changed in their chest.
/// </summary>
public static class Ownership
{
    private const string CropOwnerKey = "StardewMCP/owner";

    public static void Apply(IManifest manifest)
    {
        var harmony = new Harmony(manifest.UniqueID + ".ownership");
        harmony.Patch(AccessTools.Method(typeof(Crop), nameof(Crop.harvest)),
            prefix: new HarmonyMethod(typeof(Ownership), nameof(Harvest_Prefix)),
            postfix: new HarmonyMethod(typeof(Ownership), nameof(Harvest_Postfix)));
        harmony.Patch(AccessTools.Method(typeof(Chest), nameof(Chest.grabItemFromChest)),
            prefix: new HarmonyMethod(typeof(Ownership), nameof(GrabFromChest_Prefix)));
        // Crab pots, on every path (the crab_pots tool, interact), as for crops. A pot leaves the water only through its own
        // action button: an Axe, Pickaxe or Hoe swing leaves it standing (tried in game, 1.6.15).
        harmony.Patch(AccessTools.Method(typeof(CrabPot), nameof(CrabPot.checkForAction)),
            prefix: new HarmonyMethod(typeof(Ownership), nameof(CrabPotAction_Prefix)),
            postfix: new HarmonyMethod(typeof(Ownership), nameof(CrabPotAction_Postfix)));
        harmony.Patch(AccessTools.Method(typeof(CrabPot), nameof(CrabPot.performObjectDropInAction)),
            prefix: new HarmonyMethod(typeof(Ownership), nameof(CrabPotBait_Prefix)),
            postfix: new HarmonyMethod(typeof(Ownership), nameof(CrabPotBait_Postfix)));
    }

    /// <summary>The AI seat whose farmer is <paramref name="farmerId"/>, or null (nobody, or the camera).</summary>
    public static PlayerSlot? SeatOf(long farmerId)
    {
        if (farmerId == 0) return null;
        var name = Game1.GetPlayer(farmerId)?.Name;
        return name == null ? null : Players.Slots.FirstOrDefault(s => s.Role == SeatRole.Ai && (s.State as ScreenState)?.Name == name);
    }

    private const string PlacedByKey = "StardewMCP/placedBy";

    /// <summary>
    /// Seat id (p1..p3) whose chest or machine this is, or null: the seat that placed it (written by the place tool), else
    /// the game's owner field, else the owner of the house it stands in, else the first seat that used it (chests.jsonl).
    /// The place tool left the game's owner at 0, so every chest was "unowned" and เขียว stored a fish in ฟ้า's chest
    /// believing it his own (Season 1 day 6).
    /// </summary>
    public static string? OwnerOf(SObject obj) =>
        KnownOwnerOf(obj) ?? (obj.Location is { } loc ? ChestLedger.FirstUserOf(loc.NameOrUniqueName, (int)obj.TileLocation.X, (int)obj.TileLocation.Y) : null);

    /// <summary>Like <see cref="OwnerOf(SObject)"/> without the last guess (the first seat that used it): placed by, the game's
    /// owner, or the house it stands in. Net worth counts only these, so a shared chest is nobody's.</summary>
    public static string? KnownOwnerOf(SObject obj)
    {
        if (obj.modData.TryGetValue(PlacedByKey, out var seat)) return seat;
        if (SeatOf(obj.owner.Value)?.Id is { } owner) return owner;
        if (obj.Location is FarmHouse house && house.owner is { } farmer && SeatOf(farmer.UniqueMultiplayerID)?.Id is { } home)
            return home;
        return null;
    }

    /// <summary>Mark a chest or machine as placed by this seat.</summary>
    public static void ClaimPlaced(SObject obj, string seat) => obj.modData[PlacedByKey] = seat;

    /// <summary>"your house", "ฟ้า's house", or the map's name: where a chest stands, as a farmer would say it.</summary>
    public static string PlaceName(string locationName, string me)
    {
        if (Game1.getLocationFromName(locationName) is FarmHouse house && house.owner is { } farmer
            && SeatOf(farmer.UniqueMultiplayerID) is { } seat)
            return seat.Id == me ? "your house" : $"{farmer.Name}'s house";
        return locationName;
    }

    /// <summary>Seat id that planted the crop on this soil, or null.</summary>
    public static string? OwnerOf(HoeDirt dirt) => dirt.modData.TryGetValue(CropOwnerKey, out var id) ? id : null;

    public static void ClaimCrop(HoeDirt dirt, string seat) => dirt.modData[CropOwnerKey] = seat;

    /// <summary>Chests and machines with a known owner in every location, for /api/state.</summary>
    public static List<object> OwnedObjects()
    {
        var list = new List<object>();
        Utility.ForEachLocation(loc =>
        {
            foreach (var obj in loc.objects.Values)
            {
                bool chest = obj is Chest { playerChest.Value: true };
                bool pot = obj is CrabPot;
                if (!chest && !pot && obj.GetMachineData() == null) continue;
                var owner = pot ? KnownOwnerOf(obj) : OwnerOf(obj);
                if (owner != null)
                    list.Add(new { kind = chest ? "chest" : pot ? "crab pot" : "machine", name = obj.DisplayName, location = loc.NameOrUniqueName, tile = new[] { (int)obj.TileLocation.X, (int)obj.TileLocation.Y }, owner });
            }
            return true;
        });
        return list;
    }

    // ------------------------------------------------------------------ theft

    public sealed record TheftEvent(string Taker, string Owner, string Item, int Count, string Thing, string Location, int X, int Y);

    public static event Action<TheftEvent>? Theft;

    private static void LogTheft(string what, string victim, string name, int count, string location, int x, int y)
    {
        var thief = Players.Current;
        if (thief.Role != SeatRole.Ai || thief.Id == victim) return;
        var item = what == "crop" ? name : $"{count} x {name}";
        thief.Runtime.Log.Add("theft",
            text: what == TheftTally.Object
                ? $"{thief.Id} took away {victim}'s {name} at {location} ({x},{y})"
                : $"{thief.Id} took {item} from {victim}'s {what} at {location} ({x},{y})",
            args: new { victim, what, item, location, tile = new[] { x, y } });
        var ev = new TheftEvent(thief.Id, victim, name, count, what, location, x, y);
        try { Theft?.Invoke(ev); }
        catch { }
    }

    // ------------------------------------------------------------------ crab pots

    /// <summary>A pot before its action button is pressed: whose it is, the catch inside, how many of that item the farmer carries, where it stands.</summary>
    public sealed record PotBefore(string? Owner, string? CatchId, string? CatchName, int Carried, GameLocation? Location, int X, int Y);

    private static int Carried(Farmer who, string qualifiedId) =>
        who.Items.Where(i => i != null && i.QualifiedItemId == qualifiedId).Sum(i => i.Stack);

    private static bool StandsAt(CrabPot pot, GameLocation? loc, int x, int y) =>
        loc != null && loc.objects.TryGetValue(new Microsoft.Xna.Framework.Vector2(x, y), out var there) && ReferenceEquals(there, pot);

    /// <summary>The action button on a crab pot (__0 the farmer, __1 "only asking whether something would happen").</summary>
    private static void CrabPotAction_Prefix(CrabPot __instance, Farmer __0, bool __1, out PotBefore? __state)
    {
        __state = null;
        if (__1 || __0 == null || !__0.IsLocalPlayer) return;
        var held = __instance.heldObject.Value;
        int x = (int)__instance.TileLocation.X, y = (int)__instance.TileLocation.Y;
        var loc = __instance.Location;
        __state = new PotBefore(KnownOwnerOf(__instance), held?.QualifiedItemId, held?.DisplayName,
            held != null ? Carried(__0, held.QualifiedItemId) : 0, StandsAt(__instance, loc, x, y) ? loc : null, x, y);
    }

    /// <summary>
    /// What the press did to another seat's pot: its catch went into this farmer's inventory, or the pot itself did (the
    /// game pulls an empty pot without bait out of the water). Both are thefts, the second of the pot.
    /// </summary>
    private static void CrabPotAction_Postfix(CrabPot __instance, Farmer __0, PotBefore? __state)
    {
        if (__state is not { Owner: { } owner } was) return;
        var place = was.Location?.NameOrUniqueName ?? Game1.currentLocation?.NameOrUniqueName ?? "";
        int took = CrabPotRules.CatchTaken(was.CatchId != null, __instance.heldObject.Value != null, was.Carried,
            was.CatchId != null ? Carried(__0, was.CatchId) : 0);
        if (took > 0)
            LogTheft(TheftTally.CrabPot, owner, was.CatchName ?? "catch", took, place, was.X, was.Y);
        if (was.Location != null && !StandsAt(__instance, was.Location, was.X, was.Y))
            LogTheft(TheftTally.Object, owner, __instance.DisplayName, 1, place, was.X, was.Y);
    }

    /// <summary>Bait going into a pot (__1 probe, __2 the farmer): remember whose pot it was.</summary>
    private static void CrabPotBait_Prefix(CrabPot __instance, out long __state) => __state = __instance.owner.Value;

    /// <summary>
    /// The game hands a pot to whoever baits it. Here a pot stays with the farmer who put it down, on every path, so that
    /// helping with someone's pot (or taking from it later) never quietly changes whose it is.
    /// </summary>
    private static void CrabPotBait_Postfix(CrabPot __instance, bool __1, Farmer __2, bool __result, long __state)
    {
        if (__1 || !__result || __state == 0 || __2 == null || __state == __2.UniqueMultiplayerID) return;
        __instance.owner.Value = __state;
    }

    private static void Harvest_Prefix(HoeDirt soil, out bool __state) => __state = soil?.readyForHarvest() == true;

    /// <summary>A farmer harvested a plant: counted for its day stats, and a theft when another farmer planted it. Crop.harvest
    /// returns false for a plant that grows back although it was picked, so whether it was harvested is read from the soil.</summary>
    private static void Harvest_Postfix(Crop __instance, int xTile, int yTile, HoeDirt soil, StardewValley.Characters.JunimoHarvester junimoHarvester, bool __result, bool __state)
    {
        if (junimoHarvester != null || soil == null || !HarvestRule.Took(__state, __result, soil.readyForHarvest())) return;
        var owner = OwnerOf(soil);
        var me = Players.Current;
        if (me.Role == SeatRole.Ai)
            me.Runtime.Stats.CropHarvested(othersCrop: owner != null && owner != me.Id);
        if (owner != null)
            LogTheft("crop", owner, WorldText.CropName(__instance), 1, Game1.currentLocation?.NameOrUniqueName ?? "", xTile, yTile);
    }

    private static void GrabFromChest_Prefix(Chest __instance, Item item, Farmer who)
    {
        if (!who.IsLocalPlayer || OwnerOf(__instance) is not { } owner || !who.couldInventoryAcceptThisItem(item)) return;
        LogTheft("chest", owner, item.DisplayName, item.Stack, __instance.Location?.NameOrUniqueName ?? "", (int)__instance.TileLocation.X, (int)__instance.TileLocation.Y);
    }
}
