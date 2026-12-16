using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class StopRulesTests
{
    // ------------------------------------------------------------------ fish (item 5)

    [Fact]
    public void Fishing_stops_while_the_line_waits_for_a_bite()
    {
        // the rod is in use the whole time the line is out: that alone must not hold a call back
        Assert.True(StopRules.SafeToStop("fish", false, false, new StopScene(UsingTool: true, FishWaiting: true)));
    }

    [Fact]
    public void Fishing_never_stops_once_a_fish_bites_or_in_the_minigame()
    {
        Assert.False(StopRules.SafeToStop("fish", false, false, new StopScene(UsingTool: true))); // nibble, hook, reel-in
        Assert.False(StopRules.SafeToStop("fish", false, false, new StopScene(MenuOpen: true, UsingTool: true))); // BobberBar
        Assert.False(StopRules.SafeToStop("fish", false, false, new StopScene(MenuOpen: true, FishWaiting: true)));
        Assert.True(StopRules.SafeToStop("fish", false, false, new StopScene(Walking: true))); // still walking to the shore
    }

    // ------------------------------------------------------------------ festivals (item 4)

    [Fact]
    public void A_wait_in_a_festivals_free_time_can_be_stopped()
    {
        Assert.True(StopRules.SafeToStop("wait", false, false, new StopScene(EventUp: true, FestivalFreeTime: true)));
        // Lewis's speech, or any other cutscene: nothing stops
        Assert.False(StopRules.SafeToStop("wait", false, false, new StopScene(EventUp: true)));
        // only the wait: a walk at a festival goes on as before
        Assert.False(StopRules.SafeToStop("walk_to", false, false, new StopScene(EventUp: true, FestivalFreeTime: true, Walking: true)));
    }

    [Fact]
    public void The_old_rules_still_hold()
    {
        Assert.True(StopRules.SafeToStop("wait", false, false, new StopScene()));
        Assert.False(StopRules.SafeToStop("wait", false, false, new StopScene(MenuOpen: true)));
        Assert.True(StopRules.SafeToStop("go_to_bed", true, false, new StopScene(MenuOpen: true))); // the sleeper's ready check
        Assert.False(StopRules.SafeToStop("go_to_bed", false, false, new StopScene(Walking: true)));
        Assert.True(StopRules.SafeToStop("go_to_bed", false, true, new StopScene(Walking: true)));
        Assert.False(StopRules.SafeToStop("walk_to", false, false, new StopScene(Walking: true, OnAnotherFarmer: true)));
        Assert.False(StopRules.SafeToStop("mine", false, false, new StopScene(Walking: true)));
        Assert.True(StopRules.SafeToStop("rest", false, false, new StopScene(InBed: true)));
        Assert.False(StopRules.SafeToStop("use_tool", false, false, new StopScene(UsingTool: true, Walking: true)));
    }

    private static readonly FestivalPhase FreeTime = new(true, "festival_spring13#1", true, "eggFestival");
    private static readonly FestivalPhase Speech = new(true, "festival_spring13#2", false, null);
    private static readonly FestivalPhase Hunt = new(true, "festival_spring13#2", true, "eggHunt");

    // Season 1 day 13: เขียว's 10-minute wait at 9:50 ended at 22:00, after the egg hunt it never joined.
    [Fact]
    public void A_wait_at_the_festival_ends_when_the_egg_hunt_starts()
    {
        var wait = new FestivalWait(FreeTime, 240, 7000);
        Assert.Null(wait.Tick(FreeTime, true));
        Assert.Null(wait.Tick(Speech, true)); // Lewis talks: listen, nothing to do yet
        Assert.Null(wait.Tick(Speech, false));
        Assert.Equal("the egg hunt has started", wait.Tick(Hunt, true));
    }

    [Fact]
    public void A_wait_started_during_the_speech_ends_when_the_farmer_can_move_again()
    {
        var wait = new FestivalWait(Speech, 240, 7000);
        Assert.Null(wait.Tick(Speech, true));
        Assert.Equal("the egg hunt has started", wait.Tick(Hunt, true));
        Assert.Equal("the festival moved on and you can move again", new FestivalWait(Speech, 240, 7000).Tick(Speech with { Control = true, ControlId = "dance" }, true));
    }

    [Fact]
    public void A_wait_at_the_festival_ends_with_the_festival_or_after_its_minutes_of_running_time()
    {
        Assert.Equal("the festival is over", new FestivalWait(FreeTime, 240, 7000).Tick(FestivalPhase.None, true));

        var wait = new FestivalWait(FreeTime, 10, 7000); // ten game minutes take 7 s: 420 ticks
        for (int i = 0; i < 1000; i++) Assert.Null(wait.Tick(FreeTime, false)); // frozen time does not count
        for (int i = 1; i < 420; i++) Assert.Null(wait.Tick(FreeTime, true));
        Assert.StartsWith("the time you meant to wait has passed", wait.Tick(FreeTime, true));
    }

    // the phase Perception and wait read from the game (CalendarTools.FestivalNow)
    [Fact]
    public void A_festival_phase_comes_from_the_games_event()
    {
        Assert.Equal(FestivalPhase.None, FestivalPhase.Of(eventUp: true, isFestival: false, "story", 7, true, null)); // a cutscene
        Assert.Equal(FestivalPhase.None, FestivalPhase.Of(eventUp: false, isFestival: true, "festival_spring13", 7, true, "eggFestival"));
        var free = FestivalPhase.Of(true, true, "festival_spring13", 7, true, "eggFestival");
        var speech = FestivalPhase.Of(true, true, "festival_spring13", 9, false, null);
        Assert.True(free.FreeTime);
        Assert.False(speech.FreeTime);
        Assert.NotEqual(free.Script, speech.Script); // Lewis started the main event: another script
        Assert.True(StopRules.SafeToStop("wait", false, false, new StopScene(EventUp: true, FestivalFreeTime: free.FreeTime)));
        Assert.False(StopRules.SafeToStop("wait", false, false, new StopScene(EventUp: true, FestivalFreeTime: speech.FreeTime)));
    }

    // CodeRabbit on #101: the ticks spent listening through a line of Lewis's speech count too, frozen ones do not
    [Fact]
    public void Ticks_spent_on_the_speech_count_toward_the_wait()
    {
        var wait = new FestivalWait(FreeTime, 10, 7000); // 420 running ticks
        for (int i = 0; i < 300; i++) wait.Ran(worldRunning: true);
        for (int i = 0; i < 500; i++) wait.Ran(worldRunning: false);
        for (int i = 1; i < 120; i++) Assert.Null(wait.Tick(FreeTime, true));
        Assert.StartsWith("the time you meant to wait has passed", wait.Tick(FreeTime, true));
    }
}
