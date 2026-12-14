using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace StardewMCP.Agent;

/// <summary>One change to a chest, as written to chests.jsonl. <paramref name="Save"/> is the save folder it happened in; lines from
/// before 0.7.1 have none.</summary>
public sealed record ChestChange(int Day, string Time, string Seat, string Farmer, string? Owner, string Action, string Item, int Count,
    string Location, int X, int Y, string? Save = null);

/// <summary>
/// The chest changes of one save: the recent ones, and who used each chest first. The log folder is shared by every farm
/// unless <c>LogDir</c> says otherwise, so a chest on one farm used to take its owner, and its history, from a chest at the same
/// spot on another. Game-free (unit tests); <see cref="ChestLedger"/> owns the one for the loaded save.
/// </summary>
public sealed class ChestHistory
{
    public const int KeepChanges = 300;

    private readonly List<ChestChange> _recent = new();
    private readonly Dictionary<(string Location, int X, int Y), string> _firstUser = new();

    public IReadOnlyList<ChestChange> Recent => _recent;

    /// <param name="lines">chests.jsonl. A line that cannot be read (cut off by a crash) is skipped, the others count.</param>
    /// <param name="save">The loaded save; other saves' lines are left out.</param>
    /// <param name="unmarkedAreOurs">Lines without a save belong to this save too (see <see cref="OnlySaveIn"/>).</param>
    public static ChestHistory Read(IEnumerable<string> lines, string save, bool unmarkedAreOurs, JsonSerializerOptions json)
    {
        var history = new ChestHistory();
        history.Add(lines.Select(l => Parse(l, json)).OfType<ChestChange>()
            .Where(c => c.Save == save || (string.IsNullOrEmpty(c.Save) && unmarkedAreOurs)));
        return history;
    }

    public void Add(IEnumerable<ChestChange> changes)
    {
        foreach (var c in changes)
        {
            _firstUser.TryAdd((c.Location, c.X, c.Y), c.Seat);
            _recent.Add(c);
        }
        if (_recent.Count > KeepChanges) _recent.RemoveRange(0, _recent.Count - KeepChanges);
    }

    /// <summary>The seat that first put into or took from the chest at that spot, or null.</summary>
    public string? FirstUserOf(string location, int x, int y) => _firstUser.TryGetValue((location, x, y), out var seat) ? seat : null;

    /// <summary>
    /// True when <paramref name="journals"/> (journals.txt, "save|seat|day" lines) knows this save and no other: the folder
    /// has only ever held this farm, so its older lines without a save are this farm's.
    /// </summary>
    public static bool OnlySaveIn(IEnumerable<string> journals, string save)
    {
        var saves = journals.Where(l => l.Contains('|')).Select(l => l.Split('|')[0]).Distinct().ToList();
        return saves.Count == 1 && saves[0] == save;
    }

    private static ChestChange? Parse(string line, JsonSerializerOptions json)
    {
        try { return JsonSerializer.Deserialize<ChestChange>(line, json) is { Location: not null, Seat: not null } c ? c : null; }
        catch (JsonException) { return null; }
    }
}
