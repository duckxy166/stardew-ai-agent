using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace StardewMCP.Agent;

/// <summary>
/// Game-free rules of walking up to things, shared by <see cref="WalkController"/> and talk_to. No game types, so the
/// unit tests (mod/StardewMCP.Tests) compile this file.
/// </summary>
public static class WalkMath
{
    public const int TileSize = 64;

    /// <summary>
    /// The game's own test (PathFindController.moveCharacter) for a walker standing on a tile of its route: its bounding
    /// box inside the tile narrowed by 2 px on each side (or, for a box wider than that such as a horse, its centre inside
    /// it), and its bottom edge at least 2 px above the tile's.
    /// </summary>
    public static bool OnTile(int tileX, int tileY, int boxX, int boxY, int boxWidth, int boxHeight)
    {
        int left = tileX * TileSize + 2, width = TileSize - 4, top = tileY * TileSize, height = TileSize;
        bool inside = left <= boxX && boxX + boxWidth <= left + width && top <= boxY && boxY + boxHeight <= top + height;
        int cx = boxX + boxWidth / 2, cy = boxY + boxHeight / 2;
        bool centre = boxWidth > width && left <= cx && cx < left + width && top <= cy && cy < top + height;
        return (inside || centre) && top + height - (boxY + boxHeight) >= 2;
    }

    /// <summary>
    /// Steer the wide mounted box to the next waypoint by its centre, matching the game's own wide-box arrival test.
    /// The base controller compares both horizontal edges against the narrower tile first; for a valid left-lane
    /// north/south turn this incorrectly moves east into the adjacent wall instead of maintaining that lane.
    /// </summary>
    public static int WideBoxDirection(int tileX, int tileY, int boxX, int boxY, int boxWidth, int boxHeight)
    {
        int left = tileX * TileSize + 2, right = (tileX + 1) * TileSize - 2;
        int centerX = boxX + boxWidth / 2;
        if (centerX < left) return 1;
        if (centerX >= right) return 3;
        if (boxY <= tileY * TileSize) return 2;
        if (boxY + boxHeight >= (tileY + 1) * TileSize - 2) return 0;
        return -1;
    }

    /// <summary>
    /// Whether the action button reaches <paramref name="target"/> from <paramref name="me"/>: the game checks a tile
    /// within one of the farmer's own, diagonals included (Utility.tileWithinRadiusOfPlayer).
    /// </summary>
    public static bool InReach(Point me, Point target) =>
        Math.Abs(me.X - target.X) <= 1 && Math.Abs(me.Y - target.Y) <= 1;

    /// <summary>The eight tiles around <paramref name="p"/>: the four sides first, then the corners.</summary>
    public static IEnumerable<Point> Around(Point p)
    {
        yield return new Point(p.X, p.Y - 1);
        yield return new Point(p.X + 1, p.Y);
        yield return new Point(p.X, p.Y + 1);
        yield return new Point(p.X - 1, p.Y);
        yield return new Point(p.X - 1, p.Y - 1);
        yield return new Point(p.X + 1, p.Y - 1);
        yield return new Point(p.X + 1, p.Y + 1);
        yield return new Point(p.X - 1, p.Y + 1);
    }

    /// <summary>
    /// What <c>WalkController.BuildingLayer_Postfix</c> makes of the game's <c>shouldCollideWithBuildingLayer</c>: a farmer our
    /// walk drives keeps colliding with walls (the game's own answer is false for anyone with a controller); everyone else
    /// keeps the game's answer.
    /// </summary>
    public static bool CollidesWithWalls(bool gameSays, bool isFarmer, bool walkedByWalkController) =>
        gameSays || (isFarmer && walkedByWalkController);

    /// <summary>
    /// Where a farmer can stand to take a warp the game's way: on the warp tile itself when it can be stood on (walking onto it
    /// warps), otherwise on an open tile beside it (four sides), from which one step toward it makes the game warp the farmer
    /// (Farmer.MovePositionImpl checks warps before walls, so a warp on a wall or off the map edge works from there). Empty when
    /// neither exists: a keyboard player could not take that warp either (Beach (67,-1) to Town, behind the rocks).
    /// </summary>
    public static List<Point> WarpStands(Point warp, Func<int, int, bool> canStand)
    {
        if (canStand(warp.X, warp.Y)) return new List<Point> { warp };
        var stands = new List<Point>();
        foreach (var p in Around(warp))
        {
            if (Math.Abs(p.X - warp.X) + Math.Abs(p.Y - warp.Y) != 1) continue; // diagonals: no single step reaches the warp
            if (canStand(p.X, p.Y)) stands.Add(p);
        }
        return stands;
    }

    /// <summary>
    /// Whether the game answered a step into a warp: it took the farmer off the map or started the warp, or it opened a menu
    /// instead. A festival in co-op opens its "festivalStart" ready check (Game1.warpFarmer) and warps only once every farmer
    /// is in; before its hours it shows a message. Either is the game's answer, for travel_to to deal with, not a refused step
    /// (Egg Festival, Exp7: the first two farmers were told "the game did not let you step onto it" at 1/3 and 2/3).
    /// </summary>
    public static bool StepAnswered(bool leftMap, bool warping, bool menuOpened) => leftMap || warping || menuOpened;

    /// <summary>Tiles between two tiles when moving in eight directions (the larger of the two axis distances).</summary>
    public static int Steps(Point a, Point b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
}
