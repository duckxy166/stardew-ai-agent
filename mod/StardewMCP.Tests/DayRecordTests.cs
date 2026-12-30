using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class DayRecordTests
{
    private static readonly Dictionary<string, string> Names = new() { ["p1"] = "ส้ม", ["p2"] = "ฟ้า", ["p3"] = "เขียว" };

    private static string? NameOf(string seat) => Names.TryGetValue(seat, out var n) ? n : null;

    /// <summary>One log line: p1, at the Farm, a successful result, unless the fields say otherwise.</summary>
    private static string E(object fields)
    {
        var d = new Dictionary<string, object?> { ["player"] = "p1", ["location"] = "Farm", ["kind"] = "result", ["ok"] = true };
        foreach (var p in JsonSerializer.SerializeToElement(fields).EnumerateObject())
            d[p.Name] = p.Value;
        return JsonSerializer.Serialize(d);
    }

    // the runner's sample day (runner/tests/test_day_record.py before the record moved here)
    private static readonly string[] Day =
    {
        E(new { gameTime = "06:50", tool = "harvest_all", money = 912, text = "Harvested 22 of 22 ready tiles on Farm.\nInventory change: Potato +24, Green Bean +1" }),
        E(new { gameTime = "09:00", tool = "water_all", text = "Watered 75 of 75 of your crops on Farm (2 refills).", money = 912 }),
        E(new { gameTime = "09:10", tool = "plant", money = 912, text = "Planted 20 Strawberry Seeds on 20 of 50 empty tilled tiles in (57,17) 19x15 on Farm. Stopped: ran out of seeds." }),
        E(new { gameTime = "09:20", tool = "water_all", ok = false, text = "Watered 99 of 99 of your crops on Farm." }),
        E(new { gameTime = "09:40", tool = "water_all", text = "Watered 20 of 20 of your crops on Farm.", money = 912 }),
        E(new { gameTime = "09:41", tool = "water_all", text = "Watered 18 of 18 of your crops on Farm.", money = 912 }),
        E(new { gameTime = "12:30", location = "Town", tool = "talk_to", money = 12,
                text = "Talking to เฮลีย์ (friendship 0 hearts). Points 40 -> 0 (-40). Gift: เฮลีย์ disliked Dandelion (now you know this taste). เฮลีย์ says: \"อี๋!\"" }),
        E(new { gameTime = "13:40", location = "Forest", tool = "fish", money = 12,
                text = "Fished from (34,40) facing right over 8 water tiles: 2 cast(s), 1 fish.\nCast 1/2: CAUGHT a fish, Inventory change: Sunfish +1, energy -8.\nInventory change: Sunfish +1, Coal +2" }),
        E(new { gameTime = "14:00", kind = "say", text = "สวัสดีครับ" }),
        E(new { gameTime = "15:00", player = "p2", tool = "water_all", text = "Watered 500 of 500 of your crops on Farm.", money = 1 }),
        E(new { gameTime = "15:10", kind = "think", text = "my secret" }),
        E(new { gameTime = "15:20", kind = "chest", text = "ส้ม took 1 Axe", money = 500 }),
    };

    [Fact]
    public void The_record_holds_what_was_done_in_order_and_added_up()
    {
        var text = DayRecord.Record(Day, "p1", NameOf);
        Assert.Contains("- 06:50 Farm: harvested or picked up: 24 Potato, 1 Green Bean", text);
        Assert.Contains("- 09:40 Farm: watered crops: 38", text); // the same thing twice in a row is one line
        Assert.Contains("- 12:30 Town: talked with: เฮลีย์; gave a gift: เฮลีย์ disliked Dandelion", text);
        Assert.Contains("- 13:40 Forest: fished, 2 casts; got from the water: 1 Sunfish, 2 Coal", text);
        Assert.Contains("said: \"สวัสดีครับ\"", text);
        var total = text.Split('\n')[^1];
        Assert.StartsWith("In all: watered crops: 113; planted: 20 Strawberry Seeds", total);
        Assert.EndsWith("money: 912g -> 12g", total);
    }

    [Fact]
    public void A_story_scene_is_part_of_the_day()
    {
        var day = new[]
        {
            E(new { gameTime = "09:10", location = "Town", kind = "event", tool = "cutscene", text = "ส้ม lived through a scene with Lewis, Robin", args = new { villagers = new[] { "Lewis", "Robin" } } }),
            E(new { gameTime = "10:00", location = "Beach", kind = "event", tool = "heart_event_start", text = "...", args = new { villager = "Haley" } }),
        };
        Assert.Equal("- 09:10 Town: was in a story scene: with Lewis, Robin\n- 10:00 Beach: was in a story scene: with Haley", DayRecord.Record(day, "p1", NameOf));
    }

    [Fact]
    public void A_scene_is_remembered_with_what_it_was_about_once()
    {
        var day = new[]
        {
            E(new { gameTime = "09:10", location = "Town", kind = "event", tool = "heart_event_start", text = "...", args = new { eventId = "34", villager = "Penny" } }),
            E(new { gameTime = "09:10", location = "Town", kind = "event", tool = "scene_memory", text = "with Penny (you answered \"You were kind.\")", args = new { eventId = "34" } }),
            E(new { gameTime = "09:20", location = "Farm", kind = "event", tool = "cutscene", text = "...", args = new { eventId = "65", villagers = new[] { "Demetrius" } } }),
            E(new { gameTime = "10:00", location = "Town", kind = "event", tool = "scene_memory", text = "with Kent", args = new { eventId = "63" }, player = "p2" }),
        };
        Assert.Equal("- 09:10 Town: was in a story scene: with Penny (you answered \"You were kind.\")\n- 09:20 Farm: was in a story scene: with Demetrius",
                     DayRecord.Record(day, "p1", NameOf));
    }

    [Fact]
    public void Failures_other_farmers_thoughts_and_coordinates_stay_out()
    {
        var text = DayRecord.Record(Day, "p1", NameOf);
        foreach (var hidden in new[] { "99", "500", "secret", "(57,17)", "(34,40)" })
            Assert.DoesNotContain(hidden, text);
        Assert.Equal("", DayRecord.Record(Day, "p3", NameOf));
        Assert.Equal("", DayRecord.Record(new string[0], "p1", NameOf));
    }

    [Fact]
    public void A_long_day_keeps_its_newest_lines_and_the_whole_total()
    {
        int n = DayRecord.MaxLines + 5;
        var day = Enumerable.Range(0, n).Select(i => E(new { gameTime = $"{i}", location = $"L{i}", tool = "water_all", text = "Watered 1 of 1" }));
        var lines = DayRecord.Record(day, "p1", NameOf).Split('\n');
        Assert.StartsWith("(the first 5 lines are left out", lines[0]);
        Assert.Equal($"In all: watered crops: {n}", lines[^1]);
        Assert.Equal(DayRecord.MaxLines + 2, lines.Length);
    }

    [Fact]
    public void A_line_cut_short_by_a_crash_is_skipped()
    {
        var day = Day.Concat(new[] { "{\"player\":\"p1\",\"kind\":\"res" }).ToList();
        Assert.Contains("watered crops: 113", DayRecord.Record(day, "p1", NameOf));
    }

    // Season 1: ส้ม gave ฟ้า potatoes, then gave them again the next day: his memory still had them.

    [Fact]
    public void Giving_to_another_farmer_is_on_the_givers_record_and_the_receivers()
    {
        var day = new[]
        {
            E(new { gameTime = "10:00", kind = "give", text = "6 x Potato", args = new { to = "p2" } }),
            E(new { gameTime = "11:00", player = "p3", kind = "give", text = "2 x Wood", args = new { to = "p1" } }),
            E(new { gameTime = "11:00", player = "p3", kind = "give", text = "9 x Stone", args = new { to = "p2" } }),
        };
        var mine = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("- 10:00 Farm: gave: 6 Potato to ฟ้า", mine);
        Assert.Contains("- 11:00 Farm: got: 2 Wood from เขียว", mine);
        Assert.DoesNotContain("Stone", mine); // given to someone else: not this farmer's business
        Assert.Contains("gave: 6 Potato to ฟ้า; got: 2 Wood from เขียว", mine.Split('\n')[^1]);

        var hers = DayRecord.Record(day, "p2", NameOf);
        Assert.Contains("got: 6 Potato from ส้ม", hers);
        Assert.Contains("got: 6 Potato from ส้ม, 9 Stone from เขียว", hers); // the same thing at the same place: one line
        Assert.DoesNotContain("gave:", hers);
    }

    [Fact]
    public void Putting_in_and_taking_from_chests_says_whose_chest()
    {
        var day = new[]
        {
            E(new { gameTime = "08:00", kind = "chest", text = "ส้ม put 30 Pumpkin into their own chest at Farm (60,15)",
                    args = new { owner = "p1", changes = new object[] { new { action = "put", item = "Pumpkin", count = 30 }, new { action = "took", item = "Axe", count = 1 } } } }),
            E(new { gameTime = "08:10", kind = "chest", text = "ส้ม took 5 Coal from ฟ้า's chest at Farm (61,15)",
                    args = new { owner = "p2", changes = new object[] { new { action = "took", item = "Coal", count = 5 } } } }),
            E(new { gameTime = "08:20", kind = "chest", text = "ส้ม put 2 Wood into an unowned chest",
                    args = new { changes = new object[] { new { action = "put", item = "Wood", count = 2 } } } }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("- 08:00 Farm: put in your chest: 30 Pumpkin; took from your chest: 1 Axe", text);
        Assert.Contains("- 08:10 Farm: took from ฟ้า's chest: 5 Coal", text);
        Assert.Contains("- 08:20 Farm: put in a chest: 2 Wood", text);
        var total = text.Split('\n')[^1];
        Assert.Contains("put in your chest: 30 Pumpkin", total);
        Assert.Contains("took from ฟ้า's chest: 5 Coal", total);
        var shipped = DayRecord.Totals(day.Append(E(new { gameTime = "09:00", tool = "ship", text = "Shipped 2x Coal (worth 30g)" })), "p1", NameOf);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(shipped, "shipping bin"));
    }

    // Season 1 day 7: the carrots ส้ม harvested were ฟ้า's (the mod logs a theft per plant).

    [Fact]
    public void A_harvest_says_how_much_came_from_another_farmers_plot()
    {
        var day = new[]
        {
            E(new { gameTime = "07:00", kind = "action", tool = "harvest_all", text = "เก็บผัก" }),
            E(new { gameTime = "07:00", kind = "theft", text = "p1 took Carrot from p2's crop at Farm (52,21)", args = new { victim = "p2", what = "crop", item = "Carrot" } }),
            E(new { gameTime = "07:00", kind = "theft", text = "p1 took Carrot from p2's crop at Farm (52,22)", args = new { victim = "p2", what = "crop", item = "Carrot" } }),
            E(new { gameTime = "07:10", tool = "harvest_all", text = "Harvested 3 of 3 ready tiles on Farm.\nInventory change: Carrot +3" }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("- 07:10 Farm: harvested or picked up: 3 Carrot (2 plants were ฟ้า's)", text);
        Assert.DoesNotContain("(52,21)", text);
        Assert.Contains("harvested or picked up: 3 Carrot (2 plants were ฟ้า's)", text.Split('\n')[^1]);
    }

    [Fact]
    public void Plants_taken_by_an_action_that_names_no_harvest_still_count()
    {
        var day = new[]
        {
            E(new { gameTime = "07:00", kind = "action", tool = "harvest", text = "เก็บ" }),
            E(new { gameTime = "07:00", kind = "theft", text = "p1 took Potato from p2's crop", args = new { victim = "p2", what = "crop", item = "Potato" } }),
            E(new { gameTime = "07:00", tool = "harvest", text = "Interrupted: your harvest was stopped at Farm (5,5) before it finished, because ฟ้า mentioned you in chat." }),
            E(new { gameTime = "07:20", kind = "action", tool = "harvest", text = "เก็บอีก" }),
            E(new { gameTime = "07:20", tool = "harvest", text = "Harvested 1 of 1.\nInventory change: Parsnip +1" }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("harvested others' plants: 1 Potato (ฟ้า's)", text);
        Assert.Contains("- 07:20 Farm: harvested or picked up: 1 Parsnip", text);
        Assert.DoesNotContain("Parsnip (", text); // the theft of the earlier action is not carried over
    }

    [Fact]
    public void An_interrupted_fish_counts_what_it_caught_before_it_stopped()
    {
        var day = new[]
        {
            E(new { gameTime = "16:00", location = "Beach", tool = "fish",
                    text = "Interrupted: your fish was stopped at Beach (30,35) before it finished, because ฟ้า mentioned you in chat.\n" +
                           "So far: 2 cast(s), 1 fish.\nInventory change: Sardine +1" }),
        };
        Assert.Contains("- 16:00 Beach: fished, 2 casts; got from the water: 1 Sardine", DayRecord.Record(day, "p1", NameOf));
    }

    [Fact]
    public void A_round_of_crab_pots_counts_the_catches_not_the_bait()
    {
        var day = new[]
        {
            E(new { gameTime = "07:10", location = "Beach", tool = "crab_pots",
                    text = "Crab pots on Beach: collected 2 catches, put bait in 2.\n- (12,34) yours: collected 1 x Crayfish, put in Bait\n" +
                           "- (13,34) yours: collected 1 x Clam, put in Bait\nInventory change: Crayfish +1, Clam +1, Bait -2" }),
            E(new { gameTime = "07:30", location = "Beach", tool = "crab_pots", text = "Crab pots on Beach (2):\n- (12,34) yours: baited (Bait), nothing caught yet (a catch comes overnight)" }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("- 07:10 Beach: got from the water: 1 Crayfish, 1 Clam", text);
        Assert.DoesNotContain("07:30", text); // looking at the pots is not something done
    }

    [Fact]
    public void A_catch_out_of_anothers_crab_pot_and_a_pot_taken_away_say_whose_they_were()
    {
        var day = new[]
        {
            E(new { gameTime = "06:50", location = "Beach", kind = "theft", text = "p1 took 1 x Mussel from p2's crab pot at Beach (58,4)",
                    args = new { victim = "p2", what = "crab pot", item = "1 x Mussel" } }),
            E(new { gameTime = "06:50", location = "Beach", tool = "interact", text = "Interacted with (58,4). Inventory change: Mussel +1" }),
            E(new { gameTime = "07:00", location = "Beach", kind = "theft", text = "p1 took away p2's Crab Pot at Beach (58,4)",
                    args = new { victim = "p2", what = "object", item = "1 x Crab Pot" } }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("took out of others' crab pots: 1 Mussel (ฟ้า's)", text);
        Assert.Contains("took away: 1 Crab Pot (ฟ้า's)", text);
    }

    [Fact]
    public void An_interrupted_harvest_keeps_what_it_put_in_the_inventory()
    {
        var day = new[]
        {
            E(new { gameTime = "08:00", tool = "harvest_all",
                    text = "Interrupted: your harvest_all was stopped at Farm (60,20) before it finished, because ฟ้า mentioned you in chat.\n" +
                           "Inventory change: Potato +5" }),
            E(new { gameTime = "08:10", tool = "use_tool", text = "Interrupted: your use_tool was stopped at Farm (61,20) before it finished, because rain." }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("- 08:00 Farm: harvested or picked up: 5 Potato", text);
        Assert.DoesNotContain("use_tool", text); // nothing came of it
    }

    [Fact]
    public void A_farmer_is_told_what_others_did_at_its_chest()
    {
        var day = new[]
        {
            E(new { gameTime = "13:00", player = "p2", kind = "chest", text = "ฟ้า took 5 Coal from ส้ม's chest",
                    args = new { owner = "p1", changes = new object[] { new { action = "took", item = "Coal", count = 5 }, new { action = "put", item = "Stone", count = 3 } } } }),
            E(new { gameTime = "13:10", player = "p2", kind = "chest", text = "ฟ้า put 2 Wood into their own chest",
                    args = new { owner = "p2", changes = new object[] { new { action = "put", item = "Wood", count = 2 } } } }),
        };
        var mine = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("- 13:00 Farm: ฟ้า took from your chest: 5 Coal; ฟ้า put in your chest: 3 Stone", mine);
        Assert.DoesNotContain("Wood", mine); // her own chest: not ส้ม's business
        Assert.Contains("ฟ้า took from your chest: 5 Coal", mine.Split('\n')[^1]);
    }

    // CodeRabbit on #101: result formats the record did not read

    [Fact]
    public void Planting_on_given_tiles_takes_the_seed_from_the_action()
    {
        var day = new[]
        {
            E(new { gameTime = "08:00", kind = "action", tool = "plant", text = "ปลูก", args = new { item = "Parsnip Seeds", tiles = new[] { new[] { 1, 2 } } } }),
            E(new { gameTime = "08:00", tool = "plant", text = "Planted 3/4 tiles.\n(5,6) not tilled soil" }),
            E(new { gameTime = "08:10", kind = "action", tool = "plant", text = "ปลูก", args = new { item = "Kale Seeds" } }),
            E(new { gameTime = "08:10", tool = "plant", text = "Planted 0/2 tiles." }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("- 08:00 Farm: planted: 3 Parsnip Seeds", text);
        Assert.DoesNotContain("Kale", text);
    }

    [Fact]
    public void A_craft_or_a_dish_that_makes_several_counts_what_it_made()
    {
        var day = new[]
        {
            E(new { gameTime = "09:00", tool = "craft", text = "Crafted 3x Torch (15 items). Inventory change: Torch +15, Wood -3" }),
            E(new { gameTime = "09:00", tool = "craft", text = "Crafted 1x Torch (5 items)." }),
            E(new { gameTime = "09:10", location = "FarmHouse", tool = "cook", text = "Cooked 2x Fried Egg. Inventory change: Fried Egg +2" }),
            E(new { gameTime = "09:10", location = "FarmHouse", tool = "cook", text = "Cooked 1x Maki Roll (2 dishes)." }),
            E(new { gameTime = "09:20", location = "FarmHouse", tool = "cook", text = "Your cooking recipes: Fried Egg (Egg), ..." }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("- 09:00 Farm: crafted: 20 Torch", text); // one key, the items made
        Assert.Contains("- 09:10 FarmHouse: cooked: 2 Fried Egg, 2 Maki Roll", text);
        Assert.Contains("crafted: 20 Torch; cooked: 2 Fried Egg, 2 Maki Roll", text.Split('\n')[^1]);
    }

    [Fact]
    public void Leaving_the_skull_cavern_counts_like_the_mines()
    {
        var day = new[]
        {
            E(new { gameTime = "15:00", location = "Mine", tool = "leave_mine", text = "Left the mines from floor 12; you are now at the Mine entrance (floor 0) (climbed 1 ladder). 10 game minutes passed" }),
            E(new { gameTime = "18:00", location = "SkullCave", tool = "leave_mine", text = "Left the Skull Cavern from floor 3; you are now at the Skull Cave entrance in Calico Desert (warped). 0 game minutes passed" }),
        };
        var text = DayRecord.Record(day, "p1", NameOf);
        Assert.Contains("left: the mines from floor 12", text);
        Assert.Contains("left: the Skull Cavern from floor 3", text);
    }

    [Fact]
    public void Tilling_and_clearing_are_in_the_totals()
    {
        var day = new[]
        {
            E(new { gameTime = "07:00", tool = "till_area", text = "Tilled 12 of 12 tiles" }),
            E(new { gameTime = "07:30", location = "Forest", tool = "clear_area", text = "Cleared 7 tiles" }),
        };
        Assert.Equal("In all: tilled tiles: 12; cleared tiles: 7", DayRecord.Totals(day, "p1", NameOf));
    }
}
