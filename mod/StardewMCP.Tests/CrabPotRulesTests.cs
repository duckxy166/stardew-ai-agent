using System.Linq;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class CrabPotRulesTests
{
    private static string Name(string seat) => seat == "p2" ? "Gemini" : "GPT";

    [Theory]
    [InlineData(true, true, true, false, CrabPotState.Catch)]       // the bait stays in until the catch is taken
    [InlineData(true, true, false, true, CrabPotState.Catch)]
    [InlineData(false, false, true, false, CrabPotState.Baited)]
    [InlineData(false, false, false, true, CrabPotState.NeedsBait)]
    [InlineData(false, false, false, false, CrabPotState.NoBaitNeeded)]
    [InlineData(true, false, false, true, CrabPotState.Unsettled)]  // catch without the ready flag: another screen is mid-collect
    [InlineData(false, true, false, true, CrabPotState.Unsettled)]
    public void State_comes_from_catch_ready_and_bait(bool hasCatch, bool ready, bool baited, bool needsBait, CrabPotState want) =>
        Assert.Equal(want, CrabPotRules.StateOf(hasCatch, ready, baited, needsBait));

    [Fact]
    public void A_round_takes_only_your_own_pots_nearest_first()
    {
        var pots = new[]
        {
            new CrabPotView(30, 10, "p1", CrabPotState.Catch, "Crab", 1),
            new CrabPotView(12, 10, "p2", CrabPotState.Catch, "Clam", 1),      // Gemini's: not in a round of your own
            new CrabPotView(11, 10, null, CrabPotState.Catch, "Crayfish", 1),  // owner unknown: ask or decide, never by default
            new CrabPotView(14, 10, "p1", CrabPotState.Catch, "Shrimp", 1),
            new CrabPotView(10, 10, "p1", CrabPotState.Baited, Bait: "Bait"),  // nothing to do there
        };
        var round = CrabPotRules.Round(pots, "p1", all: false, haveBait: false, fromX: 10, fromY: 11);
        Assert.Equal(new[] { 14, 30 }, round.Select(p => p.X));
    }

    [Fact]
    public void Whose_all_adds_the_other_farmers_pots_and_the_unknown_ones()
    {
        var pots = new[]
        {
            new CrabPotView(12, 10, "p2", CrabPotState.Catch, "Clam", 1),
            new CrabPotView(11, 10, "p1", CrabPotState.Catch, "Crab", 1),
            new CrabPotView(13, 10, null, CrabPotState.Catch, "Crayfish", 1),
        };
        Assert.Equal(3, CrabPotRules.Round(pots, "p1", all: true, haveBait: false, fromX: 0, fromY: 0).Count);
    }

    [Fact]
    public void An_empty_pot_is_visited_only_with_bait_to_give()
    {
        var pots = new[] { new CrabPotView(5, 5, "p1", CrabPotState.NeedsBait) };
        Assert.Empty(CrabPotRules.Round(pots, "p1", all: false, haveBait: false, fromX: 0, fromY: 0));
        Assert.Single(CrabPotRules.Round(pots, "p1", all: false, haveBait: true, fromX: 0, fromY: 0));
    }

    [Fact]
    public void A_pot_that_needs_no_bait_or_is_being_emptied_is_never_visited()
    {
        var pots = new[]
        {
            new CrabPotView(5, 5, "p1", CrabPotState.NoBaitNeeded),
            new CrabPotView(6, 5, "p1", CrabPotState.Unsettled),
        };
        Assert.Empty(CrabPotRules.Round(pots, "p1", all: true, haveBait: true, fromX: 0, fromY: 0));
    }

    [Theory]
    [InlineData(true, false, 0, 1, 1)]   // the catch went into the inventory
    [InlineData(true, false, 3, 5, 2)]   // doubled by a book: counted, not assumed
    [InlineData(true, true, 0, 0, 0)]    // inventory full: the catch stays in the pot
    [InlineData(false, false, 0, 1, 0)]  // no catch before: whatever else came into the inventory is not a catch
    [InlineData(true, false, 2, 2, 0)]   // the catch is gone but not in this inventory (another screen took it)
    public void A_catch_counts_as_taken_only_when_it_left_the_pot_for_this_inventory(bool had, bool still, int before, int after, int want) =>
        Assert.Equal(want, CrabPotRules.CatchTaken(had, still, before, after));

    [Fact]
    public void Lines_say_whose_pot_and_what_it_holds()
    {
        Assert.Equal("- (12,34) yours: Crayfish READY to collect",
            CrabPotRules.Line(new CrabPotView(12, 34, "p1", CrabPotState.Catch, "Crayfish", 1), "p1", Name));
        Assert.Equal("- (13,34) Gemini's: 2 x Clam READY to collect",
            CrabPotRules.Line(new CrabPotView(13, 34, "p2", CrabPotState.Catch, "Clam", 2), "p1", Name));
        Assert.Equal("- (14,34) owner unknown: empty, needs bait",
            CrabPotRules.Line(new CrabPotView(14, 34, null, CrabPotState.NeedsBait), "p1", Name));
        Assert.Equal("- (15,34) yours: baited (Bait), nothing caught yet (a catch comes overnight)",
            CrabPotRules.Line(new CrabPotView(15, 34, "p1", CrabPotState.Baited, Bait: "Bait"), "p1", Name));
    }
}
