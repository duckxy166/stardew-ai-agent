using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace StardewMCP;

/// <summary>
/// Which tiles a route may step on. The game side answers with its own collision check
/// (<c>Pathfinder.IsWalkable</c>); the unit tests answer from a plain text map.
/// </summary>
public interface IWalkableGrid
{
    bool IsWalkable(int x, int y);

    /// <summary>The same map with villagers out of the way, or null when this grid doesn't count them: one who closes the only way
    /// out steps aside, so a walk waits for them.</summary>
    IWalkableGrid? WithoutVillagers => null;
}

/// <summary>
/// A grid that also counts some tiles as blocked: where villagers stand, for a walk that got stuck on one. Ported from
/// Pichaya31847/stardew-ai-agent (MIT, commit 7d4f2fe).
/// </summary>
public sealed class AvoidingGrid : IWalkableGrid
{
    private readonly IWalkableGrid _inner;
    private readonly ISet<Point> _avoid;

    public AvoidingGrid(IWalkableGrid inner, ISet<Point> avoid) { _inner = inner; _avoid = avoid; }

    public bool IsWalkable(int x, int y) => !_avoid.Contains(new Point(x, y)) && _inner.IsWalkable(x, y);
}

// Game-free half of Pathfinder: the search itself only needs Point and Vector2, so the unit
// tests (mod/StardewMCP.Tests) compile this file without any Stardew assembly.
public partial class Pathfinder
{
    /// <summary>
    /// Whether a bedroom door's lock keeps a farmer off its tile. <paramref name="action"/> is the tile's "Door Name1 Name2"
    /// property; <paramref name="mayEnter"/> says whether the farmer may enter that villager's room (2+ hearts, married, or
    /// the game's "doorUnlock" mail). A plain "Door" (no names) or any other action never locks.
    /// </summary>
    public static bool DoorLocks(string? action, Func<string, bool> mayEnter)
    {
        if (string.IsNullOrWhiteSpace(action)) return false;
        var parts = action.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!parts[0].Equals("Door", StringComparison.OrdinalIgnoreCase) || parts.Length == 1) return false;
        for (int i = 1; i < parts.Length; i++)
            if (!int.TryParse(parts[i], out _) && mayEnter(parts[i])) return false;
        return true;
    }

    /// <summary>
    /// The game's own map-layer rule for a farmer on a tile (GameLocation.isCollidingPosition): a Back tile with "Passable" or
    /// "TemporaryBarrier" blocks, and so does any Buildings tile without "Shadow" or "Passable". The game skips the Buildings
    /// half for a farmer while a controller walks it (Character.shouldCollideWithBuildingLayer) and skips every tile the
    /// farmer's own corners stand in; a plan must do neither, or a farmer inside a wall, or one being walked, finds walls
    /// walkable (Beach (29,32) and Town (64,85), Season 1).
    /// </summary>
    public static bool MapTileBlocks(bool backPassable, bool backTemporaryBarrier, bool hasBuildingsTile, bool buildingsShadow, bool buildingsPassable) =>
        backPassable || backTemporaryBarrier || (hasBuildingsTile && !buildingsShadow && !buildingsPassable);

    /// <summary>
    /// <see cref="MapTileBlocks(bool, bool, bool, bool, bool)"/> read from a tile's two property maps per layer the way
    /// GameLocation.isCollidingPosition reads them: "Passable" from either map, "TemporaryBarrier" from the tile's own map only,
    /// "Shadow" from the tile index's map only. A null layer lookup means the layer has no tile there.
    /// </summary>
    public static bool MapTileBlocks(Func<string, bool>? backIndexHas, Func<string, bool>? backHas, Func<string, bool>? buildingsIndexHas,
        Func<string, bool>? buildingsHas) =>
        MapTileBlocks(
            backHas != null && (backIndexHas!("Passable") || backHas("Passable")),
            backHas != null && backHas("TemporaryBarrier"),
            buildingsHas != null,
            buildingsHas != null && buildingsIndexHas!("Shadow"),
            buildingsHas != null && (buildingsIndexHas!("Passable") || buildingsHas("Passable")));

    /// <summary>Tiles expanded before giving up; big maps (Farm, Forest) need tens of thousands.</summary>
    private const int ExpandLimit = 60000;

    /// <summary>
    /// A start whose whole walkable area is at most this many tiles is shut in: a villager standing in its only way out is
    /// waited for (see <see cref="FindPathToAny"/>).
    /// </summary>
    private const int PocketLimit = 24;

    private static readonly Point[] Moves = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };

    private readonly Dictionary<Point, bool> _walkable = new();

    /// <summary>
    /// Route from <paramref name="start"/> to <paramref name="goal"/> as the tiles to step on in
    /// order, excluding the start tile and ending on the goal. Empty when already there, null when
    /// the goal can't be stood on or can't be reached.
    /// </summary>
    public List<Vector2>? FindPath(IWalkableGrid grid, Vector2 start, Vector2 goal) =>
        FindPathToAny(grid, start, new[] { new Point((int)goal.X, (int)goal.Y) });

    /// <summary>
    /// Route to whichever of <paramref name="goals"/> is the shortest walk away, as the tiles to step on in order,
    /// excluding the start tile and ending on that goal. Empty when <paramref name="start"/> is one of the goals, null
    /// when none of them can be stood on or reached. One search, however many goals (the tiles around a villager).
    /// Every step is a plain one to a tile next to the last: a farmer the game does not let walk out of where it stands
    /// gets no route. Nothing here ever puts a farmer anywhere (the lifts out of walls, pockets and water are gone: the
    /// farmer only got into those by walking through walls while a walk's controller made the game ignore them, which
    /// <c>WalkController.BuildingLayer_Postfix</c> and <c>Pathfinder.IsWalkable</c> now rule out).
    /// </summary>
    public List<Vector2>? FindPathToAny(IWalkableGrid grid, Vector2 start, IEnumerable<Point> goals)
    {
        _walkable.Clear(); // collision answers are valid only for this search
        var from = new Point((int)start.X, (int)start.Y);
        var targets = new HashSet<Point>(goals);
        if (targets.Contains(from))
            return new List<Vector2>();
        targets.RemoveWhere(t => !Walkable(grid, t));
        if (targets.Count == 0)
            return null;

        var route = Search(grid, from, targets, out var reached);
        // Shut in by a villager standing in the only way out (Sam in his front door): walk up to them, the walk waits until
        // they step aside. Not around villagers kept out of the way on purpose (a re-plan after getting stuck on one).
        if (route == null && reached != null && reached.Count <= PocketLimit && grid is not AvoidingGrid
            && grid.WithoutVillagers is { } empty)
            return new Pathfinder().Search(empty, from, targets, out _);
        return route;
    }

    /// <summary>
    /// The A* itself. <paramref name="reached"/> is every tile it stood on when it ran out of tiles without finding a goal
    /// (the start's whole walkable area), or null when it found one or gave up at <see cref="ExpandLimit"/>.
    /// </summary>
    private List<Vector2>? Search(IWalkableGrid grid, Point from, HashSet<Point> targets, out HashSet<Point>? reached)
    {
        reached = null;

        var steps = new Dictionary<Point, int> { [from] = 0 };
        var parent = new Dictionary<Point, Point>();
        var done = new HashSet<Point>();
        var frontier = new PriorityQueue<Point, (int Total, int Remaining)>();
        int initial = Nearest(from, targets);
        frontier.Enqueue(from, (initial, initial));

        while (frontier.TryDequeue(out var tile, out _))
        {
            if (targets.Contains(tile))
                return Unwind(parent, from, tile);
            if (!done.Add(tile))
                continue; // stale queue entry
            if (done.Count > ExpandLimit)
                return null;

            int cost = steps[tile] + 1;
            foreach (var move in Moves)
            {
                var next = new Point(tile.X + move.X, tile.Y + move.Y);
                if (done.Contains(next) || (steps.TryGetValue(next, out int known) && known <= cost))
                    continue;
                if (!Walkable(grid, next))
                    continue;
                steps[next] = cost;
                parent[next] = tile;
                int remaining = Nearest(next, targets);
                // Keep A* optimal; among equal estimated total lengths, explore nearer the goal first.
                frontier.Enqueue(next, (cost + remaining, remaining));
            }
        }
        reached = done;
        return null;
    }

    /// <summary>
    /// No tile to the four sides of <paramref name="tile"/> can be stood on: a farmer standing there can't take a step (it got
    /// into a wall some way the game's own walking does not allow). Only says so; nothing lifts it out.
    /// </summary>
    public static bool BoxedIn(IWalkableGrid grid, Point tile)
    {
        foreach (var move in Moves)
            if (grid.IsWalkable(tile.X + move.X, tile.Y + move.Y))
                return false;
        return true;
    }

    /// <summary>Cached <c>IsWalkable</c>, since one search probes the same tiles repeatedly.</summary>
    private bool Walkable(IWalkableGrid grid, Point tile)
    {
        if (!_walkable.TryGetValue(tile, out bool ok))
            _walkable[tile] = ok = grid.IsWalkable(tile.X, tile.Y);
        return ok;
    }

    private static int Distance(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>Distance to the closest goal: never more than the real walk, so the first goal reached is the nearest.</summary>
    private static int Nearest(Point tile, HashSet<Point> goals)
    {
        int best = int.MaxValue;
        foreach (var goal in goals)
            best = Math.Min(best, Distance(tile, goal));
        return best;
    }

    private static List<Vector2> Unwind(Dictionary<Point, Point> parent, Point from, Point to)
    {
        var route = new List<Vector2>();
        for (var tile = to; tile != from; tile = parent[tile])
            route.Add(tile.ToVector2());
        route.Reverse();
        return route;
    }
}
