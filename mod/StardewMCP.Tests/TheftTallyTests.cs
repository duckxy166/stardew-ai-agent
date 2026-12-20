using System.Linq;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class TheftTallyTests
{
    private static string Name(string seat) => seat == "p2" ? "Gemini" : "GPT";

    [Fact]
    public void Nothing_taken_says_nothing()
    {
        var t = new TheftTally();
        Assert.True(t.Empty);
        Assert.Equal("", t.ForTaker(Name));
        Assert.Empty(t.ForOwners("Claude", "06:30"));
    }

    [Fact]
    public void A_whole_bed_is_one_notice_with_the_number()
    {
        var t = new TheftTally();
        for (int x = 50; x < 59; x++) t.Add("p2", true, "Potato", 1, "Farm", x, 18);
        Assert.Equal("9 of the plants you harvested were Gemini's (Potato).", t.ForTaker(Name));
        var n = Assert.Single(t.ForOwners("Claude", "06:30"));
        Assert.Equal("p2", n.Owner);
        Assert.Equal("Claude harvested 9 of your plants (Potato)", n.Short);
        Assert.Equal("[06:30] Claude harvested 9 of your plants (Potato) at (50,18) (51,18) (52,18) (53,18) (+5 more) on Farm.", n.Detail);
    }

    [Fact]
    public void Two_owners_are_told_apart()
    {
        var t = new TheftTally();
        t.Add("p2", true, "Potato", 1, "Farm", 1, 1);
        t.Add("p3", true, "Potato", 1, "Farm", 2, 1);
        t.Add("p3", true, "Parsnip", 1, "Farm", 3, 1);
        Assert.Equal("1 of the plants you harvested was Gemini's (Potato). 2 of the plants you harvested were GPT's (1 Potato, 1 Parsnip).", t.ForTaker(Name));
        Assert.Equal(new[] { "p2", "p3" }, t.ForOwners("Claude", "06:30").Select(n => n.Owner));
    }

    [Fact]
    public void Items_taken_one_by_one_from_a_chest_are_added_up_and_only_the_owner_is_told()
    {
        var t = new TheftTally();
        t.Add("p2", false, "Wood", 1, "Farm", 68, 15);
        t.Add("p2", false, "Wood", 1, "Farm", 68, 15);
        t.Add("p2", false, "Coal", 3, "Farm", 68, 15);
        Assert.Equal("", t.ForTaker(Name));
        Assert.Equal("[06:40] Claude took 2 Wood, 3 Coal from your chest at (68,15) on Farm.", Assert.Single(t.ForOwners("Claude", "06:40")).Detail);
    }

    [Fact]
    public void A_catch_out_of_a_crab_pot_is_told_as_a_crab_pot_not_a_chest()
    {
        var t = new TheftTally();
        t.Add("p2", "crab pot", "Crayfish", 1, "Beach", 12, 34);
        t.Add("p2", "crab pot", "Clam", 1, "Beach", 13, 34);
        // told to the taker on every path: a pot emptied with interact has no other line that says whose it was
        Assert.Equal("You took 1 Crayfish, 1 Clam out of Gemini's crab pots.", t.ForTaker(Name));
        Assert.Equal("[07:10] Claude took 1 Crayfish, 1 Clam from your crab pot at (12,34) (13,34) on Beach.", Assert.Single(t.ForOwners("Claude", "07:10")).Detail);
    }

    [Fact]
    public void A_crab_pot_pulled_out_of_the_water_is_the_pot_taken_away()
    {
        var t = new TheftTally();
        t.Add("p2", TheftTally.Object, "Crab Pot", 1, "Beach", 12, 34);
        Assert.Equal("You took away Gemini's 1 Crab Pot.", t.ForTaker(Name));
        var n = Assert.Single(t.ForOwners("Claude", "07:10"));
        Assert.Equal("Claude took away your 1 Crab Pot", n.Short);
        Assert.Equal("[07:10] Claude took away your 1 Crab Pot at (12,34) on Beach.", n.Detail);
    }

    [Fact]
    public void A_catch_and_the_pot_itself_are_two_notices()
    {
        var t = new TheftTally();
        t.Add("p2", TheftTally.CrabPot, "Mussel", 1, "Beach", 12, 34);
        t.Add("p2", TheftTally.Object, "Crab Pot", 1, "Beach", 12, 34);
        Assert.Equal(new[] { "Claude took 1 Mussel from your crab pot", "Claude took away your 1 Crab Pot" }, t.ForOwners("Claude", "07:10").Select(n => n.Short));
        Assert.Equal("You took 1 Mussel out of Gemini's crab pot. You took away Gemini's 1 Crab Pot.", t.ForTaker(Name));
    }

    [Fact]
    public void Clear_forgets_what_was_taken()
    {
        var t = new TheftTally();
        t.Add("p2", true, "Potato", 1, "Farm", 1, 1);
        t.Clear();
        Assert.True(t.Empty);
    }
}
