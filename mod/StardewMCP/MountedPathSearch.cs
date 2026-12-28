using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace StardewMCP;

/// <summary>
/// Mounted movement uses the horse's real horizontal footprint. The game's controller accepts a wide box
/// when its centre enters a tile: after travelling east the centre is near the left edge, after travelling
/// west near the right edge, and north/south movement retains that lateral alignment.
/// Plan those distinct arrivals instead of treating a horse as a one-tile farmer or requiring three clear columns.
/// </summary>
internal static class MountedPathSearch
{
    internal const int TileSize = 64;
    internal const int EastArrival = 8;
    internal const int WestArrival = 56;
    // Allow normal mounted movement to stop a few pixels short of or past the representative centre.
    private const int ArrivalMargin = 6;
    private const int ExpandLimit = 60000;

    internal readonly record struct Step(Point Tile, int Offset);
    internal readonly record struct Footprint(int Left, int Top, int Width, int Height)
    {
        // The game's collision check samples Right/Bottom rather than Right-1/Bottom-1.
        internal IEnumerable<Point> Tiles()
        {
            static int Tile(int pixel) => (int)Math.Floor(pixel / (double)TileSize);
            for (int y = Tile(Top); y <= Tile(Top + Height); y++)
                for (int x = Tile(Left); x <= Tile(Left + Width); x++)
                    yield return new Point(x, y);
        }
    }

    internal static Footprint At(Step step, int width, int height)
    {
        int margin = step.Offset is EastArrival or WestArrival ? ArrivalMargin : 0;
        return new Footprint(step.Tile.X * TileSize + step.Offset - width / 2 - margin,
            step.Tile.Y * TileSize + (TileSize - height) / 2, width + 2 * margin, height);
    }

    internal static List<Vector2>? Find(Point from, int offset, IEnumerable<Point> goals,
        Func<Step, bool> clear, ISet<Point>? avoid = null)
    {
        var targets = new HashSet<Point>(goals);
        if (targets.Contains(from)) return new List<Vector2>();
        if (targets.Count == 0) return null;
        var start = new Step(from, Math.Clamp(offset, 0, TileSize - 1));
        var costs = new Dictionary<Step, int> { [start] = 0 };
        var parent = new Dictionary<Step, Step>();
        var checkedClear = new Dictionary<Step, bool>();
        var done = new HashSet<Step>();
        var frontier = new PriorityQueue<Step, (int Total, int Remaining)>();
        int Heuristic(Point p) => targets.Min(t => Math.Abs(t.X - p.X) + Math.Abs(t.Y - p.Y));
        int h = Heuristic(from);
        frontier.Enqueue(start, (h, h));
        bool IsClear(Step step)
        {
            if (avoid?.Contains(step.Tile) == true) return false;
            if (!checkedClear.TryGetValue(step, out bool ok))
                checkedClear[step] = ok = clear(step);
            return ok;
        }

        while (frontier.TryDequeue(out var step, out _))
        {
            if (targets.Contains(step.Tile))
            {
                var path = new List<Vector2>();
                for (var p = step; p != start; p = parent[p]) path.Add(p.Tile.ToVector2());
                path.Reverse();
                return path;
            }
            if (!done.Add(step)) continue;
            if (done.Count > ExpandLimit) return null;

            int x = step.Tile.X, y = step.Tile.Y;
            var neighbours = new Step[]
            {
                new(new Point(x, y - 1), step.Offset),
                new(new Point(x + 1, y), EastArrival),
                new(new Point(x, y + 1), step.Offset),
                new(new Point(x - 1, y), WestArrival)
            };
            int cost = costs[step] + 1;
            foreach (var next in neighbours)
            {
                if (done.Contains(next) || (costs.TryGetValue(next, out int known) && known <= cost) || !IsClear(next))
                    continue;
                costs[next] = cost;
                parent[next] = step;
                int remaining = Heuristic(next.Tile);
                frontier.Enqueue(next, (cost + remaining, remaining));
            }
        }
        return null;
    }

    /// <summary>Parking three or four tiles from the doorway keeps the horse clear of the door and its action tile,
    /// even if the game's dismount animation moves the horse slightly.</summary>
    internal static IEnumerable<Point> ParkingTiles(Point door)
    {
        for (int y = door.Y + 1; y <= door.Y + 4; y++)
            for (int x = door.X - 4; x <= door.X + 4; x++)
                if (Math.Max(Math.Abs(x - door.X), y - door.Y) is >= 3 and <= 4)
                    yield return new Point(x, y);
    }

    internal static bool ClearOfDoor(Point me, Point door) =>
        Math.Max(Math.Abs(me.X - door.X), Math.Abs(me.Y - door.Y)) >= 3;
}