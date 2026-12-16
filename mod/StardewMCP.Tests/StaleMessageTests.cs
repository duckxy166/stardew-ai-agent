using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class StaleMessageTests
{
    [Fact]
    public void An_empty_box_closes_after_two_seconds_even_while_frozen()
    {
        Assert.False(StaleMessage.ShouldClose(1.9, 0, emptyText: true, isQuestion: false, othersWaitingInBed: false));
        Assert.True(StaleMessage.ShouldClose(2, 0, emptyText: true, isQuestion: false, othersWaitingInBed: false));
    }

    [Fact]
    public void A_message_closes_only_while_someone_waits_in_bed()
    {
        Assert.False(StaleMessage.ShouldClose(300, 300, emptyText: false, isQuestion: false, othersWaitingInBed: false));
        Assert.True(StaleMessage.ShouldClose(20, 20, emptyText: false, isQuestion: false, othersWaitingInBed: true));
    }

    [Fact]
    public void Frozen_time_does_not_count_for_a_message()
    {
        // Five real minutes, but the world ran for only ten seconds: the AI may still be reading it.
        Assert.False(StaleMessage.ShouldClose(300, 10, emptyText: false, isQuestion: false, othersWaitingInBed: true));
    }

    [Fact]
    public void A_question_is_never_closed()
    {
        Assert.False(StaleMessage.ShouldClose(600, 600, emptyText: false, isQuestion: true, othersWaitingInBed: true));
        Assert.False(StaleMessage.ShouldClose(600, 600, emptyText: true, isQuestion: true, othersWaitingInBed: true));
    }

    [Fact]
    public void The_camera_parked_in_bed_waits_for_nobody()
    {
        // Exp7 day 13: the camera farmer lay in bed all day, so every message on the AIs' screens (the Egg Festival's main
        // event too) was closed after 20 s with "another farmer waits in bed".
        const long Fah = 2, Camera = 4;
        var cameras = new[] { Camera };
        Assert.False(StaleMessage.OthersWaitingInBed(new[] { (Fah, false), (Camera, true) }, cameras));
        Assert.True(StaleMessage.OthersWaitingInBed(new[] { (Fah, true), (Camera, true) }, cameras));
        Assert.True(StaleMessage.OthersWaitingInBed(new[] { (Fah, true) }, new long[0]));
    }
}
