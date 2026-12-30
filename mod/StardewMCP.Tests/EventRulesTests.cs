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
    public void A_scene_the_player_plays_a_part_of_is_not_left_to_run()
    {
        Assert.True(EventRules.NeedsPlayer("none/0 0/farmer 2 9 0/playerControl someModsMaze/end".Split('/')));
        Assert.True(EventRules.NeedsPlayer("none/0 0/farmer 2 9 0/playerControl/end".Split('/')));
        Assert.False(EventRules.NeedsPlayer("none/0 0/farmer 2 9 0/playerControl haleyBeach/end".Split('/'))); // the mod plays that part
        Assert.False(EventRules.NeedsPlayer("none/0 0/farmer 2 9 0/cutscene AbigailGame/end".Split('/')));
        Assert.False(EventRules.NeedsPlayer("none/0 0/farmer 2 9 0/speak Haley \"playerControl\"/cutscene plane/end".Split('/')));
        Assert.False(EventRules.NeedsPlayer(null));
    }

    [Fact]
    public void The_arcade_game_is_found_where_it_starts()
    {
        Assert.Equal(3, EventRules.ArcadeGame("none/0 0/farmer 2 9 0/cutscene AbigailGame/end".Split('/')));
        Assert.Equal(-1, EventRules.ArcadeGame("none/0 0/farmer 2 9 0/cutscene plane/end".Split('/')));
        Assert.Equal(-1, EventRules.ArcadeGame(null));
    }

    [Fact]
    public void A_maps_own_scene_has_conditions_and_a_heart_event_names_its_villager()
    {
        var keys = new[] { "beatGame", "1/f Abigail 500/p Abigail", "65/m 25000/t 600 1200/H", "PlayerKilled" };
        Assert.Equal((true, "Abigail", 500), EventRules.Scene(keys, "1"));
        Assert.Equal((true, null, 0), EventRules.Scene(keys, "65"));
        Assert.Equal((false, null, 0), EventRules.Scene(keys, "beatGame"));
        Assert.Equal((false, null, 0), EventRules.Scene(keys, "PlayerKilled"));
        Assert.Equal((false, null, 0), EventRules.Scene(keys, "99"));
    }

    [Fact]
    public void An_event_without_commands_is_not_a_hatching() => Assert.False(EventRules.IsHatching(null));
}
