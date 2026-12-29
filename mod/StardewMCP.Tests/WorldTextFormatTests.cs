using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class WorldTextFormatTests
{
    [Theory]
    [InlineData(600, "06:00")]
    [InlineData(610, "06:10")]
    [InlineData(1200, "12:00")]
    [InlineData(1350, "13:50")]
    [InlineData(2350, "23:50")]
    [InlineData(2600, "26:00")] // the game clock runs past midnight until 2 AM (2600)
    [InlineData(0, "00:00")]
    [InlineData(5, "00:05")]
    public void FormatTime_writes_the_game_clock_as_hh_mm(int clock, string expected)
    {
        Assert.Equal(expected, WorldText.FormatTime(clock));
    }

    [Theory]
    [InlineData(0, "up")]
    [InlineData(1, "right")]
    [InlineData(2, "down")]
    [InlineData(3, "left")]
    [InlineData(4, "?")]
    [InlineData(-1, "?")]
    public void DirName_names_the_four_facing_directions(int facing, string expected)
    {
        Assert.Equal(expected, WorldText.DirName(facing));
    }

    [Theory]
    [InlineData(0, "Mine entrance")]
    [InlineData(1, "floor 1")]
    [InlineData(120, "floor 120")]
    [InlineData(121, "Skull Cavern floor 1")] // the game's level 121 is the first Skull Cavern floor (#55)
    [InlineData(200, "Skull Cavern floor 80")]
    public void MineFloorName_counts_skull_cavern_floors_from_one(int level, string expected)
    {
        Assert.Equal(expected, WorldText.MineFloorName(level));
    }

    [Theory]
    [InlineData("2", "Diamond Node")]
    [InlineData("4", "Ruby Node")]
    [InlineData("6", "Jade Node")]
    [InlineData("8", "Amethyst Node")]
    [InlineData("10", "Topaz Node")]
    [InlineData("12", "Emerald Node")]
    [InlineData("14", "Aquamarine Node")]
    [InlineData("44", "Gem Node")]
    [InlineData("46", "Mystic Stone")]
    [InlineData("75", "Geode Node")]
    [InlineData("76", "Frozen Geode Node")]
    [InlineData("77", "Magma Geode Node")]
    [InlineData("751", "Copper Node")]
    [InlineData("849", "Copper Node")]
    [InlineData("290", "Iron Node")]
    [InlineData("850", "Iron Node")]
    [InlineData("764", "Gold Node")]
    [InlineData("VolcanoGoldNode", "Gold Node")]
    [InlineData("765", "Iridium Node")]
    [InlineData("95", "Radioactive Node")]
    [InlineData("819", "Omni Geode Node")]
    [InlineData("843", "Cinder Shard Node")]
    [InlineData("844", "Cinder Shard Node")]
    [InlineData("25", "Mussel Node")]
    [InlineData("816", "Fossil Node")]
    [InlineData("818", "Clay Node")]
    [InlineData("VolcanoCoalNode1", "Coal Node")]
    [InlineData("CalicoEggStone_2", "Calico Egg Node")]
    [InlineData("32", "Stone")]
    [InlineData("unknown", "Stone")]
    public void StoneName_identifies_ore_and_gem_nodes_and_keeps_ordinary_rocks(string itemId, string expected)
    {
        Assert.Equal(expected, WorldText.StoneName(itemId));
    }
}
