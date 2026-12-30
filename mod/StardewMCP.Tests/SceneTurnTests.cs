using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class SceneTurnTests
{
    private static readonly SceneSeat Idle = new(Ai: true, Human: false, InScene: false, InDanger: false);
    private static readonly SceneSeat Watching = Idle with { InScene = true };
    private static readonly SceneSeat Fighting = Idle with { InDanger = true };
    private static readonly SceneSeat Person = new(Ai: false, Human: true, InScene: false, InDanger: false);
    private static readonly SceneSeat Camera = new(Ai: false, Human: false, InScene: false, InDanger: false);

    [Fact]
    public void Without_a_scene_nobody_waits()
    {
        var seats = new[] { Idle, Idle, Fighting, Camera };
        Assert.False(SceneTurn.ClockStands(seats));
        Assert.All(seats, s => Assert.False(SceneTurn.Waits(s, seats)));
    }

    [Fact]
    public void When_only_AIs_play_the_clock_stands_and_the_others_wait_for_the_scene()
    {
        var seats = new[] { Idle, Watching, Idle, Camera };
        Assert.True(SceneTurn.ClockStands(seats));
        Assert.True(SceneTurn.Waits(Idle, seats));
        Assert.False(SceneTurn.Waits(Watching, seats)); // its own respond must run
        Assert.False(SceneTurn.Waits(Camera, seats));
    }

    [Fact]
    public void With_a_person_playing_the_day_goes_on()
    {
        var seats = new[] { Person, Watching, Idle, Camera };
        Assert.False(SceneTurn.ClockStands(seats));
        Assert.All(seats, s => Assert.False(SceneTurn.Waits(s, seats)));
    }

    [Fact]
    public void A_farmer_among_monsters_does_not_wait()
    {
        var seats = new[] { Fighting, Watching, Idle };
        Assert.True(SceneTurn.ClockStands(seats));
        Assert.False(SceneTurn.Waits(Fighting, seats));
        Assert.True(SceneTurn.Waits(Idle, seats));
    }

    [Fact]
    public void Two_scenes_at_once_both_go_on()
    {
        var seats = new[] { Watching, Watching, Idle };
        Assert.False(SceneTurn.Waits(Watching, seats));
        Assert.True(SceneTurn.Waits(Idle, seats));
    }

    [Fact]
    public void A_person_in_a_scene_stops_nothing()
    {
        var seats = new[] { Person with { InScene = true }, Idle };
        Assert.False(SceneTurn.ClockStands(seats));
        Assert.False(SceneTurn.Waits(Idle, seats));
    }

    [Fact]
    public void Thinking_stops_the_world_only_when_AIs_play_among_themselves()
    {
        Assert.True(SceneTurn.ThinkingStopsTheWorld(true, new[] { Idle, Idle, Camera }));
        Assert.False(SceneTurn.ThinkingStopsTheWorld(false, new[] { Idle, Idle, Camera }));
        Assert.False(SceneTurn.ThinkingStopsTheWorld(true, new[] { Person, Idle, Camera }));
    }

    [Fact]
    public void One_AI_alone_stops_the_clock_too() => Assert.True(SceneTurn.ClockStands(new[] { Watching }));
}
