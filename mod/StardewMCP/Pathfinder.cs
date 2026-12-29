using System;
using System.Collections.Generic;
using System.Linq;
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
        Riding ? FindMounted(location, start, new[] { new Point((int)goal.X, (int)goal.Y) }, false)
            : FindPath(new LocationGrid(location), start, goal);

    /// <summary>As <see cref="FindPath(GameLocation, Vector2, Vector2)"/>, never stepping on <paramref name="avoid"/> (where villagers stand).</summary>
    public List<Vector2>? FindPath(GameLocation location, Vector2 start, Vector2 goal, ISet<Point> avoid) =>
        Riding ? FindMounted(location, start, new[] { new Point((int)goal.X, (int)goal.Y) }, false, avoid)
            : FindPath(new AvoidingGrid(new LocationGrid(location), avoid), start, goal);

    /// <summary>
    /// As <see cref="FindPath(GameLocation, Vector2, Vector2)"/>, stepping through villagers as if they weren't there: for a
    /// walk whose only way is where a villager stands (Sam in his front door). The walk then waits for them to step aside.
    /// </summary>
    public List<Vector2>? FindPathThroughVillagers(GameLocation location, Vector2 start, Vector2 goal, ISet<Point>? avoid = null)
    {
        if (Riding) return FindMounted(location, start, new[] { new Point((int)goal.X, (int)goal.Y) }, true, avoid);
        IWalkableGrid grid = new LocationGrid(location, ignoreVillagers: true);
        return FindPath(avoid == null ? grid : new AvoidingGrid(grid, avoid), start, goal);
    }

    /// <summary>Route to the nearest of <paramref name="goals"/> by walking (see <see cref="FindPathToAny(IWalkableGrid, Vector2, IEnumerable{Point})"/>).</summary>
    public List<Vector2>? FindPathToAny(GameLocation location, Vector2 start, IEnumerable<Point> goals) =>
        Riding ? FindMounted(location, start, goals, false) : FindPathToAny(new LocationGrid(location), start, goals);

    private static bool Riding => Game1.player?.mount is { } horse && !horse.dismounting.Value;

    private static int MountedOffset()
    {
        int x = Game1.player.GetBoundingBox().Center.X;
        return (x % Game1.tileSize + Game1.tileSize) % Game1.tileSize;
    }

    private static List<Vector2>? FindMounted(GameLocation location, Vector2 start, IEnumerable<Point> goals,
        bool ignoreVillagers, ISet<Point>? avoid = null) =>
        MountedPathSearch.Find(new Point((int)start.X, (int)start.Y), MountedOffset(),
            // A goal nobody can stand on would search the whole map before it fails.
            goals.Where(g => g == start.ToPoint() || IsWalkable(location, g.X, g.Y, ignoreVillagers)),
            step => IsMountedWalkable(location, step, ignoreVillagers), avoid);

    private static bool IsMountedWalkable(GameLocation location, MountedPathSearch.Step step, bool ignoreVillagers)
    {
        var horse = Game1.player.mount!;
        // Normally 96x32 in 1.6.15. Read the horse's positioning sprite width, not a temporary gate-squeezed box.
        var feet = MountedPathSearch.At(step, horse.GetSpriteWidthForPositioning() * 3, horse.GetBoundingBox().Height);
        foreach (var tile in feet.Tiles())
        {
            if (!location.isTileOnMap(tile.X, tile.Y)) return false;
            if (DoorLocks(location.doesTileHaveProperty(tile.X, tile.Y, "TouchAction", "Back"),
                    n => MayEnterRoom(Game1.player, n))) return false;
            // The collision call can skip walls the current player's box overlaps. Check all touched tiles explicitly.
            if (!OnSuspensionBridge(location, tile.X, tile.Y) && WallOn(location, tile.X, tile.Y)) return false;
        }
        return CollisionFree(location, new Rectangle(feet.Left, feet.Top, feet.Width, feet.Height), ignoreVillagers);
    }

    /// <summary>
    /// Whether the farmer could stand on this tile right now: inside the map and not colliding
    /// with anything the game would stop the player on (walls, water, objects, crops with
    /// trellises, trees, buildings, furniture, villagers, animals). The same answer whatever the farmer is doing: a walk in
    /// progress or the tile it stands on never turns a wall into floor (see <see cref="MapTileBlocks"/>).
    /// </summary>
    public static bool IsWalkable(GameLocation location, int x, int y) => IsWalkable(location, x, y, ignoreVillagers: false);

    /// <summary>As <see cref="IsWalkable(GameLocation, int, int)"/>; <paramref name="ignoreVillagers"/> leaves villagers and
    /// other farmers out (the game's own pathfinding flag skips them).</summary>
    public static bool IsWalkable(GameLocation location, int x, int y, bool ignoreVillagers)
    {
        if (!location.isTileOnMap(x, y))
            return false;
        if (Riding)
        {
            var tile = new Point(x, y);
            // This query has no arrival direction. Report standability in either lane or at the current offset;
            // the mounted route search itself preserves the lane from one step to the next.
            return new[] { MountedPathSearch.EastArrival, MountedPathSearch.WestArrival, MountedOffset() }
                .Any(offset => IsMountedWalkable(location, new MountedPathSearch.Step(tile, offset), ignoreVillagers));
        }

        // A bedroom door stays locked while it stands open: the game keeps "Door Name" as a TouchAction on the Back layer and
        // pushes a farmer without 2 hearts back off the tile, from either side. Season 1 day 1: talk_to walked ฟ้า through
        // Vincent's open door, then every way out of his room bumped that lock until ฟ้า passed out at 2:00.
        if (Pathfinder.DoorLocks(location.doesTileHaveProperty(x, y, "TouchAction", "Back"), n => MayEnterRoom(Game1.player, n)))
            return false;

        // A suspension bridge (Ginger Island): the game lets a farmer on it pass anywhere inside its bounds, over the
        // Buildings tiles of its ends and the chasm (GameLocation.isCollidingPosition, farmer.onBridge).
        if (OnSuspensionBridge(location, x, y))
            return true;

        // Same footprint the game uses for a farmer standing on the tile. Asked with the farmer itself (objects, villagers,
        // events), so the game's map-layer rule is asked again without the two things that depend on the farmer: a controller
        // walking it makes the game skip the Buildings layer, and the tile its own corners stand in is skipped. Planning
        // while a walk was still on (talk_to following a villager) routed ฟ้า through the wall beside Willy's shop into
        // Beach (29,32), where the walk ended and left her inside the wall (tester, Exp6 walk-area, 2026-12-16).
        if (WallOn(location, x, y))
            return CanPassDoor(location, x, y, Game1.player);
        // Asked through the six-argument overload, the one Farmer.MovePositionImpl asks when a farmer moves: every location's
        // own blockers are overrides of it (Mountain's landslide, which the ten-argument call skipped, so a plan walked a farmer
        // into it on day 1 and left it at (49,7); also the Railroad train, the Desert merchant, Beach's old mariner, Ginger
        // Island's boulder and turtles), and it ends in the ten-argument checks of FarmHouse, Forest, the island maps and the
        // Volcano. That overload has no flags, so Collision_Prefix sets them on the base check while Planning is on: villagers
        // left out when asked, and no collision effects (a plan must not shake grass, slow the farmer or push pets, animals
        // and villagers it only asks about).
        var feet = new Rectangle(x * Game1.tileSize + 8, y * Game1.tileSize + 16, 48, 32);
        return CollisionFree(location, feet, ignoreVillagers) || CanPassDoor(location, x, y, Game1.player);
    }

    private static bool CollisionFree(GameLocation location, Rectangle feet, bool ignoreVillagers)
    {
        Planning = true;
        PlanningIgnoresVillagers = ignoreVillagers;
        try { return !location.isCollidingPosition(feet, Game1.viewport, true, 0, false, Game1.player); }
        finally { Planning = false; }
    }

    /// <summary>True while <see cref="IsWalkable(GameLocation, int, int, bool)"/> asks the game's collision check (game thread only).</summary>
    private static bool Planning;

    /// <summary>The <c>ignoreVillagers</c> of the question being asked while <see cref="Planning"/>.</summary>
    private static bool PlanningIgnoresVillagers;

    /// <summary>
    /// Harmony prefix on the base <c>GameLocation.isCollidingPosition</c> (the ten-argument one every override ends in): while a
    /// plan asks, villagers count or not as the plan asked (the game's pathfinding flag) and there are no collision effects,
    /// whatever an override passed on.
    /// </summary>
    internal static void Collision_Prefix(ref bool pathfinding, ref bool skipCollisionEffects)
    {
        if (!Planning) return;
        pathfinding = PlanningIgnoresVillagers;
        skipCollisionEffects = true;
    }

    /// <summary>The tile lies inside one of the location's suspension bridges (IslandNorth, IslandSecret).</summary>
    private static bool OnSuspensionBridge(GameLocation location, int x, int y)
    {
        var bridges = location switch
        {
            StardewValley.Locations.IslandNorth n => n.suspensionBridges,
            StardewValley.Locations.IslandSecret s => s.suspensionBridges,
            _ => null,
        };
        if (bridges == null) return false;
        foreach (var b in bridges)
            if (b.bridgeBounds.Contains(x * Game1.tileSize + Game1.tileSize / 2, y * Game1.tileSize + Game1.tileSize / 2))
                return true;
        return false;
    }

    /// <summary>No tile to the four sides of <paramref name="tile"/> can be stood on (see <see cref="BoxedIn(IWalkableGrid, Point)"/>).</summary>
    public static bool BoxedIn(GameLocation location, Point tile) => BoxedIn(new LocationGrid(location), tile);

    /// <summary>The game's map-layer collision on this tile for any farmer, whatever it is doing (<see cref="MapTileBlocks"/>).</summary>
    public static bool WallOn(GameLocation location, int x, int y)
    {
        var back = location.map.GetLayer("Back")?.Tiles[x, y];
        var bld = location.map.GetLayer("Buildings")?.Tiles[x, y];
        return MapTileBlocks(
            back == null ? null : back.TileIndexProperties.ContainsKey, back == null ? null : back.Properties.ContainsKey,
            bld == null ? null : bld.TileIndexProperties.ContainsKey, bld == null ? null : bld.Properties.ContainsKey);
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

    /// <summary>The tile's "Door Name..." property, standing open (TouchAction on Back) or shut (Action on Buildings), or null.</summary>
    private static string? DoorAction(GameLocation location, int x, int y)
    {
        foreach (var (key, layer) in new[] { ("TouchAction", "Back"), ("Action", "Buildings") })
        {
            var action = location.doesTileHaveProperty(x, y, key, layer);
            if (action != null && action.StartsWith("Door ", StringComparison.OrdinalIgnoreCase)) return action;
        }
        return null;
    }

    /// <summary>Whether the tile is a villager's bedroom door the current farmer may not pass, open or shut.</summary>
    public static bool IsLockedDoor(GameLocation location, int x, int y) =>
        location.isTileOnMap(x, y) && DoorLocks(DoorAction(location, x, y), n => MayEnterRoom(Game1.player, n));

    /// <summary>
    /// A locked bedroom door next to the area the farmer can walk to from <paramref name="start"/> (searched up to 400 tiles),
    /// with the villagers whose room it is; null when there is none. Says why a walk has no path (the stairs into SebastianRoom).
    /// </summary>
    public static (Point Door, string[] Owners)? LockedDoorBeside(GameLocation location, Point start)
    {
        var seen = new HashSet<Point> { start };
        var queue = new Queue<Point>(seen);
        while (queue.Count > 0 && seen.Count < 400)
        {
            var t = queue.Dequeue();
            foreach (var m in Moves)
            {
                var n = new Point(t.X + m.X, t.Y + m.Y);
                if (seen.Contains(n)) continue;
                if (IsLockedDoor(location, n.X, n.Y))
                {
                    var owners = DoorAction(location, n.X, n.Y)!.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Skip(1).Where(s => !int.TryParse(s, out _)).ToArray();
                    return (n, owners);
                }
                if (IsWalkable(location, n.X, n.Y)) { seen.Add(n); queue.Enqueue(n); }
            }
        }
        return null;
    }

    /// <summary>The game's collision check as an <see cref="IWalkableGrid"/>.</summary>
    private sealed class LocationGrid : IWalkableGrid
    {
        private readonly GameLocation _location;
        private readonly bool _ignoreVillagers;

        public LocationGrid(GameLocation location, bool ignoreVillagers = false) { _location = location; _ignoreVillagers = ignoreVillagers; }

        public bool IsWalkable(int x, int y) => Pathfinder.IsWalkable(_location, x, y, _ignoreVillagers);

        public IWalkableGrid? WithoutVillagers => _ignoreVillagers ? null : new LocationGrid(_location, ignoreVillagers: true);
    }
}
