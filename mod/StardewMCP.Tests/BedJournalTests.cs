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
        Assert.Contains("Farm day 5 has no journal yet", why);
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
        Assert.Contains("fish at 07:40", why);

        bed.Journaled(5, 5, "08:20");
        Assert.Null(bed.Refusal(5, journalOnFile: true));
    }

    [Fact]
    public void Going_to_bed_again_or_answering_the_game_needs_no_new_journal()
    {
        var bed = new BedJournal();
        bed.Journaled(5, 5, "20:00");
        bed.Acted("go_to_bed", 5, "20:00"); // woken in bed, said something (instant), lies down again
        bed.Acted("respond", 5, "20:10");
        bed.Acted("close_menu", 5, "20:10");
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
}
