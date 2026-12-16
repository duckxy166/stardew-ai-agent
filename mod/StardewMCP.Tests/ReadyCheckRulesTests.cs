using System.Collections.Generic;
using System.Linq;
using Xunit;
using StardewMCP.Agent;

namespace StardewMCP.Tests;

public class ReadyCheckRulesTests
{
    // P1 host, P2 and P3 farmhands driven by AIs, P4 the camera farmer.
    private const long P1 = 1, P2 = 2, P3 = 3, Camera = 4;
    private static readonly long[] Online = { P1, P2, P3, Camera };
    private static readonly long[] Cameras = { Camera };
    private static readonly long[] Everyone = { }; // the game's "no list": every farmer online

    private static HashSet<long>? Required(string check, long[] game, bool everyone = false, long[]? online = null, long[]? cameras = null) =>
        ReadyCheckRules.Required(check, game, everyone, online ?? Online, cameras ?? Cameras);

    [Theory]
    [InlineData("sleep")]
    [InlineData("festivalStart")]
    [InlineData("startContest")]
    [InlineData("endContest")]
    [InlineData("festivalEnd")]
    [InlineData("weddingEnd1234")]
    [InlineData("MainEvent_spring13")]
    [InlineData("anything_a_later_version_adds")]
    public void A_check_that_waits_for_everyone_leaves_the_camera_out_on_any_day(string check)
    {
        // Season 1 day 13: festivalStart waited for 4 and the camera never answers (3/4 ready). Before, only "sleep"
        // and, on festival days, the festival checks were fixed; a wedding or any other check kept the camera.
        Assert.Equal(new[] { P1, P2, P3 }, Required(check, Everyone)!.OrderBy(x => x));
    }

    [Fact]
    public void The_movie_keeps_its_ticket_holders_and_only_loses_the_camera()
    {
        Assert.Null(Required("start_movie_7", new[] { P2, P3 })); // the game's own list, no camera in it: untouched
        Assert.Equal(new[] { P2, P3 }, Required("start_movie_7", new[] { P2, P3, Camera })!.OrderBy(x => x));
    }

    [Fact]
    public void A_list_written_here_follows_farmers_who_come_online_later()
    {
        var withoutP3 = new[] { P1, P2, Camera };
        Assert.Equal(new[] { P1, P2 }, Required("sleep", Everyone, online: withoutP3)!.OrderBy(x => x));
        Assert.Equal(new[] { P1, P2, P3 }, Required("sleep", new[] { P1, P2 }, everyone: true)!.OrderBy(x => x));
        Assert.Null(Required("sleep", new[] { P1, P2, P3 }, everyone: true)); // nothing changes: not written again
    }

    [Theory]
    [InlineData("wakeup")]
    [InlineData("ready_for_save")]
    public void The_nights_own_checks_keep_every_farmer(string check)
    {
        // Every screen answers these by itself, the camera's too, and the save needs every farmer.
        Assert.Null(Required(check, Everyone));
    }

    [Fact]
    public void Without_a_camera_online_the_game_decides()
    {
        Assert.Null(Required("sleep", Everyone, online: new[] { P1, P2, P3 }, cameras: new long[0]));
        Assert.Null(Required("sleep", Everyone, online: new[] { Camera })); // only the camera: never an empty list
    }

    // ------------------------------------------------------------------ over several ticks (ReadyCheckBook, as Bedtime uses it)

    /// <summary>One Bedtime tick on one check: what it writes, and the game then holds exactly that.</summary>
    private static HashSet<long> Tick(ReadyCheckBook book, object check, string name, HashSet<long> held, long[]? online = null)
    {
        if (book.Next(check, name, held, online ?? Online, Cameras, out bool everyone) is not { } want)
            return held;
        book.Wrote(check, want, everyone);
        return want;
    }

    [Fact]
    public void The_movie_list_stays_the_ticket_holders_on_the_next_ticks()
    {
        // Review of PR #98: the first tick took the camera out, the second saw "our" list and made it everyone online,
        // so P1 had to be ready for a movie he had no ticket for.
        var book = new ReadyCheckBook();
        var movie = new object();
        var held = new HashSet<long> { P2, P3, Camera };
        held = Tick(book, movie, "start_movie_7", held);
        Assert.Equal(new[] { P2, P3 }, held.OrderBy(x => x));
        held = Tick(book, movie, "start_movie_7", held);
        held = Tick(book, movie, "start_movie_7", held);
        Assert.Equal(new[] { P2, P3 }, held.OrderBy(x => x));
    }

    [Fact]
    public void Sleep_written_for_everyone_follows_a_farmer_who_joins_on_a_later_tick()
    {
        var book = new ReadyCheckBook();
        var sleep = new object();
        var held = Tick(book, sleep, "sleep", new HashSet<long>(), online: new[] { P1, P2, Camera });
        Assert.Equal(new[] { P1, P2 }, held.OrderBy(x => x));
        held = Tick(book, sleep, "sleep", held); // P3 is online now
        Assert.Equal(new[] { P1, P2, P3 }, held.OrderBy(x => x));
    }

    [Fact]
    public void A_list_the_game_rewrites_after_ours_is_the_games_again()
    {
        var book = new ReadyCheckBook();
        var check = new object();
        var held = Tick(book, check, "start_movie_1", new HashSet<long>()); // created empty: everyone but the camera
        Assert.Equal(new[] { P1, P2, P3 }, held.OrderBy(x => x));
        held = new HashSet<long> { P3, Camera }; // the ticket list arrives from P3's screen
        held = Tick(book, check, "start_movie_1", held);
        held = Tick(book, check, "start_movie_1", held);
        Assert.Equal(new[] { P3 }, held);
    }

    [Fact]
    public void A_new_day_makes_new_check_objects_and_the_old_memory_goes()
    {
        var book = new ReadyCheckBook();
        var yesterday = new object();
        Tick(book, yesterday, "start_movie_1", new HashSet<long>());
        book.KeepOnly(new object[0]);
        var today = new object();
        Assert.Null(book.Next(today, "start_movie_1", new HashSet<long> { P2, P3 }, Online, Cameras, out _));
    }
}
