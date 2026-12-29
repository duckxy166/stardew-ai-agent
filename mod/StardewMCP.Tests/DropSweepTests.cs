using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class DropSweepTests
{
    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(0, 0, true)]
    [InlineData(2, 0, false)]
    [InlineData(0, -2, false)]
    public void A_drop_one_tile_away_needs_no_step(int dx, int dy, bool expected) =>
        Assert.Equal(expected, DropSweep.InReach(new Point(5, 5), new Point(5 + dx, 5 + dy)));

    [Fact]
    public void The_sweep_walks_to_the_nearest_tile_that_reaches_a_drop()
    {
        // S stands at the stump, the wood lies four tiles east.
        var map = new TextGrid("........", "S.......", "........");
        var route = new Pathfinder().FindPathToAny(map, map.Find('S'), DropSweep.Stands(new[] { new Point(4, 1) }));
        Assert.NotNull(route);
        Assert.Equal(new Vector2(3, 1), route!.Last());
    }

    [Fact]
    public void A_drop_in_the_water_is_picked_up_from_the_shore_and_one_out_of_reach_is_left()
    {
        var map = new TextGrid("S...#####");
        Assert.NotNull(new Pathfinder().FindPathToAny(map, map.Find('S'), DropSweep.Stands(new[] { new Point(4, 0) })));
        Assert.Null(new Pathfinder().FindPathToAny(map, map.Find('S'), DropSweep.Stands(new[] { new Point(6, 0) })));
        Assert.Empty(DropSweep.Stands(new List<Point>()));
    }
}
