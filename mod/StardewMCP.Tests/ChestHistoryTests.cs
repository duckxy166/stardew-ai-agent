using System;
using System.Linq;
using System.Text.Json;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class ChestHistoryTests
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static ChestChange Put(string seat, string? save, string item = "Wood", int x = 10) =>
        new(3, "10:00", seat, "Farmer", null, "put", item, 1, "Farm", x, 10, save);

    private static string Line(ChestChange c) => JsonSerializer.Serialize(c, Json);

    private static ChestHistory Read(string save, bool unmarked, params string[] lines) => ChestHistory.Read(lines, save, unmarked, Json);

    [Fact]
    public void A_chest_on_the_same_spot_of_another_farm_gives_no_owner_and_no_history()
    {
        var lines = new[] { Line(Put("p2", "FarmA_1")), Line(Put("p3", "FarmB_2", "Stone")) };
        Assert.Equal("p2", Read("FarmA_1", false, lines).FirstUserOf("Farm", 10, 10));
        var b = Read("FarmB_2", false, lines);
        Assert.Equal("p3", b.FirstUserOf("Farm", 10, 10));
        Assert.Equal("Stone", Assert.Single(b.Recent).Item);
        Assert.Null(Read("FarmC_3", false, lines).FirstUserOf("Farm", 10, 10));
    }

    [Fact]
    public void Older_lines_without_a_save_count_only_when_the_folder_held_one_farm()
    {
        const string old = "{\"day\":1,\"time\":\"10:40\",\"seat\":\"p3\",\"farmer\":\"GPT\",\"action\":\"put\",\"item\":\"Wood\",\"count\":9,\"location\":\"Farm\",\"x\":10,\"y\":10}";
        Assert.Equal("p3", Read("FarmA_1", true, old).FirstUserOf("Farm", 10, 10));
        Assert.Null(Read("FarmA_1", false, old).FirstUserOf("Farm", 10, 10));
    }

    [Fact]
    public void The_journals_tell_whether_the_folder_held_one_farm()
    {
        Assert.True(ChestHistory.OnlySaveIn(new[] { "FarmA_1|p1|1", "FarmA_1|p2|1", "" }, "FarmA_1"));
        Assert.False(ChestHistory.OnlySaveIn(new[] { "FarmA_1|p1|1", "FarmB_2|p1|1" }, "FarmA_1"));
        Assert.False(ChestHistory.OnlySaveIn(new[] { "FarmB_2|p1|1" }, "FarmA_1"));
        Assert.False(ChestHistory.OnlySaveIn(Array.Empty<string>(), "FarmA_1"));
    }

    [Fact]
    public void A_broken_line_does_not_lose_the_others()
    {
        var h = Read("FarmA_1", false, "{\"day\":1,\"ti", "null", "{}", "", Line(Put("p2", "FarmA_1")));
        Assert.Equal("p2", h.FirstUserOf("Farm", 10, 10));
        Assert.Single(h.Recent);
    }

    [Fact]
    public void The_first_seat_to_use_a_chest_is_known_at_once_and_stays()
    {
        var h = new ChestHistory();
        h.Add(new[] { Put("p2", "FarmA_1") });
        Assert.Equal("p2", h.FirstUserOf("Farm", 10, 10));
        h.Add(new[] { Put("p3", "FarmA_1") });
        Assert.Equal("p2", h.FirstUserOf("Farm", 10, 10));
    }

    [Fact]
    public void Only_the_last_changes_are_kept_but_the_first_user_is_not_forgotten()
    {
        var h = new ChestHistory();
        h.Add(new[] { Put("p2", "FarmA_1") });
        h.Add(Enumerable.Range(0, ChestHistory.KeepChanges).Select(i => Put("p3", "FarmA_1", x: 20)));
        Assert.Equal(ChestHistory.KeepChanges, h.Recent.Count);
        Assert.DoesNotContain(h.Recent, c => c.Seat == "p2");
        Assert.Equal("p2", h.FirstUserOf("Farm", 10, 10));
    }
}
