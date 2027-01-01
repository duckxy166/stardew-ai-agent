using System.Collections.Generic;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

/// <summary>Which professions a level offers, what a loaded farmer still owes, and how long the night waits for a choice.</summary>
public class ProfessionRulesTests
{
    private const int Farming = 0, Fishing = 1, Combat = 4;
    private const int Rancher = 0, Tiller = 1, Artisan = 4, Fisher = 6;

    private static List<(int, int)> Owed(Dictionary<int, int> levels, params int[] professions) =>
        ProfessionRules.Owed(s => levels.GetValueOrDefault(s), new HashSet<int>(professions).Contains);

    [Fact]
    public void A_choice_lost_with_a_closed_save_is_read_back_from_the_farmer()
    {
        // Season 1, days 16 and 17: Fishing 5 was offered in the night, the save was loaded again and nothing was pending.
        Assert.Equal(new[] { (Fishing, 5) }, Owed(new() { [Farming] = 4, [Fishing] = 5 }));
        Assert.Empty(Owed(new() { [Farming] = 4, [Fishing] = 5 }, Fisher));
    }

    [Fact]
    public void Level_ten_owes_both_choices_until_each_is_made()
    {
        Assert.Equal(new[] { (Farming, 5), (Farming, 10) }, Owed(new() { [Farming] = 10 }));
        Assert.Equal(new[] { (Farming, 10) }, Owed(new() { [Farming] = 10 }, Tiller));
        Assert.Empty(Owed(new() { [Farming] = 10 }, Tiller, Artisan));
    }

    [Fact]
    public void Several_skills_can_owe_at_once_and_luck_never_does() =>
        Assert.Equal(new[] { (Farming, 5), (Combat, 5) }, Owed(new() { [Farming] = 5, [Combat] = 7, [5] = 10 }));

    [Fact]
    public void Level_ten_offers_what_the_level_five_choice_leads_to()
    {
        int[]? At(int level, params int[] has) => ProfessionRules.Options(new HashSet<int>(has).Contains, Farming, level);
        Assert.Equal(new[] { Rancher, Tiller }, At(5));
        Assert.Equal(new[] { 2, 3 }, At(10, Rancher));
        Assert.Equal(new[] { 4, 5 }, At(10, Tiller));
        Assert.Null(At(10)); // level 5 first
    }

    [Fact]
    public void The_night_waits_for_an_AI_that_was_asked_up_to_the_think_timeout()
    {
        int seconds = 0;
        for (int i = 0; i < 300; i++)
            Assert.True(ProfessionRules.NightWaits(inCall: false, asked: true, there: true, held: false, limit: 300, ref seconds));
        Assert.False(ProfessionRules.NightWaits(false, true, true, false, 300, ref seconds));
        seconds = 9999;
        Assert.True(ProfessionRules.NightWaits(false, true, true, false, 0, ref seconds)); // no limit configured
    }

    [Fact]
    public void A_pause_does_not_use_up_the_AIs_time()
    {
        int seconds = 300;
        Assert.True(ProfessionRules.NightWaits(false, asked: true, there: true, held: true, 300, ref seconds));
        Assert.Equal(300, seconds);
    }

    [Fact]
    public void The_night_never_waits_for_an_AI_that_was_not_asked_or_has_gone()
    {
        int seconds = 0;
        Assert.False(ProfessionRules.NightWaits(false, asked: false, there: true, held: false, 300, ref seconds)); // passed out
        Assert.False(ProfessionRules.NightWaits(false, asked: true, there: false, held: false, 300, ref seconds));
        Assert.False(ProfessionRules.NightWaits(false, asked: true, there: false, held: true, 300, ref seconds)); // gone under stop_now
        Assert.True(ProfessionRules.NightWaits(inCall: true, asked: false, there: true, held: false, 300, ref seconds)); // go_to_bed hands it over
    }
}
