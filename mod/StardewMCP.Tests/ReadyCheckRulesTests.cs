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

    private static HashSet<long>? Required(string check, long[] game, bool ours = false, long[]? online = null, long[]? cameras = null) =>
        ReadyCheckRules.Required(check, game, ours, online ?? Online, cameras ?? Cameras);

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
        Assert.Equal(new[] { P1, P2, P3 }, Required("sleep", new[] { P1, P2 }, ours: true)!.OrderBy(x => x));
        Assert.Null(Required("sleep", new[] { P1, P2, P3 }, ours: true)); // nothing changes: not written again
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
}
