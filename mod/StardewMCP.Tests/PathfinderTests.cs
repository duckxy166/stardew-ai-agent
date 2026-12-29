using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Xunit;

namespace StardewMCP.Tests;

public class PathfinderTests
{
    private static List<Vector2>? Route(TextGrid map, Vector2 start, Vector2 goal) => new Pathfinder().FindPath(map, start, goal);

    private static List<(int X, int Y)> Steps(IEnumerable<Vector2> route) => route.Select(t => ((int)t.X, (int)t.Y)).ToList();

    /// <summary>
    /// The route must start next to <paramref name="start"/>, move one tile at a time (never diagonally, never a jump), only
    /// touch open tiles and end on <paramref name="goal"/>.
    /// </summary>
    private static void AssertValidRoute(TextGrid map, Vector2 start, Vector2 goal, List<Vector2> route)
    {
        Assert.NotEmpty(route);
        var previous = (X: (int)start.X, Y: (int)start.Y);
        foreach (var tile in Steps(route))
        {
            Assert.Equal(1, Math.Abs(tile.X - previous.X) + Math.Abs(tile.Y - previous.Y));
            Assert.True(map.Open(tile.X, tile.Y), $"route steps on blocked tile ({tile.X},{tile.Y})");
            previous = tile;
        }
        Assert.Equal((X: (int)goal.X, Y: (int)goal.Y), previous);
    }

    [Fact]
    public void Already_at_the_goal_gives_an_empty_route()
    {
        var map = new TextGrid("...");
        var route = Route(map, new Vector2(1, 0), new Vector2(1, 0));
        Assert.NotNull(route);
        Assert.Empty(route!);
    }

    [Fact]
    public void Straight_corridor_lists_each_step_without_the_start_and_ends_on_the_goal()
    {
        var map = new TextGrid("S...G");
        var route = Route(map, map.Find('S'), map.Find('G'));
        Assert.NotNull(route);
        Assert.Equal(new List<(int X, int Y)> { (1, 0), (2, 0), (3, 0), (4, 0) }, Steps(route!));
    }

    [Fact]
    public void Goes_around_a_wall_the_short_way()
    {
        var map = new TextGrid(
            "S.#..",
            "..#..",
            "..#..",
            "....G");
        var route = Route(map, map.Find('S'), map.Find('G'));
        Assert.NotNull(route);
        AssertValidRoute(map, map.Find('S'), map.Find('G'), route!);
        Assert.Equal(7, route!.Count); // down 3, right 4: the only gap is on the bottom row
    }

    [Fact]
    public void Unreachable_goal_gives_null()
    {
        // The start's side holds 30 tiles: more than a pocket, so nobody is lifted over the wall.
        var map = new TextGrid(
            "S.....#.G",
            "......#..",
            "......#..",
            "......#..",
            "......#..");
        Assert.Null(Route(map, map.Find('S'), map.Find('G')));
    }

    [Fact]
    public void Goal_on_a_blocked_tile_gives_null()
    {
        var map = new TextGrid("S.#");
        Assert.Null(Route(map, map.Find('S'), new Vector2(2, 0)));
    }

    [Fact]
    public void Goal_off_the_map_gives_null()
    {
        var map = new TextGrid("S..");
        Assert.Null(Route(map, map.Find('S'), new Vector2(5, 0)));
        Assert.Null(Route(map, map.Find('S'), new Vector2(-1, 0)));
    }

    [Fact]
    public void Start_tile_itself_need_not_be_walkable()
    {
        // The farmer can stand in a doorway the collision check calls blocked; the route still leads out.
        var map = new TextGrid("#..G");
        var route = Route(map, new Vector2(0, 0), map.Find('G'));
        Assert.NotNull(route);
        Assert.Equal(3, route!.Count);
    }

    [Fact]
    public void Every_tile_is_asked_about_at_most_once_per_search()
    {
        var map = new TextGrid(
            "S....",
            ".###.",
            ".#G#.",
            "..#..");
        Route(map, map.Find('S'), map.Find('G')); // G is walled in, so the search gives up after visiting every reachable tile
        Assert.NotEmpty(map.Probes);
        Assert.All(map.Probes, probe => Assert.Equal(1, probe.Value));
    }

    [Fact]
    public void Same_input_gives_the_same_route()
    {
        var map = new TextGrid(
            "S.....",
            "......",
            "......",
            ".....G");
        var first = Route(map, map.Find('S'), map.Find('G'));
        var second = Route(map, map.Find('S'), map.Find('G'));
        Assert.NotNull(first);
        Assert.Equal(Steps(first!), Steps(second!));
    }

    [Fact]
    public void Big_open_map_is_solved_with_a_route_of_the_manhattan_length()
    {
        var rows = Enumerable.Repeat(new string('.', 120), 120).ToArray();
        var map = new TextGrid(rows);
        var route = Route(map, new Vector2(0, 0), new Vector2(119, 119));
        Assert.NotNull(route);
        AssertValidRoute(map, new Vector2(0, 0), new Vector2(119, 119), route!);
        Assert.Equal(238, route!.Count);
        Assert.True(map.Probes.Count < 800, $"Open map should not examine most of its 14,400 tiles: {map.Probes.Count} probes.");
    }

    [Fact]
    public void Routes_match_a_breadth_first_search_on_random_maps()
    {
        var random = new Random(20240607);
        for (int round = 0; round < 300; round++)
        {
            const int size = 14;
            var rows = new string[size];
            for (int y = 0; y < size; y++)
                rows[y] = new string(Enumerable.Range(0, size).Select(_ => random.NextDouble() < 0.3 ? '#' : '.').ToArray());
            var map = new TextGrid(rows);
            var start = new Vector2(random.Next(size), random.Next(size));
            var goal = new Vector2(random.Next(size), random.Next(size));

            var route = Route(map, start, goal);
            int? expected = map.ShortestSteps((int)start.X, (int)start.Y, (int)goal.X, (int)goal.Y);

            if (expected == null)
                Assert.Null(route);
            else
            {
                Assert.NotNull(route);
                Assert.Equal(expected.Value, route!.Count);
                if (route.Count > 0)
                    AssertValidRoute(map, start, goal, route);
            }
        }
    }

    // ------------------------------------------------------------------ no lifts: a farmer the game can't walk out gets no route

    [Fact]
    public void A_start_walled_in_on_four_sides_gets_no_route_not_a_diagonal_step()
    {
        // Town on day 4 of the soundtest run: the farmer at (64,85), inside Lewis's house wall, with only (65,86) open around
        // it. It walked in there itself while a walk's controller made the game ignore walls; the game lets nobody walk out,
        // so neither does a route (the diagonal step out put the farmer on a tile it could not walk to).
        var map = new TextGrid(
            "#####...",
            "##S##...",
            "###.....",
            "........");
        var start = map.Find('S');
        Assert.Null(Route(map, start, new Vector2(0, 3)));
        Assert.Null(Route(map, start, new Vector2(3, 2)));
        Assert.True(Pathfinder.BoxedIn(map, new Point((int)start.X, (int)start.Y)));
    }

    [Fact]
    public void A_start_shut_in_a_small_pocket_gets_no_route_and_is_never_lifted_out()
    {
        // Season 1 day 1: ฟ้า stood inside the wall beside the Fish Shop at Beach (29,32). The pocket lift put her 2 tiles
        // over the wall; now the walk fails and says why.
        var map = new TextGrid(
            "..........",
            "...####...",
            "...#S.#...",
            "...####...",
            ".........G");
        Assert.Null(Route(map, map.Find('S'), map.Find('G')));
        Assert.False(Pathfinder.BoxedIn(map, new Point(4, 2))); // (5,2) is open: it may step there, just not further
    }

    [Fact]
    public void A_farmer_shut_in_by_a_villager_waits_for_them_and_is_not_lifted_past_them()
    {
        var map = new TextGrid(
            "#######",
            "#S.V.G#",
            "#######");
        Assert.Equal(new List<(int X, int Y)> { (2, 1), (3, 1), (4, 1), (5, 1) }, Steps(Route(map, map.Find('S'), map.Find('G'))!));
    }

    [Fact]
    public void A_villager_beside_a_real_pocket_does_not_open_it()
    {
        var map = new TextGrid(
            "#########",
            "#SV#...G#",
            "#########");
        Assert.Null(Route(map, map.Find('S'), map.Find('G')));
    }

    [Fact]
    public void A_boxed_in_farmer_gets_no_route_even_with_a_villager_beside_it()
    {
        var map = new TextGrid(
            "#####",
            "#S###",
            "##V.G",
            "#####");
        Assert.Null(Route(map, map.Find('S'), map.Find('G')));
    }

    [Fact]
    public void A_pocket_whose_only_way_out_is_through_a_wall_gets_no_route()
    {
        var map = new TextGrid(
            "######",
            "#.S###",
            "###.##",
            "####.G",
            "######");
        Assert.Null(Route(map, map.Find('S'), map.Find('G')));
    }

    [Fact]
    public void A_pocket_beside_water_gets_no_route_and_nothing_lands_in_the_water()
    {
        // Season 1 day 2 (Town bridge): no lift, so no lift over the bank into the river either.
        var map = new TextGrid(
            "#####~~~~~~~~~~",
            "#S.#~~~~~~~~~~.",
            "#####~~~~~~~~~.",
            "..............G");
        Assert.Null(Route(map, map.Find('S'), map.Find('G')));
    }

    [Fact]
    public void A_farmer_in_water_walled_in_by_its_banks_gets_no_route()
    {
        // The river at Town (83,68): the game lets a farmer wade in it, but its banks collide. ฟ้า got in by walking through
        // a bank while a walk's controller made the game ignore it (day 2, talk_to Alex: (61,89) to (78,89) in one walk).
        var map = new TextGrid(
            "...........",
            "###########",
            "~~~~~~~~~~~",
            "~~~~~~~~~~~",
            "~~~~~~~~~~~",
            "~~~~~~~~~~~",
            "~~~~~~~~~~~",
            "~~~~~~~~~~~",
            "~~~~~~~~~~~",
            "###########",
            "G..........");
        Assert.Null(Route(map, new Vector2(5, 5), map.Find('G')));
        // Within the water it still walks, as the game lets it.
        Assert.NotNull(Route(map, new Vector2(5, 5), new Vector2(9, 2)));
    }

    [Fact]
    public void Water_the_game_lets_a_farmer_stand_on_is_walked_across()
    {
        // Season 1 day 5: the planks of the bridge before the Mine are water tiles to the game; a walk that refused every
        // water tile could not reach the Mine at all.
        var map = new TextGrid("S...~~~~...G");
        var route = Route(map, map.Find('S'), map.Find('G'));
        Assert.NotNull(route);
        Assert.Contains(Steps(route!), s => map.IsWater(s.X, s.Y));
    }

    [Fact]
    public void A_big_closed_area_has_no_route_out()
    {
        // A fenced field of 156 tiles with no way out is a real dead end.
        var map = new TextGrid(
            "###############...",
            "#S............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "#.............#...",
            "###############..G");
        Assert.Null(Route(map, map.Find('S'), map.Find('G')));
    }

    [Fact]
    public void A_locked_bedroom_door_is_never_on_a_route()
    {
        // Season 1 day 1 (2026-12-04): the stairs into SebastianRoom are 3 tiles, (1,0)-(1,2), above his door at (1,3). At 0
        // hearts his room is closed to the farmer: no route through the door, and the way out (the stairs' warp at (1,0)) is
        // a plain walk.
        var map = new TextGrid(
            "#.#######",
            "#S#######",
            "#.#######",
            "#D#######",
            "#.......#",
            "#.......#",
            "#......G#",
            "#########");
        Assert.Null(Route(map, map.Find('S'), map.Find('G')));
        Assert.Equal(new List<(int X, int Y)> { (1, 0) }, Steps(Route(map, map.Find('S'), new Vector2(1, 0))!));
    }

    [Fact]
    public void A_start_with_one_open_side_never_cuts_a_corner()
    {
        var map = new TextGrid(
            "#.###",
            "#S###",
            "###..",
            ".....");
        // (2,2) is diagonal to S, and the ground below is two tiles away through a wall: no route there, never a corner cut
        // or a jump. Up is a plain step.
        Assert.Null(Route(map, map.Find('S'), new Vector2(4, 3)));
        Assert.Equal(new List<(int X, int Y)> { (1, 0) }, Steps(Route(map, map.Find('S'), new Vector2(1, 0))!));
    }

    [Fact]
    public void A_start_walled_in_on_all_eight_sides_gets_no_route()
    {
        // Season 1 day 1: Beach (29,32) beside Willy's shop door, walled in on all eight sides.
        var map = new TextGrid(
            "###..",
            "#S#..",
            "###..");
        Assert.Null(Route(map, map.Find('S'), new Vector2(4, 1)));
        Assert.True(Pathfinder.BoxedIn(map, new Point(1, 1)));
    }

    // ------------------------------------------------------------------ the game's wall rule, for any farmer in any state

    [Theory]
    [InlineData(false, false, false, false, false, false)] // plain floor
    [InlineData(true, false, false, false, false, true)]   // Back "Passable": the game's odd name for "blocked"
    [InlineData(false, true, false, false, false, true)]   // Back "TemporaryBarrier" (a door just opening)
    [InlineData(false, false, true, false, false, true)]   // a Buildings tile: a wall (Beach (29,32) is Buildings 478)
    [InlineData(false, false, true, true, false, false)]   // a shadow drawn on the Buildings layer
    [InlineData(false, false, true, false, true, false)]   // a Buildings tile marked Passable
    public void Wall_rule_follows_the_game(bool backPassable, bool backBarrier, bool buildings, bool shadow, bool passable, bool blocks) =>
        Assert.Equal(blocks, Pathfinder.MapTileBlocks(backPassable, backBarrier, buildings, shadow, passable));

    private static Func<string, bool>? Props(params string[] keys) => keys.Length == 1 && keys[0] == "none" ? null : keys.Contains;

    [Theory]
    // back index | back own | buildings index | buildings own | blocks   ("none" = no tile on that layer)
    [InlineData("", "", "none", "none", false)]                         // plain floor
    [InlineData("none", "none", "none", "none", false)]                 // no Back tile either: the game does not block it
    [InlineData("Passable", "", "none", "none", true)]                  // Back Passable from the tile index (water edges)
    [InlineData("", "Passable", "none", "none", true)]                  // ... or from the tile itself
    [InlineData("", "TemporaryBarrier", "none", "none", true)]          // a door opening
    [InlineData("TemporaryBarrier", "", "none", "none", false)]         // the game reads TemporaryBarrier from the tile only
    [InlineData("", "", "", "", true)]                                  // a Buildings tile: wall (Beach (29,32), Buildings 478)
    [InlineData("", "", "Shadow", "", false)]                           // a shadow drawn on the Buildings layer
    [InlineData("", "", "", "Shadow", true)]                            // Shadow counts from the tile index only
    [InlineData("", "", "Passable", "", false)]                         // Island hut door (Buildings 913, index Passable)
    [InlineData("", "", "", "Passable", false)]
    [InlineData("", "", "", "Action", true)]                            // a door or counter is a wall (doors: CanPassDoor)
    public void Wall_rule_reads_the_tile_properties_the_game_reads(string backIndex, string back, string bldIndex, string bld, bool blocks) =>
        Assert.Equal(blocks, Pathfinder.MapTileBlocks(Props(Split(backIndex)), Props(Split(back)), Props(Split(bldIndex)), Props(Split(bld))));

    private static string[] Split(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // ------------------------------------------------------------------ AvoidingGrid (re-plan around villagers)

    [Fact]
    public void Avoiding_grid_routes_around_the_avoided_tiles()
    {
        var map = new TextGrid(
            "S...G",
            ".....");
        var avoid = new HashSet<Point> { new(2, 0) };
        var route = new Pathfinder().FindPath(new AvoidingGrid(map, avoid), map.Find('S'), map.Find('G'));
        Assert.NotNull(route);
        Assert.DoesNotContain(new Vector2(2, 0), route!);
        Assert.Equal(6, route!.Count);
    }

    [Fact]
    public void Avoiding_grid_gives_null_when_the_avoided_tile_is_the_only_way()
    {
        var map = new TextGrid("S...G");
        Assert.Null(new Pathfinder().FindPath(new AvoidingGrid(map, new HashSet<Point> { new(2, 0) }), map.Find('S'), map.Find('G')));
        Assert.NotNull(new Pathfinder().FindPath(map, map.Find('S'), map.Find('G')));
    }

    [Fact]
    public void Replanning_with_the_same_searcher_rechecks_a_failed_step()
    {
        var map = new TextGrid("S...G", ".....");
        var finder = new Pathfinder();
        var first = finder.FindPath(map, map.Find('S'), map.Find('G'));
        Assert.NotNull(first);
        Assert.Contains(new Vector2(2, 0), first!);

        var second = finder.FindPath(new AvoidingGrid(map, new HashSet<Point> { new(2, 0) }), map.Find('S'), map.Find('G'));
        Assert.NotNull(second);
        Assert.DoesNotContain(new Vector2(2, 0), second!);
        Assert.Equal(6, second!.Count);
        AssertValidRoute(map, map.Find('S'), map.Find('G'), second);
    }

    [Fact]
    public void Waiting_for_a_villager_does_not_reopen_earlier_failed_steps()
    {
        var map = new TextGrid("S.V.G", ".....");
        var earlierFailures = new HashSet<Point> { new(1, 0) };
        var waiting = new AvoidingGrid(map.WithoutVillagers!, earlierFailures);
        var route = new Pathfinder().FindPath(waiting, map.Find('S'), map.Find('G'));
        Assert.NotNull(route);
        Assert.DoesNotContain(new Vector2(1, 0), route!);
        Assert.Equal(6, route!.Count);
    }

    // ------------------------------------------------------------------ FindPathToAny (the tiles around a villager)

    private static List<Vector2>? RouteToAny(TextGrid map, Vector2 start, params (int X, int Y)[] goals) =>
        new Pathfinder().FindPathToAny(map, start, goals.Select(g => new Point(g.X, g.Y)));

    [Fact]
    public void Any_goal_route_ends_on_the_goal_that_is_the_shortest_walk_away()
    {
        // (4,0) is closer as the crow flies, but the wall makes (0,3) the shorter walk.
        var map = new TextGrid(
            "S.#..",
            "..#..",
            "..#..",
            ".....");
        var route = RouteToAny(map, map.Find('S'), (4, 0), (0, 3));
        Assert.NotNull(route);
        AssertValidRoute(map, map.Find('S'), new Vector2(0, 3), route!);
        Assert.Equal(3, route!.Count);
    }

    [Fact]
    public void Any_goal_route_is_empty_when_already_on_one_of_the_goals()
    {
        var map = new TextGrid("S..");
        var route = RouteToAny(map, map.Find('S'), (2, 0), (0, 0));
        Assert.NotNull(route);
        Assert.Empty(route!);
    }

    [Fact]
    public void Any_goal_route_skips_blocked_goals_and_is_null_when_none_is_left()
    {
        var map = new TextGrid(
            "S.#",
            "..#",
            "###");
        Assert.Null(RouteToAny(map, map.Find('S'), (2, 0), (2, 2), (9, 9)));
        var route = RouteToAny(map, map.Find('S'), (2, 0), (1, 1));
        Assert.NotNull(route);
        Assert.Equal(2, route!.Count);
    }

    [Fact]
    public void Any_goal_routes_match_the_best_single_goal_route_on_random_maps()
    {
        var random = new Random(20261026);
        for (int round = 0; round < 200; round++)
        {
            const int size = 12;
            var rows = new string[size];
            for (int y = 0; y < size; y++)
                rows[y] = new string(Enumerable.Range(0, size).Select(_ => random.NextDouble() < 0.3 ? '#' : '.').ToArray());
            var map = new TextGrid(rows);
            var start = new Vector2(random.Next(size), random.Next(size));
            var goals = Enumerable.Range(0, 3).Select(_ => (X: random.Next(size), Y: random.Next(size))).ToArray();

            var route = RouteToAny(map, start, goals);
            var best = goals.Select(g => map.ShortestSteps((int)start.X, (int)start.Y, g.X, g.Y)).Where(n => n != null).Min();

            if (best == null)
                Assert.Null(route);
            else
            {
                Assert.NotNull(route);
                Assert.Equal(best.Value, route!.Count);
                if (route.Count > 0)
                    Assert.Contains(((int)route[^1].X, (int)route[^1].Y), goals);
            }
        }
    }

    [Theory]
    [InlineData("Door Vincent", false, true)]      // Season 1 day 1: Vincent's room, 0 hearts
    [InlineData("Door Vincent", true, false)]      // 2+ hearts (or unlocked once)
    [InlineData("Door", false, false)]             // a plain door has no lock
    [InlineData("Door Sam Vincent", false, true)]
    [InlineData("Warp 4 24 Town", false, false)]
    [InlineData(null, false, false)]
    public void Bedroom_door_lock_follows_the_game(string? action, bool friends, bool locks) =>
        Assert.Equal(locks, Pathfinder.DoorLocks(action, _ => friends));

    [Fact]
    public void Bedroom_door_opens_for_any_one_of_its_villagers() =>
        Assert.False(Pathfinder.DoorLocks("Door Sam Vincent", n => n == "Vincent"));
}
