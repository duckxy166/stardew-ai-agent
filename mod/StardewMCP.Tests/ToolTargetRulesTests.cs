using System.Text.Json;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class ToolTargetRulesTests
{
    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, false)]
    public void Only_a_pickaxe_on_empty_unoccupied_hoe_dirt_may_untill(bool pickaxe, bool crop, bool occupied, bool expected)
        => Assert.Equal(expected, ToolTargetRules.CanUntill(pickaxe, crop, occupied));

    [Theory]
    [InlineData("{}", true, false)]
    [InlineData("{\"untill_only\":true}", true, true)]
    [InlineData("{\"untill_only\":false}", true, false)]
    [InlineData("{\"untill_only\":\"true\"}", false, false)]
    [InlineData("{\"untill_only\":null}", false, false)]
    [InlineData("{\"untill_only\":1}", false, false)]
    public void Guard_is_opt_in_and_invalid_input_fails_closed(string json, bool valid, bool expected)
    {
        using var args = JsonDocument.Parse(json);
        Assert.Equal(valid, ToolTargetRules.TryUntillOnly(args.RootElement, out bool value));
        Assert.Equal(expected, value);
    }
}
