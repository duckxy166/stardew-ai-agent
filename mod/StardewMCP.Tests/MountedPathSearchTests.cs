using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class MountedPathSearchTests
{
    private static List<Vector2>? Ride(TextGrid map, Point from, int offset, Point goal, ISet<Point>? avoid = null) =>
        MountedPathSearch.Find(from, offset, new[] { goal },
            step => MountedPathSearch.At(step, 96, 32).Tiles().All(t => map.Open(t.X, t.Y)), avoid);

    [Theory]
    [InlineData(8)]
    [InlineData(56)]
    public void A_horse_turns_down_the_cabin_side_without_recentering_into_its_wall(int offset)
    {
        // Synthetic north/south turn next to a side obstacle.
        // At offset 8 the original width-edge test selects east despite being in the correct column;
        // at offset 56 it selects west. Both would lose the valid two-column clearance.
        const int x = 4, y = 3, w = 96, h = 32;
        int boxX = x * 64 + offset - w / 2, boxY = y * 64 + 16;
        Assert.False(WalkMath.OnTile(x, y + 1, boxX, boxY, w, h));
        Assert.Equal(2, WalkMath.WideBoxDirection(x, y + 1, boxX, boxY, w, h));
        Assert.Equal(0, WalkMath.WideBoxDirection(x, y - 1, boxX, boxY, w, h));
        Assert.Equal(1, WalkMath.WideBoxDirection(x + 1, y, boxX, boxY, w, h));
        Assert.Equal(3, WalkMath.WideBoxDirection(x - 1, y, boxX, boxY, w, h));
        Assert.True(WalkMath.OnTile(x, y, boxX, boxY, w, h));
    }


    [Theory]
    [InlineData(8)]
    [InlineData(56)]
    public void A_mounted_vertical_sweep_preserves_two_column_clearance(int offset)
    {
        const int x = 4, targetY = 4, w = 96, h = 32, speed = 10;
        int boxX = x * 64 + offset - w / 2, boxY = (targetY - 1) * 64 + 16;
        int blockedColumn = offset == 8 ? x + 1 : x - 1;
        bool HitWall(int bx, int by) =>
            new MountedPathSearch.Footprint(bx, by, w, h).Tiles().Any(t => t.X == blockedColumn);

        // A horizontal correction crosses the side wall at normal riding speed.
        Assert.True(HitWall(boxX + (offset == 8 ? speed : -speed), boxY));
        int ticks = 0;
        while (!WalkMath.OnTile(x, targetY, boxX, boxY, w, h) && ticks++ < 12)
        {
            Assert.Equal(2, WalkMath.WideBoxDirection(x, targetY, boxX, boxY, w, h));
            boxY += speed;
            Assert.False(HitWall(boxX, boxY));
        }
        Assert.True(WalkMath.OnTile(x, targetY, boxX, boxY, w, h));
    }

    [Fact]
    public void Mounted_arrivals_fit_two_columns_but_a_centre_aligned_horse_needs_three()
    {
        var tile = new Point(2, 2);
        int[] Columns(int offset) => MountedPathSearch.At(new(tile, offset), 96, 32).Tiles().Select(p => p.X).Distinct().ToArray();
        Assert.Equal(new[] { 1, 2 }, Columns(MountedPathSearch.EastArrival));
        Assert.Equal(new[] { 2, 3 }, Columns(MountedPathSearch.WestArrival));
        Assert.Equal(new[] { 1, 2, 3 }, Columns(32));
    }

    [Fact]
    public void A_single_column_can_be_walked_but_not_ridden_vertically()
    {
        var map = new TextGrid("#.#", "#.#", "#.#", "#.#");
        var from = new Point(1, 0);
        var goal = new Point(1, 3);
        Assert.Equal(3, new Pathfinder().FindPath(map, from.ToVector2(), goal.ToVector2())!.Count);
        Assert.Null(Ride(map, from, 32, goal));
    }

    [Theory]
    [InlineData(1, 56)]
    [InlineData(2, 8)]
    public void A_two_column_corridor_can_be_ridden_vertically_when_aligned(int x, int offset)
    {
        var map = new TextGrid("#..#", "#..#", "#..#", "#..#");
        var route = Ride(map, new Point(x, 0), offset, new Point(x, 3));
        Assert.NotNull(route);
        Assert.Equal(3, route!.Count);
    }

    [Fact]
    public void A_single_row_can_be_ridden_horizontally()
    {
        var map = new TextGrid("#######", "#.....#", "#######");
        var route = Ride(map, new Point(2, 1), 32, new Point(5, 1));
        Assert.NotNull(route);
        Assert.Equal(3, route!.Count);
    }

    [Fact]
    public void A_turn_preserves_the_lateral_alignment_of_the_arrival()
    {
        var map = new TextGrid("#######", "#.....#", "###..##", "###..##", "###..##", "#######");
        var route = Ride(map, new Point(1, 1), 56, new Point(4, 4));
        Assert.NotNull(route);
        Assert.Equal(new[] { new Vector2(2, 1), new Vector2(3, 1), new Vector2(4, 1),
            new Vector2(4, 2), new Vector2(4, 3), new Vector2(4, 4) }, route!);
    }

    [Fact]
    public void Horse_cannot_turn_into_a_one_tile_passage()
    {
        var map = new TextGrid("#######", "#.....#", "####.##", "####.##", "####.##", "#######");
        Assert.Null(Ride(map, new Point(1, 1), 56, new Point(4, 4)));
    }

    [Fact]
    public void Edge_approaches_fit_without_projecting_the_horse_off_the_map()
    {
        var map = new TextGrid(".....", ".....");
        Assert.NotNull(Ride(map, new Point(2, 0), 32, new Point(0, 0)));
        Assert.NotNull(Ride(map, new Point(2, 0), 32, new Point(4, 0)));
        var footprint = MountedPathSearch.At(new(new Point(0, 0), MountedPathSearch.EastArrival), 96, 32);
        Assert.Contains(new Point(-1, 0), footprint.Tiles());
        Assert.Null(Ride(map, new Point(2, 0), 32, new Point(-1, 0)));
    }

    [Fact]
    public void An_avoided_tile_is_excluded_from_all_mounted_arrivals()
    {
        var map = new TextGrid(".....", ".....", ".....");
        var route = Ride(map, new Point(1, 1), 32, new Point(4, 1), new HashSet<Point> { new(2, 1) });
        Assert.NotNull(route);
        Assert.DoesNotContain(new Vector2(2, 1), route!);
    }

    [Fact]
    public void Parking_candidates_keep_the_horse_clear_of_a_door_and_its_approach()
    {
        var door = new Point(10, 10);
        var candidates = MountedPathSearch.ParkingTiles(door).ToArray();
        Assert.NotEmpty(candidates);
        Assert.All(candidates, t => Assert.True(MountedPathSearch.ClearOfDoor(t, door)));
        Assert.DoesNotContain(new Point(10, 11), candidates);
        Assert.False(MountedPathSearch.ClearOfDoor(new Point(10, 12), door));
    }
}