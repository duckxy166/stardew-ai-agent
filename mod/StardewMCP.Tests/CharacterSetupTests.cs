using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class CharacterSetupTests
{
    private static readonly Dictionary<string, IReadOnlyList<string>> Pets = new()
    {
        ["Cat"] = new[] { "0", "1", "2", "3", "4" },
        ["Dog"] = new[] { "0", "1", "2", "3", "4" },
    };

    [Fact]
    public void Skin_is_shown_one_higher_than_its_value()
    {
        var skin = CharacterSetup.Skin();
        Assert.Equal(24, skin.Count);
        Assert.Equal(new CharacterSetup.Option(1, 0), skin[0]);
        Assert.Equal(new CharacterSetup.Option(24, 23), skin[^1]);
    }

    [Fact]
    public void Accessory_one_is_none()
    {
        var acc = CharacterSetup.Accessory();
        Assert.Equal(31, acc.Count);
        Assert.Equal(new CharacterSetup.Option(1, -1), acc[0]);
        Assert.Equal(new CharacterSetup.Option(31, 29), acc[^1]);
    }

    [Fact]
    public void Hair_is_numbered_by_position_not_by_index()
    {
        // The game's list has gaps (styles from Data/HairData are added after the texture's own).
        var hair = CharacterSetup.Hair(new[] { 0, 1, 2, 100, 101 });
        Assert.Equal(new CharacterSetup.Option(4, 100), hair[3]);
        Assert.Equal(5, hair.Count);
    }

    [Fact]
    public void Clothing_shows_the_sprite_index_plus_one_and_keeps_the_creator_order()
    {
        var shirts = CharacterSetup.Clothing(new[] { ("1000", 0), ("1001", 1), ("1012", 12) });
        Assert.Equal(new[] { 1, 2, 13 }, shirts.Select(o => o.Number));
        Assert.Equal("1012", shirts[2].Value);
    }

    [Fact]
    public void Repeated_numbers_are_listed_in_the_notes()
    {
        var json = CharacterSetup.LookOptionsJson(new List<int> { 0, 1 }, new List<(string, int)> { ("1000", 0), ("2000", 0) },
            new List<(string, int)> { ("0", 0) }, new[] { ("Cat", "0") });
        using var doc = JsonDocument.Parse(json);
        var notes = doc.RootElement.GetProperty("notes");
        Assert.Equal("1 = none", notes.GetProperty("accessory").GetString());
        Assert.Contains("numbers 1", notes.GetProperty("shirt").GetString());
        Assert.False(notes.TryGetProperty("pants", out _));
    }

    [Fact]
    public void Look_options_reply_has_the_shape_the_runner_reads()
    {
        var json = CharacterSetup.LookOptionsJson(new List<int> { 0, 1, 2 }, new List<(string, int)> { ("1000", 0) },
            new List<(string, int)> { ("0", 0), ("1", 1) }, new[] { ("Cat", "0"), ("Dog", "2") });
        using var doc = JsonDocument.Parse(json);
        var slots = doc.RootElement.GetProperty("slots");
        Assert.Equal(new[] { "skin", "hair", "shirt", "pants", "accessory" }, slots.EnumerateObject().Select(p => p.Name));
        var skin = slots.GetProperty("skin")[23];
        Assert.Equal(24, skin.GetProperty("number").GetInt32());
        Assert.Equal(23, skin.GetProperty("value").GetInt32());
        Assert.Equal("1000", slots.GetProperty("shirt")[0].GetProperty("value").GetString());
        Assert.Equal(-1, slots.GetProperty("accessory")[0].GetProperty("value").GetInt32());
        var dog = doc.RootElement.GetProperty("pets")[1];
        Assert.Equal("Dog", dog.GetProperty("type").GetString());
        Assert.Equal("2", dog.GetProperty("breed").GetString());
    }

    [Theory]
    [InlineData("  Cats  ", "Cats")]
    [InlineData("rainy\ndays", "rainy days")]
    public void Favorite_thing_is_one_trimmed_line(string raw, string want)
    {
        Assert.True(CharacterSetup.TryFavoriteThing(raw, out var fav, out _));
        Assert.Equal(want, fav);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("a favourite thing far too long")]
    public void Favorite_thing_must_fit(string raw)
    {
        Assert.False(CharacterSetup.TryFavoriteThing(raw, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void New_farm_spells_the_pet_as_the_game_does()
    {
        Assert.True(CharacterSetup.TryNewFarm(" Som ", "sandbox", "cat", 3, false, out var spec, out var error), error);
        Assert.Equal(new CharacterSetup.NewFarmSpec("Som", "sandbox", "Cat", 3, false), spec);
    }

    [Theory]
    [InlineData("", "sandbox", "Cat", 3)]
    [InlineData("Som", "", "Cat", 3)]
    [InlineData("Som", "sandbox", "Hamster", 3)]
    [InlineData("Som", "sandbox", "Dog", 4)]
    [InlineData("Som", "sandbox", "Dog", 0)]
    public void New_farm_refuses(string name, string farm, string pet, int cabins)
    {
        Assert.False(CharacterSetup.TryNewFarm(name, farm, pet, cabins, false, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void Farmer_name_is_cleaned_and_kept_in_thai()
    {
        Assert.True(CharacterSetup.TryFarmerName(" ส้ม ", new[] { "ฟ้า", "เขียว" }, out var name, out var error), error);
        Assert.Equal("ส้ม", name);
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("a farmer name far too long")]
    [InlineData("ฟ้า")]
    [InlineData("CAMERA")]
    public void Farmer_name_must_fit_and_be_free(string raw)
    {
        Assert.False(CharacterSetup.TryFarmerName(raw, new[] { "ฟ้า", "Camera" }, out _, out var error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void Pet_type_matches_without_case()
    {
        Assert.True(CharacterSetup.TryPet("dog", "2", " Mochi ", Pets, out var type, out var name, out var error), error);
        Assert.Equal("Dog", type);
        Assert.Equal("Mochi", name);
    }

    [Fact]
    public void Pet_name_may_be_left_to_the_game()
    {
        Assert.True(CharacterSetup.TryPet("Cat", "0", "", Pets, out _, out var name, out _));
        Assert.Equal("", name);
    }

    [Theory]
    [InlineData("Horse", "0", "Mochi", "unknown pet type")]
    [InlineData("Cat", "9", "Mochi", "no breed")]
    [InlineData("Cat", "0", "Mochi the very fluffy cat", "the limit is 20")]
    public void A_bad_pet_is_refused_with_the_reason(string type, string breed, string name, string reason)
    {
        Assert.False(CharacterSetup.TryPet(type, breed, name, Pets, out _, out _, out var error));
        Assert.Contains(reason, error);
    }
}
