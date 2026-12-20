using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewMCP.Agent;

/// <summary>What one seat told another it lost: <paramref name="Short"/> for an interrupted action, <paramref name="Detail"/> for "Events:".</summary>
public sealed record TheftNotice(string Owner, string Short, string Detail);

/// <summary>
/// What one farmer's running call took from others, added up until the call ends. One harvest_all takes a whole bed, plant by
/// plant; told plant by plant nobody knew the number: the harvester read "Potato +16" for its own and another's together, and
/// the owner "took Potato from your crop" without a total (Season 1 day 11: 9 of ฟ้า's plants, ส้ม gave them back to เขียว and
/// ฟ้า believed it was one). Game-free (unit tests); each seat's <see cref="AgentRuntime"/> owns one.
/// </summary>
public sealed class TheftTally
{
    private const int MaxTiles = 4;

    /// <summary>What something was taken from: a plant (counted per plant), a chest, a crab pot (its catch), or the thing
    /// itself was taken away (a crab pot pulled out of the water).</summary>
    public const string Crop = "crop", Chest = "chest", CrabPot = "crab pot", Object = "object";

    private sealed record Taken(string Owner, string Thing, string Item, int Count, string Location, int X, int Y)
    {
        public bool Crop => Thing == TheftTally.Crop;
    }

    private readonly List<Taken> _taken = new();

    public bool Empty => _taken.Count == 0;

    /// <param name="crop">A plant (counted per plant); false = items out of a chest.</param>
    public void Add(string owner, bool crop, string item, int count, string location, int x, int y) =>
        Add(owner, crop ? "crop" : "chest", item, count, location, x, y);

    /// <param name="thing">One of <see cref="Crop"/>, <see cref="Chest"/>, <see cref="CrabPot"/>, <see cref="Object"/>.</param>
    public void Add(string owner, string thing, string item, int count, string location, int x, int y) =>
        _taken.Add(new Taken(owner, thing, item, count, location, x, y));

    public void Clear() => _taken.Clear();

    /// <summary>For the farmer who harvested: "6 of the plants you harvested were ฟ้า's (6 Potato)." per owner; "" when none.
    /// Chests are left out: the chest tool says whose chest it is. A crab pot's catch, and a pot taken away, are told too.</summary>
    public string ForTaker(Func<string, string> name) =>
        string.Join(" ", _taken.Where(t => t.Crop).GroupBy(t => t.Owner)
            .Select(g => $"{g.Count()} of the plants you harvested {(g.Count() == 1 ? "was" : "were")} {name(g.Key)}'s ({Plants(g)}).")
            // a catch or a pot taken with interact has no other line that says whose it was
            .Concat(_taken.Where(t => t.Thing == CrabPot).GroupBy(t => t.Owner)
                .Select(g => $"You took {Items(g)} out of {name(g.Key)}'s crab pot{(g.Select(t => (t.X, t.Y)).Distinct().Count() == 1 ? "" : "s")}."))
            .Concat(_taken.Where(t => t.Thing == Object).GroupBy(t => t.Owner)
                .Select(g => $"You took away {name(g.Key)}'s {Items(g)}.")));

    /// <summary>One notice per owner and place, with the total.</summary>
    public List<TheftNotice> ForOwners(string taker, string time) =>
        _taken.GroupBy(t => (t.Owner, t.Thing, t.Location)).Select(g =>
        {
            int n = g.Sum(t => t.Count);
            var what = g.Key.Thing == Crop ? $"{taker} harvested {n} of your plants ({Plants(g)})"
                : g.Key.Thing == Object ? $"{taker} took away your {Items(g)}"
                : $"{taker} took {Items(g)} from your {g.Key.Thing}";
            return new TheftNotice(g.Key.Owner, what, $"[{time}] {what} at {Tiles(g)} on {g.Key.Location}.");
        }).ToList();

    /// <summary>"Potato", or "5 Potato, 1 Parsnip" for several kinds. One kind gets no number: a plant can give more than one potato.</summary>
    private static string Plants(IEnumerable<Taken> taken) =>
        taken.Select(t => t.Item).Distinct().Count() == 1 ? taken.First().Item : Items(taken);

    private static string Items(IEnumerable<Taken> taken) =>
        string.Join(", ", taken.GroupBy(t => t.Item).Select(g => $"{g.Sum(t => t.Count)} {g.Key}"));

    private static string Tiles(IEnumerable<Taken> taken)
    {
        var tiles = taken.Select(t => (t.X, t.Y)).Distinct().ToList();
        return string.Join(" ", tiles.Take(MaxTiles).Select(t => $"({t.X},{t.Y})")) + (tiles.Count > MaxTiles ? $" (+{tiles.Count - MaxTiles} more)" : "");
    }
}
