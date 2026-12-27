using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class EventRulesTests
{
    [Fact]
    public void The_games_hatching_scene_must_play()
    {
        // AnimalHouse.resetSharedState, split at '/' as the game does
        var scene = "none/-1000 -1000/farmer 2 9 0/pause 250/message \"A new baby duckling hatched!\"/pause 500/animalNaming/pause 500/end";
        Assert.True(EventRules.IsHatching(scene.Split('/')));
    }

    [Theory]
    [InlineData("none/0 0/farmer 2 9 0/message \"The animalNaming book\"/end")]
    [InlineData("none/0 0/farmer 2 9 0/speak Marnie \"Name it!\"/catQuestion/end")]
    [InlineData("")]
    public void Other_cutscenes_are_left_to_the_skip(string scene) => Assert.False(EventRules.IsHatching(scene.Split('/')));

    [Fact]
    public void An_event_without_commands_is_not_a_hatching() => Assert.False(EventRules.IsHatching(null));
}
