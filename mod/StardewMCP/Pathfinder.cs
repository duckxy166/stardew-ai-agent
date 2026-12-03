using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;

namespace StardewMCP;

/// <summary>
/// Plans walking routes for the farmer inside one location: A* over the four cardinal
/// moves, where a tile counts as walkable when the game's own collision check lets the
/// farmer stand on it.
/// </summary>
public partial class Pathfinder
{
    // The search itself (and the IWalkableGrid it runs over) lives in PathSearch.cs, which has no
    // game types so the unit tests can compile it. This half asks the game's collision check.

    /// <summary>
    /// Route from <paramref name="start"/> to <paramref name="goal"/> as the tiles to step on in
    /// order, excluding the start tile and ending on the goal. Empty when already there, null when
    /// the goal can't be stood on or can't be reached.
    /// </summary>
    public List<Vector2>? FindPath(GameLocation location, Vector2 start, Vector2 goal) =>
        FindPath(new LocationGrid(location), start, goal);

    /// <summary>As <see cref="FindPath(GameLocation, Vector2, Vector2)"/>, never stepping on <paramref name="avoid"/> (where villagers stand).</summary>
    public List<Vector2>? FindPath(GameLocation location, Vector2 start, Vector2 goal, ISet<Point> avoid) =>
        FindPath(new AvoidingGrid(new LocationGrid(location), avoid), start, goal);

    /// <summary>
    /// As <see cref="FindPath(GameLocation, Vector2, Vector2)"/>, stepping through villagers as if they weren't there: for a
    /// walk whose only way is where a villager stands (Sam in his front door). The walk then waits for them to step aside.
    /// </summary>
    public List<Vector2>? FindPathThroughVillagers(GameLocation location, Vector2 start, Vector2 goal) =>
        FindPath(new LocationGrid(location, ignoreVillagers: true), start, goal);

    /// <summary>Route to the nearest of <paramref name="goals"/> by walking (see <see cref="FindPathToAny(IWalkableGrid, Vector2, IEnumerable{Point})"/>).</summary>
    public List<Vector2>? FindPathToAny(GameLocation location, Vector2 start, IEnumerable<Point> goals) =>
        FindPathToAny(new LocationGrid(location), start, goals);

    /// <summary>
    /// Whether the farmer could stand on this tile right now: inside the map and not colliding
    /// with anything the game would stop the player on (walls, water, objects, crops with
    /// trellises, trees, buildings, furniture, villagers, animals).
    /// </summary>
    public static bool IsWalkable(GameLocation location, int x, int y) => IsWalkable(location, x, y, ignoreVillagers: false);

    /// <summary>As <see cref="IsWalkable(GameLocation, int, int)"/>; <paramref name="ignoreVillagers"/> leaves villagers and
    /// other farmers out (the game's own pathfinding flag skips them).</summary>
    public static bool IsWalkable(GameLocation location, int x, int y, bool ignoreVillagers)
    {
        if (!location.isTileOnMap(x, y))
            return false;

        // A bedroom door stays locked while it stands open: the game keeps "Door Name" as a TouchAction on the Back layer and
        // pushes a farmer without 2 hearts back off the tile, from either side. Season 1 day 1: talk_to walked ฟ้า through
        // Vincent's open door, then every way out of his room bumped that lock until ฟ้า passed out at 2:00.
        if (Pathfinder.DoorLocks(location.doesTileHaveProperty(x, y, "TouchAction", "Back"), n => MayEnterRoom(Game1.player, n)))
            return false;

        // Same footprint the game uses for a farmer standing on the tile.
        var feet = new Rectangle(x * Game1.tileSize + 8, y * Game1.tileSize + 16, 48, 32);
        if (!location.isCollidingPosition(feet, Game1.viewport, true, 0, false, Game1.player, pathfinding: ignoreVillagers))
            return true;

        return CanPassDoor(location, x, y, Game1.player);
    }

    public static bool CanPassDoor(GameLocation location, int x, int y, Farmer? who)
    {
        if (who == null) return false;
        var action = location.doesTileHaveProperty(x, y, "Action", "Buildings");
        if (string.IsNullOrEmpty(action)) return false;
        var parts = action.Split(' ');
        if (!parts[0].Equals("Door", StringComparison.OrdinalIgnoreCase)) return false;
        return !DoorLocks(action, n => MayEnterRoom(who, n));
    }

    /// <summary>The game's own test for a villager's bedroom door: 2+ hearts, married, or the door already unlocked once.</summary>
    private static bool MayEnterRoom(Farmer? who, string name) =>
        who != null && (who.getFriendshipHeartLevelForNPC(name) >= 2 || who.spouse == name || who.mailReceived.Contains("doorUnlock" + name));

    /// <summary>The game's collision check as an <see cref="IWalkableGrid"/>.</summary>
    private sealed class LocationGrid : IWalkableGrid
    {
        private readonly GameLocation _location;
        private readonly bool _ignoreVillagers;

        public LocationGrid(GameLocation location, bool ignoreVillagers = false) { _location = location; _ignoreVillagers = ignoreVillagers; }

        public bool IsWalkable(int x, int y) => Pathfinder.IsWalkable(_location, x, y, _ignoreVillagers);
    }
}
