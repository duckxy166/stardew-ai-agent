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

    /// <summary>A villager's bedroom door this farmer may not pass (not walkable either): a lift never crosses it.</summary>
    bool IsLockedDoor(int x, int y) => false;

    /// <summary>
    /// Open water. Walkable when the game lets the farmer stand there (the planks of the bridge before the Mine, Season 1
    /// day 5: a walk that refused all water cut the way to the Mine); a lift never lands on it, and a farmer standing in it
    /// with no way to the goal is lifted to the shore from further away.
    /// </summary>
    bool IsWater(int x, int y) => false;

    /// <summary>The same map with villagers out of the way, or null when this grid doesn't count them: one who closes the only way
    /// out steps aside, so a walk waits for them where a wall needs a lift.</summary>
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

    public bool IsLockedDoor(int x, int y) => _inner.IsLockedDoor(x, y);

    public bool IsWater(int x, int y) => _inner.IsWater(x, y);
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

    /// <summary>Tiles expanded before giving up; big maps (Farm, Forest) need tens of thousands.</summary>
    private const int ExpandLimit = 60000;

    /// <summary>A start whose whole walkable area is at most this many tiles is shut in (see <see cref="FindPathToAny"/>).</summary>
    private const int PocketLimit = 24;

    /// <summary>How far (in tiles, any direction) a farmer shut in a pocket may be lifted out to open ground.</summary>
    private const int PocketJump = 3;

    /// <summary>How far a farmer found standing in water may be lifted out to the shore.</summary>
    private const int WaterJump = 10;

    /// <summary>Areas next to a shut-in start that are tried before giving up.</summary>
    private const int PocketTries = 4;

    private static readonly Point[] Moves = { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) };
    private static readonly Point[] Diagonals = { new(1, -1), new(1, 1), new(-1, 1), new(-1, -1) };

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
    /// A start walled in on all four sides may step out diagonally: the farmer is wedged into a wall (a villager walked
    /// through it), and the first step of such a route is the one tile the walk snaps the farmer onto.
    /// A start shut in a pocket of at most <see cref="PocketLimit"/> tiles that leads nowhere is lifted out the same way: the
    /// route starts on the nearest open tile within <see cref="PocketJump"/> that leads to the goal (Season 1 day 1: a
    /// farmer who closed Willy's "gone fishing" letter stood in a pocket beside the Fish Shop at Beach (29,32), and every
    /// walk, travel and go_to_bed failed until the night).
    /// </summary>
    public List<Vector2>? FindPathToAny(IWalkableGrid grid, Vector2 start, IEnumerable<Point> goals)
    {
        var from = new Point((int)start.X, (int)start.Y);
        var targets = new HashSet<Point>(goals);
        if (targets.Contains(from))
            return new List<Vector2>();
        targets.RemoveWhere(t => !Walkable(grid, t));
        if (targets.Count == 0)
            return null;

        var route = Search(grid, from, targets, out var reached);
        // Not around villagers kept out of the way: a lift past them would jump through Sam in his door, not wait for him.
        // Standing in water with no way to the goal (Season 1 day 2: a lift put ฟ้า in the river at Town, where the game let
        // her wade but never back over the bank) is a pocket whatever its size, and the shore may be further than a jump.
        bool inWater = grid.IsWater(from.X, from.Y);
        if (route != null || reached == null || (reached.Count > PocketLimit && !inWater) || grid is AvoidingGrid)
            return route;
        // A pocket closed by a villager's locked bedroom door is that door doing its job (the stairs into SebastianRoom): a
        // lift over it put the farmer inside a room it can't walk out of (Season 1 day 1, 2026-12-04).
        if (BesideLockedDoor(grid, reached))
            return null;

        // Shut in by a villager standing in the only way out: walk up to them, the walk waits until they step aside.
        if (grid.WithoutVillagers is { } empty && new Pathfinder().Search(empty, from, targets, out _, stepOutDiagonally: false) is { } through)
            return through;

        // Shut in: walk on from the nearest open tile outside the area that can reach the goal (a few tries, one per area),
        // never a water tile.
        int jump = inWater ? WaterJump : PocketJump;
        var outside = new List<Point>();
        for (int dx = -jump; dx <= jump; dx++)
            for (int dy = -jump; dy <= jump; dy++)
            {
                var t = new Point(from.X + dx, from.Y + dy);
                if (!reached.Contains(t) && Walkable(grid, t) && !grid.IsWater(t.X, t.Y))
                    outside.Add(t);
            }
        var tried = new HashSet<Point>();
        int tries = 0;
        foreach (var t in outside.OrderBy(t => Math.Abs(t.X - from.X) + Math.Abs(t.Y - from.Y)).ThenBy(t => t.Y).ThenBy(t => t.X))
        {
            if (tried.Contains(t))
                continue; // part of an area already tried
            if (targets.Contains(t))
                return new List<Vector2> { t.ToVector2() };
            if (++tries > PocketTries)
                break;
            var rest = Search(grid, t, targets, out var area, stepOutDiagonally: false); // only the first tile is snapped onto
            if (rest != null)
            {
                rest.Insert(0, t.ToVector2());
                return rest;
            }
            if (area == null)
                break; // a big open map that still can't reach the goal: a lift would not help
            tried.UnionWith(area);
        }
        return null;
    }

    /// <summary>Whether <paramref name="route"/> begins with a lift: its first tile is not a plain step away, so the farmer must be put on it.</summary>
    public static bool StartsWithLift(Point from, IReadOnlyList<Vector2> route) =>
        route.Count > 0 && Math.Abs(route[0].X - from.X) + Math.Abs(route[0].Y - from.Y) != 1;

    /// <summary>Whether a locked bedroom door is next to (four sides) any tile of <paramref name="area"/>.</summary>
    public static bool BesideLockedDoor(IWalkableGrid grid, IEnumerable<Point> area) =>
        area.Any(t => Moves.Any(m => grid.IsLockedDoor(t.X + m.X, t.Y + m.Y)));

    /// <summary>
    /// The A* itself. <paramref name="reached"/> is every tile it stood on when it ran out of tiles without finding a goal
    /// (the start's whole walkable area), or null when it found one or gave up at <see cref="ExpandLimit"/>.
    /// </summary>
    private List<Vector2>? Search(IWalkableGrid grid, Point from, HashSet<Point> targets, out HashSet<Point>? reached, bool stepOutDiagonally = true)
    {
        reached = null;

        var steps = new Dictionary<Point, int> { [from] = 0 };
        var parent = new Dictionary<Point, Point>();
        var done = new HashSet<Point>();
        var frontier = new PriorityQueue<Point, int>();
        frontier.Enqueue(from, Nearest(from, targets));
        if (stepOutDiagonally && BoxedIn(grid, from))
        {
            done.Add(from);
            foreach (var move in Diagonals)
            {
                var next = new Point(from.X + move.X, from.Y + move.Y);
                if (!Walkable(grid, next))
                    continue;
                steps[next] = 1;
                parent[next] = from;
                frontier.Enqueue(next, 1 + Nearest(next, targets));
            }
        }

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
                frontier.Enqueue(next, cost + Nearest(next, targets));
            }
        }
        reached = done;
        return null;
    }

    /// <summary>No tile to the four sides of <paramref name="tile"/> can be stood on.</summary>
    private bool BoxedIn(IWalkableGrid grid, Point tile)
    {
        foreach (var move in Moves)
            if (Walkable(grid, new Point(tile.X + move.X, tile.Y + move.Y)))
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
