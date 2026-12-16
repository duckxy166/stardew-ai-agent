using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class BedJournalTests
{
    [Fact]
    public void Bed_needs_a_journal_for_today()
    {
        var bed = new BedJournal();
        var why = bed.Refusal(5, journalOnFile: false);
        Assert.NotNull(why);
        Assert.Contains("farm day 5 has no journal yet", why);
    }

    // Season 1: a diary written at 7:30 stayed the day's diary after 50 more minutes of play.
    [Fact]
    public void An_action_after_the_journal_needs_a_new_journal()
    {
        var bed = new BedJournal();
        bed.Acted("water_all", 5, "07:10");
        bed.Journaled(5, 5, "07:30");
        Assert.Null(bed.Refusal(5, journalOnFile: true));

        bed.Acted("fish", 5, "07:40");
        var why = bed.Refusal(5, journalOnFile: true);
        Assert.NotNull(why);
        Assert.Contains("at 07:30", why);
        Assert.Contains("fish, ended at 07:40", why);

        bed.Journaled(5, 5, "08:20");
        Assert.Null(bed.Refusal(5, journalOnFile: true));
    }

    [Fact]
    public void A_catch_up_journal_for_yesterday_does_not_cover_today()
    {
        var bed = new BedJournal();
        bed.Acted("walk_to", 5, "06:10");
        bed.Journaled(4, 5, "06:20");
        Assert.NotNull(bed.Refusal(5, journalOnFile: true));
    }

    [Fact]
    public void A_new_day_starts_clean_and_a_restarted_game_trusts_the_journal_on_file()
    {
        var bed = new BedJournal();
        bed.Acted("walk_to", 5, "23:00");
        Assert.Null(bed.Refusal(6, journalOnFile: true)); // the actions were yesterday's
        Assert.NotNull(bed.Refusal(6, journalOnFile: false));
    }

    // ------------------------------------------------------------------ which finished calls count (AgentRuntime.Finish)

    [Fact]
    public void Only_the_AIs_own_actions_that_did_something_count()
    {
        Assert.True(BedJournal.Counts("walk_to", fromAgent: true, instant: false, ok: true, ranTicks: 1, inBed: false));
        Assert.True(BedJournal.Counts("walk_to", true, false, ok: false, ranTicks: 200, inBed: false)); // walked, then failed
        Assert.False(BedJournal.Counts("walk_to", true, false, ok: false, ranTicks: 0, inBed: false));  // refused at once (no path)
        Assert.False(BedJournal.Counts("walk_to", true, false, ok: false, ranTicks: 1, inBed: false));  // refused on its first step
        Assert.False(BedJournal.Counts("walk_to", fromAgent: false, false, true, 200, false));           // runner or test hooks
        Assert.False(BedJournal.Counts("say", true, instant: true, true, 0, false));                     // talking
        foreach (var answer in new[] { "go_to_bed", "respond", "close_menu", "menu" })
            Assert.False(BedJournal.Counts(answer, true, false, true, 100, false));
    }

    [Fact]
    public void Resting_or_waiting_on_the_bed_is_not_getting_up()
    {
        Assert.False(BedJournal.Counts("rest", true, false, true, 300, inBed: true));
        Assert.False(BedJournal.Counts("wait", true, false, true, 300, inBed: true));
        Assert.True(BedJournal.Counts("wait", true, false, true, 300, inBed: false));
        Assert.True(BedJournal.Counts("walk_to", true, false, true, 300, inBed: true));
    }

    // ------------------------------------------------------------------ a sleeper (item 6)

    // Season 1 days 8 and 13: เขียว got out of bed only because ฟ้า "came into view".
    [Fact]
    public void Only_someone_talking_reaches_a_sleeper()
    {
        Assert.True(SleepRules.Wakes("mention"));
        foreach (var kind in new[] { "arrived", "house", "gift", "theft", "weather", "crows" })
            Assert.False(SleepRules.Wakes(kind));
    }

    [Fact]
    public void A_woken_sleeper_lies_on_with_go_to_bed_and_gets_up_for_anything_else()
    {
        Assert.True(SleepRules.BackToSleep("go_to_bed"));
        Assert.False(SleepRules.BackToSleep("walk_to"));
        Assert.False(SleepRules.BackToSleep("rest"));
        // lying on is not an action: the journal written before bed still covers the day
        var bed = new BedJournal();
        bed.Journaled(5, 5, "20:00");
        Assert.False(BedJournal.Counts("go_to_bed", true, false, true, 50, inBed: true));
        Assert.Null(bed.Refusal(5, journalOnFile: true));
    }
}
