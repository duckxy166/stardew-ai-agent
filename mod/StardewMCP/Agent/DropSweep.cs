using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StardewMCP.Agent;

/// <summary>
/// Where to stand to pick up what a felled tree dropped. The trunk breaks four tiles to the side of the stump, and drops only
/// fly to a farmer within about two tiles, so a farmer who stays at the stump leaves about half the wood behind (#114).
/// </summary>
public static class DropSweep
{
    /// <summary>Tiles from a drop that surely pick it up: the game reaches 128 pixels, measured from the farmer's feet.</summary>
    public const int Reach = 1;

    /// <summary>A drop this near (diagonals included) needs no step.</summary>
    public static bool InReach(Point me, Point drop) => Math.Max(Math.Abs(me.X - drop.X), Math.Abs(me.Y - drop.Y)) <= Reach;

    /// <summary>Every tile that picks up at least one of <paramref name="drops"/>; empty when there are none.</summary>
    public static HashSet<Point> Stands(IEnumerable<Point> drops)
    {
        var stands = new HashSet<Point>();
        foreach (var d in drops)
            for (int y = d.Y - Reach; y <= d.Y + Reach; y++)
                for (int x = d.X - Reach; x <= d.X + Reach; x++)
                    stands.Add(new Point(x, y));
        return stands;
    }
}
