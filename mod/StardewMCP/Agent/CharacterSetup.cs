using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace StardewMCP.Agent;

/// <summary>
/// Game-free rules behind the character-setup debug ops (<c>look_options</c>, <c>set_look</c>'s
/// <c>favoriteThing</c>, <c>set_pet</c>): the number the game's character creator shows for each value, and the
/// checks on a pet and a Favorite Thing. <see cref="DebugApi"/> reads the lists from the game and passes them in.
/// </summary>
public static class CharacterSetup
{
    /// <summary>The longest pet name or Favorite Thing accepted, the same limit as the name tool.</summary>
    public const int MaxText = 20;

    /// <summary>Skin values 0–23 (<c>Farmer.changeSkinColor</c> wraps at 24); the creator shows value + 1.</summary>
    public const int SkinCount = 24;

    /// <summary>Accessory values −1 (none) to 29 (<c>Farmer.changeAccessory</c>); the creator shows value + 2.</summary>
    public const int FirstAccessory = -1, LastAccessory = 29;

    /// <summary>One choice of a creator slot: <see cref="Number"/> is what the creator shows, <see cref="Value"/> is
    /// what <c>set_look</c> takes (an int for skin, hair and accessory, an item id string for shirt and pants).</summary>
    public sealed record Option(int Number, object Value);

    public static List<Option> Skin() => Enumerable.Range(0, SkinCount).Select(v => new Option(v + 1, v)).ToList();

    public static List<Option> Accessory() =>
        Enumerable.Range(FirstAccessory, LastAccessory - FirstAccessory + 1).Select(v => new Option(v + 2, v)).ToList();

    /// <summary>Hairstyles in <c>Farmer.GetAllHairstyleIndices()</c> order; the creator shows the position + 1.</summary>
    public static List<Option> Hair(IEnumerable<int> allHairstyleIndices) =>
        allHairstyleIndices.Select((hair, i) => new Option(i + 1, hair)).ToList();

    /// <summary>Shirts or pants the creator offers, in the creator's own order (the data's order); it shows the sprite
    /// index + 1, so numbers can skip and, with clothes from other textures, repeat.</summary>
    public static List<Option> Clothing(IEnumerable<(string Id, int SpriteIndex)> items) =>
        items.Select(x => new Option(x.SpriteIndex + 1, x.Id)).ToList();

    /// <summary>Numbers that more than one option of a slot shows; those can only be told apart by value.</summary>
    public static List<int> RepeatedNumbers(IEnumerable<Option> options) =>
        options.GroupBy(o => o.Number).Where(g => g.Count() > 1).Select(g => g.Key).OrderBy(n => n).ToList();

    /// <summary>The <c>look_options</c> reply: every slot's options, notes for the odd ones, and the pets the farm
    /// creator offers (type and breed id, no number: the creator shows a portrait).</summary>
    public static string LookOptionsJson(List<int> hair, List<(string Id, int SpriteIndex)> shirts,
        List<(string Id, int SpriteIndex)> pants, IEnumerable<(string Type, string Breed)> pets)
    {
        var slots = new Dictionary<string, List<Option>>
        {
            ["skin"] = Skin(),
            ["hair"] = Hair(hair),
            ["shirt"] = Clothing(shirts),
            ["pants"] = Clothing(pants),
            ["accessory"] = Accessory(),
        };
        var notes = new Dictionary<string, string> { ["accessory"] = "1 = none" };
        foreach (var (slot, options) in slots)
            if (RepeatedNumbers(options) is { Count: > 0 } repeated)
                notes[slot] = $"numbers {string.Join(", ", repeated)} are shown for more than one {slot}; choose those by value";
        return JsonSerializer.Serialize(new
        {
            slots = slots.ToDictionary(kv => kv.Key, kv => kv.Value.Select(o => new { number = o.Number, value = o.Value })),
            notes,
            pets = pets.Select(p => new { type = p.Type, breed = p.Breed }),
        });
    }

    /// <summary>One line of free text from a client: no line breaks, trimmed.</summary>
    public static string Clean(string s) => s.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();

    /// <summary>A farmer's name for <c>set_look</c>: cleaned, 1 to <see cref="MaxText"/> characters, and not the name of
    /// another farmer (<paramref name="others"/>, compared without case): seats and nicknames are matched by name.</summary>
    public static bool TryFarmerName(string raw, IEnumerable<string> others, out string name, out string error)
    {
        name = Clean(raw);
        var n = name;
        error = n.Length == 0 ? "name is empty"
            : n.Length > MaxText ? $"name \"{n}\" is {n.Length} characters; the limit is {MaxText}"
            : others.Any(o => string.Equals(o?.Trim(), n, StringComparison.OrdinalIgnoreCase)) ? $"another farmer is already called \"{n}\""
            : "";
        return error.Length == 0;
    }

    /// <summary>What <c>new_farm</c> creates: the host's name, the farm's name, the pet type, the starting cabins.</summary>
    public sealed record NewFarmSpec(string Name, string Farm, string Pet, int Cabins, bool Separate);

    /// <summary>Check a <c>new_farm</c> request: names cleaned, 1 to <see cref="MaxText"/> characters; pet Cat or Dog
    /// (any case, returned as the game spells it); 1 to 3 cabins, the most a split-screen farm uses.</summary>
    public static bool TryNewFarm(string name, string farm, string pet, int cabins, bool separate, out NewFarmSpec spec, out string error)
    {
        name = Clean(name);
        farm = Clean(farm);
        var type = pet.Trim().Equals("dog", StringComparison.OrdinalIgnoreCase) ? "Dog"
            : pet.Trim().Equals("cat", StringComparison.OrdinalIgnoreCase) ? "Cat" : "";
        spec = new NewFarmSpec(name, farm, type, cabins, separate);
        error = name.Length is 0 or > MaxText ? $"name must be 1-{MaxText} characters"
            : farm.Length is 0 or > MaxText ? $"farm must be 1-{MaxText} characters"
            : type.Length == 0 ? $"pet \"{pet}\" must be Cat or Dog"
            : cabins is < 1 or > 3 ? "cabins must be 1-3"
            : "";
        return error.Length == 0;
    }

    /// <summary>A Favorite Thing for <c>set_look</c>: cleaned, 1 to <see cref="MaxText"/> characters.</summary>
    public static bool TryFavoriteThing(string raw, out string favorite, out string error)
    {
        favorite = Clean(raw);
        error = favorite.Length == 0 ? "favoriteThing is empty"
            : favorite.Length > MaxText ? $"favoriteThing \"{favorite}\" is {favorite.Length} characters; the limit is {MaxText}"
            : "";
        return error.Length == 0;
    }

    /// <summary>
    /// Check a <c>set_pet</c> request against the game's pet data (<paramref name="breedsByType"/>: every pet type and
    /// its breed ids). The type matches without case and comes back as the game spells it; the name may be empty (the
    /// game's own naming then goes on as usual).
    /// </summary>
    public static bool TryPet(string type, string breed, string name, IReadOnlyDictionary<string, IReadOnlyList<string>> breedsByType,
        out string petType, out string petName, out string error)
    {
        petName = Clean(name);
        petType = breedsByType.Keys.FirstOrDefault(k => k.Equals(type.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";
        if (petType.Length == 0)
            error = $"unknown pet type \"{type}\" (one of {string.Join(", ", breedsByType.Keys)})";
        else if (!breedsByType[petType].Contains(breed.Trim()))
            error = $"{petType} has no breed \"{breed}\" (one of {string.Join(", ", breedsByType[petType])})";
        else if (petName.Length > MaxText)
            error = $"pet name \"{petName}\" is {petName.Length} characters; the limit is {MaxText}";
        else
            error = "";
        return error.Length == 0;
    }
}
