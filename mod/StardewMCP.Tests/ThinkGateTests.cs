using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class ThinkGateTests
{
    [Fact]
    public void The_first_action_of_the_day_waits_for_a_think()
    {
        var gate = new ThinkGate();
        Assert.True(gate.Refuse("travel_to", 1, out var text));
        Assert.Contains("call think", text);
        Assert.Contains("first action of the day", text);
        gate.Thought();
        Assert.False(gate.Refuse("travel_to", 1, out _));
    }

    [Fact]
    public void The_same_work_again_needs_no_new_think_but_new_work_does()
    {
        var gate = new ThinkGate();
        gate.Thought();
        Assert.False(gate.Refuse("harvest", 1, out _));
        Assert.False(gate.Refuse("harvest", 1, out _));
        Assert.False(gate.Refuse("harvest", 1, out _));
        Assert.True(gate.Refuse("ship", 1, out var text));
        Assert.Contains("harvest after harvest", text);
        gate.Thought();
        Assert.False(gate.Refuse("ship", 1, out _));
    }

    [Fact]
    public void One_think_covers_one_new_task_only()
    {
        var gate = new ThinkGate();
        gate.Thought();
        Assert.False(gate.Refuse("till_area", 1, out _));
        Assert.True(gate.Refuse("plant", 1, out _));
    }

    [Fact]
    public void A_refused_call_does_not_become_the_previous_action()
    {
        var gate = new ThinkGate();
        gate.Thought();
        Assert.False(gate.Refuse("water_all", 1, out _));
        Assert.True(gate.Refuse("fish", 1, out _));
        Assert.True(gate.Refuse("fish", 1, out _)); // still a new task: water_all was the last thing done
        Assert.False(gate.Refuse("water_all", 1, out _));
    }

    [Fact]
    public void Answering_a_dialogue_or_menu_is_never_held()
    {
        var gate = new ThinkGate();
        Assert.False(gate.Refuse("respond", 1, out _));
        Assert.False(gate.Refuse("close_menu", 1, out _));
        Assert.False(gate.Refuse("menu", 1, out _));
        Assert.True(gate.Refuse("walk_to", 1, out _));
    }

    [Fact]
    public void A_new_day_starts_a_new_task_even_with_the_same_tool()
    {
        var gate = new ThinkGate();
        gate.Thought();
        Assert.False(gate.Refuse("water_all", 1, out _));
        Assert.True(gate.Refuse("water_all", 2, out _));
    }

    [Fact]
    public void Switched_off_it_never_refuses()
    {
        var gate = new ThinkGate { Enabled = false };
        Assert.False(gate.Refuse("travel_to", 1, out _));
        Assert.False(gate.Refuse("fish", 1, out _));
    }
}
