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

    /// <summary>The start's walkable area (four-way, the start itself counted) is a pocket of at most 24 tiles.</summary>
    private static bool Shut(TextGrid map, Vector2 start)
    {
        var seen = new HashSet<(int, int)> { ((int)start.X, (int)start.Y) };
        var queue = new Queue<(int X, int Y)>(seen);
        while (queue.Count > 0)
        {
            var (x, y) = queue.Dequeue();
            foreach (var (nx, ny) in new[] { (x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1) })
                if (map.Open(nx, ny) && seen.Add((nx, ny)))
                    queue.Enqueue((nx, ny));
        }
        return seen.Count <= 24;
    }

    /// <summary>
    /// The route must start next to <paramref name="start"/>, move one tile at a time, only touch open tiles and end on
    /// <paramref name="goal"/>. Only the first step out of a start walled in on all four sides may be diagonal.
    /// </summary>
    private static void AssertValidRoute(TextGrid map, Vector2 start, Vector2 goal, List<Vector2> route)
    {
        Assert.NotEmpty(route);
        var previous = (X: (int)start.X, Y: (int)start.Y);
        bool first = true;
        foreach (var tile in Steps(route))
        {
            int dx = Math.Abs(tile.X - previous.X), dy = Math.Abs(tile.Y - previous.Y);
            if (first && map.BoxedIn(previous.X, previous.Y))
                Assert.True(dx == 1 && dy == 1, $"step out of a walled-in start must be diagonal, was ({tile.X},{tile.Y})");
            else
                Assert.Equal(1, dx + dy);
            first = false;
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

            if (expected == null && route != null && Shut(map, start))
                continue; // a start shut in a small pocket is lifted out (its own test above)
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

    [Fact]
    public void A_start_walled_in_on_four_sides_steps_out_diagonally()
    {
        // Town on day 4 of the soundtest run: the farmer at (64,85), wedged into Lewis's house wall after Lewis walked
        // through it, with only (65,86) open around it. Every walk failed for 15 game hours.
        var map = new TextGrid(
            "#####...",
            "##S##...",
            "###.....",
            "........");
        var start = map.Find('S');
        var route = Route(map, start, new Vector2(0, 3));
        Assert.NotNull(route);
        Assert.Equal((3, 2), Steps(route!)[0]);
        AssertValidRoute(map, start, new Vector2(0, 3), route!);

        var oneStep = Route(map, start, new Vector2(3, 2));
        Assert.Equal(new List<(int X, int Y)> { (3, 2) }, Steps(oneStep!));
    }

    [Fact]
    public void A_start_shut_in_a_small_pocket_is_lifted_to_the_nearest_open_ground()
    {
        // Season 1 day 1: the farmer closed Willy's "gone fishing" letter and stood in a pocket beside the Fish Shop at
        // Beach (29,32). Every walk, travel_to and go_to_bed failed until the night.
        var map = new TextGrid(
            "..........",
            "...####...",
            "...#S.#...",
            "...####...",
            ".........G");
        var start = map.Find('S');
        var goal = map.Find('G');
        var route = Route(map, start, goal);
        Assert.NotNull(route);
        var steps = Steps(route!);
        Assert.Equal((4, 0), steps[0]); // two tiles up, over the wall: the nearest open tile outside the pocket
        for (int i = 1; i < steps.Count; i++)
        {
            Assert.Equal(1, Math.Abs(steps[i].X - steps[i - 1].X) + Math.Abs(steps[i].Y - steps[i - 1].Y));
            Assert.True(map.Open(steps[i].X, steps[i].Y));
        }
        Assert.Equal(((int)goal.X, (int)goal.Y), steps[^1]);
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
    public void A_villager_nearby_does_not_stop_the_lift_out_of_a_real_pocket()
    {
        var map = new TextGrid(
            "#########",
            "#SV#...G#",
            "#########");
        var route = Route(map, map.Find('S'), map.Find('G'))!;
        Assert.True(Pathfinder.StartsWithLift(new Point(1, 1), route));
        Assert.Equal((4, 1), Steps(route)[0]);
    }

    [Fact]
    public void A_boxed_in_farmer_is_never_lifted_onto_a_villager()
    {
        var map = new TextGrid(
            "#####",
            "#S###",
            "##V.G",
            "#####");
        Assert.Equal(new List<(int X, int Y)> { (3, 2), (4, 2) }, Steps(Route(map, map.Find('S'), map.Find('G'))!));
    }

    [Fact]
    public void After_a_lift_every_step_is_a_plain_one()
    {
        // (3,2) is open but walled in on its four sides: landing there left a diagonal step across two blocked corners.
        var map = new TextGrid(
            "######",
            "#.S###",
            "###.##",
            "####.G",
            "######");
        var steps = Steps(Route(map, map.Find('S'), map.Find('G'))!);
        for (int i = 1; i < steps.Count; i++)
            Assert.Equal(1, Math.Abs(steps[i].X - steps[i - 1].X) + Math.Abs(steps[i].Y - steps[i - 1].Y));
        Assert.Equal((5, 3), steps[^1]);
    }

    [Fact]
    public void A_pocket_lift_never_lands_in_water()
    {
        // Season 1 day 2: ฟ้า stood in a pocket on the Town bridge; the lift put her over the bank into the river, where the
        // game let her wade, and no walk ever reached the shore again. Water is never a place to land.
        var map = new TextGrid(
            "#####~~~~~~~~~~",
            "#S.#~~~~~~~~~~.",
            "#####~~~~~~~~~.",
            "..............G");
        var route = Route(map, map.Find('S'), map.Find('G'));
        Assert.NotNull(route);
        Assert.All(Steps(route!), s => Assert.False(map.IsWater(s.X, s.Y)));
    }

    [Fact]
    public void A_farmer_standing_in_water_is_lifted_to_the_shore_from_further_than_a_pocket_jump()
    {
        // The river at Town (83,68) where ฟ้า was stuck: the game let her wade in it, but its banks collide, so the water is
        // a big area of its own (more than a pocket) with no way out, and the shore is 5 tiles away, more than a pocket jump.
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
        var goal = map.Find('G');
        var start = new Vector2(5, 5); // in the middle of the river
        Assert.True(map.IsWater(5, 5));
        var route = Route(map, start, goal);
        Assert.NotNull(route);
        var steps = Steps(route!);
        // The bank up at (5,0) is as near but leads nowhere: the first shore tile that reaches the goal is straight down.
        Assert.Equal((5, 10), steps[0]);
        Assert.All(steps, s => Assert.False(map.IsWater(s.X, s.Y)));
        Assert.Equal(((int)goal.X, (int)goal.Y), steps[^1]);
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
    public void A_big_closed_area_is_not_a_pocket_and_nobody_is_lifted_out()
    {
        // A fenced field of 156 tiles with no way out is a real dead end, not a glitch: no lift over the fence.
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
    public void A_pocket_closed_by_a_locked_door_is_not_lifted_over_the_door()
    {
        // Season 1 day 1 (2026-12-04): the stairs into SebastianRoom are 3 tiles, (1,0)-(1,2), above his door at (1,3).
        // talk_to at 0 hearts lifted ฟ้า 3 tiles over the locked door into his room (55 tiles, too big to be lifted out of),
        // and every travel_to and go_to_bed failed until she passed out at 2:00.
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
        // The way out (the stairs' warp at (1,0)) is still a plain walk.
        Assert.Equal(new List<(int X, int Y)> { (1, 0) }, Steps(Route(map, map.Find('S'), new Vector2(1, 0))!));
    }

    [Fact]
    public void Avoiding_grid_keeps_the_inner_grid_s_locked_doors()
    {
        var map = new TextGrid("#D#", "#.#");
        var avoiding = new AvoidingGrid(map, new HashSet<Point>());
        Assert.True(avoiding.IsLockedDoor(1, 0));
        Assert.False(avoiding.IsLockedDoor(1, 1));
    }

    [Fact]
    public void A_start_with_one_open_side_never_cuts_a_corner()
    {
        var map = new TextGrid(
            "#.###",
            "#S###",
            "###..",
            ".....");
        // (2,2) is diagonal to S, but S can walk up, so it never steps out diagonally. Shut in with (1,0), it is lifted
        // to the nearest open tile that leads on instead of cutting the corner.
        var route = Route(map, map.Find('S'), new Vector2(4, 3));
        Assert.NotNull(route);
        Assert.Equal((1, 3), Steps(route!)[0]); // two tiles down, the nearest open tile
        Assert.Equal(new List<(int X, int Y)> { (1, 0) }, Steps(Route(map, map.Find('S'), new Vector2(1, 0))!));
    }

    [Fact]
    public void A_start_walled_in_on_all_eight_sides_is_lifted_to_the_nearest_open_tile()
    {
        // Season 1 day 1: Beach (29,32) beside Willy's shop door, walled in on all eight sides.
        var map = new TextGrid(
            "###..",
            "#S#..",
            "###..");
        var route = Route(map, map.Find('S'), new Vector2(4, 1));
        Assert.Equal(new List<(int X, int Y)> { (3, 1), (4, 1) }, Steps(route!));
    }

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

            if (best == null && route != null && Shut(map, start))
                continue; // a start shut in a small pocket is lifted out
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
