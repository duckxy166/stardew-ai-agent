using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StardewMCP.Agent;

/// <summary>
/// What a farmer really did on a farm day, read from the day's log (day_NNN.jsonl): one line per thing done, in order, and
/// the day added up. It is the one place that turns the log into that record: go_to_bed hands it over when it asks for the
/// journal (the diary is written from facts, not from memory), and the runner reads it from /api/day_record for its
/// prompts and the weekly digest. Before it lived in the runner, which the mod could not reach; the diary of Season 1
/// day 13 said ส้ม went to the egg festival.
///
/// Only results that succeeded count. Of the others' entries only what they did to this farmer is read (an item given to
/// it); their thoughts and the rest stay theirs. Tile coordinates are left out. Farmers are named, never by seat id.
/// Game-free so the unit tests compile it.
/// </summary>
public static class DayRecord
{
    public const int MaxLines = 60, SayChars = 120;

    private static readonly Regex Change = new(@"^.*Inventory change: (.+?)\s*$", RegexOptions.Multiline);
    private static readonly Regex ItemPlus = new(@"([^,+]+?) \+(\d+)(?=,|\s|\.|$)");

    // tool -> (what the line says, pattern whose groups are (count[, item[, how many it made]])); the same words in a row
    // become one line. A craft or a dish that makes several ("Crafted 3x Torch (15 items).") counts what it made.
    private static readonly Dictionary<string, (string words, Regex pattern)> Counted = new()
    {
        ["water_all"] = ("watered crops", new Regex(@"Watered (\d+) of")),
        ["till_area"] = ("tilled tiles", new Regex(@"Tilled (\d+) of")),
        ["clear_area"] = ("cleared tiles", new Regex(@"Cleared (\d+) tiles?")),
        ["plant"] = ("planted", new Regex(@"Planted (\d+) (.+?) on \d+ of")),
        ["ship"] = ("put in the shipping bin", new Regex(@"Shipped (\d+)x (.+?) \(worth")),
        ["sell"] = ("sold", new Regex(@"Sold (\d+)x (.+?) for \d+g")),
        ["buy"] = ("bought", new Regex(@"Bought (\d+)x (.+?) for \d+g")),
        ["craft"] = ("crafted", new Regex(@"Crafted (\d+)x (.+?)(?: \((\d+) items\))?\.(?:\s|$)")),
        ["cook"] = ("cooked", new Regex(@"Cooked (\d+)x (.+?)(?: \((\d+) dishes\))?\.(?:\s|$)")),
    };

    /// <summary>plant on given tiles says only how many ("Planted 3/4 tiles."): the seed is the one the action named.</summary>
    private static readonly Regex PlantedTiles = new(@"^Planted (\d+)/\d+ tiles\.");

    // tool -> (what the line says, pattern whose group is a name)
    private static readonly Dictionary<string, (string words, Regex pattern)> Named = new()
    {
        ["eat"] = ("ate", new Regex(@"^Ate (.+?):")),
        ["fight"] = ("defeated", new Regex(@"Defeated: (.+?)\.\s*$", RegexOptions.Multiline)),
        ["museum"] = ("gave the museum", new Regex(@"Donated to the Museum: (.+?)\.")),
        ["donate_bundle"] = ("donated", new Regex(@"Donated (.+?): \d+/\d+")),
        ["leave_mine"] = ("left", new Regex(@"Left (the mines from floor \d+|the Skull Cavern from [^;]+);")),
        ["rest"] = ("rested in bed", new Regex(@"Rested in bed (until \d+:\d\d)")),
        ["accept_quest"] = ("took the request", new Regex("Accepted \"(.+?)\"")),
        ["quests"] = ("collected", new Regex(@"Collected (\d+g for .+?)\. You now")),
        ["crack_geode"] = ("had geodes cracked", new Regex(@"Found: (.+?)\. ")),
    };

    private static readonly HashSet<string> Picked = new() { "harvest_all", "harvest", "interact", "use_tool" };
    private static readonly Regex Talked = new(@"^Talking to (.+?) \(");
    private static readonly Regex Gift = new(@"Gift: (.+?)(?: \(now you know this taste\))?\.(?:\s|$)");
    private static readonly Regex Casts = new(@"(\d+) cast\(s\), (\d+) fish");
    private static readonly Regex Handed = new(@"^(\d+) x (.+?)\s*$");

    private static readonly Dictionary<string, string> Kinds = new()
    {
        ["quest_completed"] = "finished the quest", ["quest_failed"] = "failed the quest", ["bundle_completed"] = "completed the bundle"
    };

    private const string Harvested = "harvested or picked up", OthersCrops = "harvested others' plants";
    private const string OthersPots = "took out of others' crab pots", TookAway = "took away";

    /// <summary>Words whose things are listed with their numbers ("24 Potato"); the rest are listed by name.</summary>
    private static readonly HashSet<string> WithCounts = new()
    {
        "planted", "put in the shipping bin", "sold", "bought", "crafted", "cooked", "got from the water", Harvested, OthersCrops, OthersPots, TookAway,
        "ate", "defeated", "gave", "got"
    };

    /// <summary>The order of the totals line.</summary>
    private static readonly string[] TotalsOrder =
    {
        "watered crops", "tilled tiles", "cleared tiles", "planted", Harvested, OthersCrops, "fished", "got from the water",
        "put in the shipping bin", "sold", "bought", "crafted", "cooked", "gave", "got"
    };

    /// <summary>Things counted in the order they first came, like a Python Counter.</summary>
    private sealed class Tally
    {
        public readonly List<string> Keys = new();
        public readonly Dictionary<string, int> N = new();

        public void Add(string key, int n)
        {
            if (!N.ContainsKey(key)) { Keys.Add(key); N[key] = 0; }
            N[key] += n;
        }

        public void Add(Tally other)
        {
            foreach (var k in other.Keys) Add(k, other.N[k]);
        }

        public int Sum => N.Values.Sum();
        public bool Empty => Keys.Count == 0;
    }

    /// <summary>One thing an entry says happened: the words, the things, and for a harvest whose plants were others' (item -> owner -> n).</summary>
    private sealed class Fact
    {
        public string Words = "";
        public Tally Things = new();
        public Dictionary<string, Tally> From = new();

        public static Fact Of(string words, string thing, int n = 1)
        {
            var f = new Fact { Words = words };
            f.Things.Add(thing, n);
            return f;
        }

        public void Add(Fact other)
        {
            Things.Add(other.Things);
            foreach (var (item, owners) in other.From)
            {
                if (!From.TryGetValue(item, out var t)) From[item] = t = new Tally();
                t.Add(owners);
            }
        }

        public Fact Copy()
        {
            var f = new Fact { Words = Words };
            f.Add(this);
            return f;
        }
    }

    private sealed record Entry(string Player, string Kind, string? Tool, string Text, bool? Ok, string Time, string Place, int? Money, JsonElement Args);

    // ------------------------------------------------------------------ reading the log

    private static List<Entry> Read(IEnumerable<string> jsonl)
    {
        var list = new List<Entry>();
        foreach (var raw in jsonl)
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                if (e.ValueKind != JsonValueKind.Object) continue;
                string Str(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                bool? ok = e.TryGetProperty("ok", out var okv) && okv.ValueKind is JsonValueKind.True or JsonValueKind.False ? okv.GetBoolean() : null;
                int? money = e.TryGetProperty("money", out var mv) && mv.ValueKind == JsonValueKind.Number && mv.TryGetInt32(out var m) ? m : null;
                var args = e.TryGetProperty("args", out var av) ? av.Clone() : default;
                var player = Str("player");
                list.Add(new Entry(player.Length > 0 ? player : "p1", Str("kind"), Str("tool") is { Length: > 0 } t ? t : null, Str("text"),
                                   ok, Str("gameTime"), Str("location"), money, args));
            }
            catch (JsonException)
            {
                // a line cut short by a crash: skip it
            }
        }
        return list;
    }

    private static string ArgStr(JsonElement args, string key) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static string ArgList(JsonElement args, string key) =>
        args.ValueKind == JsonValueKind.Object && args.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Array
            ? string.Join(", ", v.EnumerateArray().Select(x => x.ToString())) : "";

    /// <summary>What the last "Inventory change:" line of a result added (a fish result repeats each cast's in a last line).</summary>
    private static Tally Gained(string text)
    {
        var t = new Tally();
        var changes = Change.Matches(text);
        if (changes.Count == 0) return t;
        foreach (Match m in ItemPlus.Matches(changes[^1].Groups[1].Value))
            t.Add(m.Groups[1].Value.Trim(), int.Parse(m.Groups[2].Value));
        return t;
    }

    // ------------------------------------------------------------------ entries to facts

    /// <summary>
    /// The day's facts in log order, each with the entry it came from. Crops of another farmer taken during an action (the
    /// mod logs a "theft" for each) are told on the action's harvest line, or on their own line when the result names none.
    /// </summary>
    private static List<(Entry e, List<Fact> facts)> Facts(List<Entry> entries, string player, Func<string, string?> nameOf)
    {
        string Name(string seat) => seat.Length == 0 ? "someone" : nameOf(seat) ?? seat;
        var outList = new List<(Entry, List<Fact>)>();
        var actionItem = ""; // the item the farmer's last action named
        // a scene's own line tells what it was about: the one of its start is left out then
        var remembered = entries.Where(x => x.Player == player && x.Tool == "scene_memory").Select(x => ArgStr(x.Args, "eventId")).ToHashSet();
        var taken = new Dictionary<string, Tally>(); // crops of others taken since the action started: item -> owner -> n
        foreach (var e in entries)
        {
            if (e.Player != player)
            {
                // what of another farmer's day is this farmer's too: an item handed to it, and what it did at this farmer's chest
                if (e.Kind == "give" && ArgStr(e.Args, "to") == player && Handed.Match(e.Text) is { Success: true } h)
                    outList.Add((e, new List<Fact> { Fact.Of("got", $"{h.Groups[2].Value} from {Name(e.Player)}", int.Parse(h.Groups[1].Value)) }));
                else if (e.Kind == "chest" && ArgStr(e.Args, "owner") == player && ChestFacts(e, player, Name, Name(e.Player)) is { Count: > 0 } atMine)
                    outList.Add((e, atMine));
                continue;
            }
            if (e.Kind == "event" && e.Tool is "cutscene" or "heart_event_start" && remembered.Contains(ArgStr(e.Args, "eventId"))) continue;
            if (e.Kind == "action")
            {
                taken.Clear();
                actionItem = ArgStr(e.Args, "item");
                continue;
            }
            if (e.Kind == "theft" && ArgStr(e.Args, "what") == "crop")
            {
                var item = ArgStr(e.Args, "item");
                if (!taken.TryGetValue(item, out var owners)) taken[item] = owners = new Tally();
                owners.Add(Name(ArgStr(e.Args, "victim")), 1); // one entry per plant (a plant can give more than one item)
                continue;
            }
            if (e.Kind == "theft" && ArgStr(e.Args, "what") is TheftTally.CrabPot or TheftTally.Object)
            {
                // "2 x Mussel" out of another farmer's crab pot, or the pot itself: a line of its own, with whose it was
                var took = Handed.Match(ArgStr(e.Args, "item"));
                var thing = took.Success ? took.Groups[2].Value : ArgStr(e.Args, "item");
                var words = ArgStr(e.Args, "what") == TheftTally.Object ? TookAway : OthersPots;
                outList.Add((e, new List<Fact> { Fact.Of(words, $"{thing} ({Name(ArgStr(e.Args, "victim"))}'s)", took.Success ? int.Parse(took.Groups[1].Value) : 1) }));
                continue;
            }
            var facts = EntryFacts(e, player, Name, actionItem);
            if (e.Kind == "result")
            {
                if (taken.Count > 0)
                {
                    var harvest = facts.FirstOrDefault(f => f.Words == Harvested);
                    var leftover = new Fact { Words = OthersCrops };
                    foreach (var (item, owners) in taken)
                    {
                        if (harvest != null && harvest.Things.N.ContainsKey(item))
                            harvest.From[item] = owners;
                        else
                            foreach (var o in owners.Keys) leftover.Things.Add($"{item} ({o}'s)", owners.N[o]);
                    }
                    if (!leftover.Things.Empty) facts.Add(leftover);
                }
                taken.Clear();
            }
            if (facts.Count > 0) outList.Add((e, facts));
        }
        return outList;
    }

    /// <summary>What one entry of the farmer's own says happened. A name without a number counts as 1.</summary>
    /// <param name="actionItem">The "item" argument of the farmer's last action (plant on given tiles does not repeat it).</param>
    private static List<Fact> EntryFacts(Entry e, string player, Func<string, string> name, string actionItem = "")
    {
        var none = new List<Fact>();
        string text = e.Text, tool = e.Tool ?? "";
        if (Kinds.TryGetValue(e.Kind, out var kindWords))
            return new List<Fact> { Fact.Of(kindWords, text) };
        if (e.Kind == "event" && tool == "scene_memory")
            return new List<Fact> { Fact.Of("was in a story scene", text) };
        if (e.Kind == "event" && tool == "cutscene")
            return new List<Fact> { Fact.Of("was in a story scene", ArgList(e.Args, "villagers") is { Length: > 0 } with ? $"with {with}" : "alone") };
        if (e.Kind == "event" && tool == "heart_event_start")
            return new List<Fact> { Fact.Of("was in a story scene", $"with {ArgStr(e.Args, "villager")}") };
        if (e.Kind == "say")
        {
            var said = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return new List<Fact> { Fact.Of("said", $"\"{(said.Length > SayChars ? said[..SayChars] + "…" : said)}\"") };
        }
        if (e.Kind == "chest")
            return ChestFacts(e, player, name);
        // give is an instant tool: its result is not logged, its "give" entry ("6 x Potato", args.to) is
        if (e.Kind == "give" && Handed.Match(text) is { Success: true } gave)
            return new List<Fact> { Fact.Of("gave", $"{gave.Groups[2].Value} to {name(ArgStr(e.Args, "to"))}", int.Parse(gave.Groups[1].Value)) };
        if (e.Kind != "result" || e.Ok == false)
            return none;
        bool interrupted = text.StartsWith("Interrupted:", StringComparison.Ordinal);
        if (tool == "fish")
        {
            // an interrupted fish says how far it got ("So far: N cast(s), M fish" and its inventory change)
            var m = Casts.Match(text);
            if (!m.Success || m.Groups[1].Value == "0") return none;
            var facts = new List<Fact> { Fact.Of("fished", "casts", int.Parse(m.Groups[1].Value)) };
            var got = Gained(text);
            facts.Add(new Fact { Words = "got from the water", Things = got });
            return facts;
        }
        // a round of crab pots, finished or stopped: its catches are in the inventory change (bait only goes down)
        if (tool == "crab_pots")
            return Gained(text) is { Empty: false } caught ? new List<Fact> { new() { Words = "got from the water", Things = caught } } : none;
        // stopped before it finished: a pick still says what it put in the inventory (the action's progress line)
        if (interrupted && Picked.Contains(tool))
            return Gained(text) is { Empty: false } got ? new List<Fact> { new() { Words = Harvested, Things = got } } : none;
        if (interrupted)
            return Counted.ContainsKey(tool) ? new List<Fact> { Fact.Of("was interrupted, result unknown, during", tool) } : none;
        if (tool == "plant" && PlantedTiles.Match(text) is { Success: true } onTiles)
        {
            int planted = int.Parse(onTiles.Groups[1].Value);
            return planted > 0 ? new List<Fact> { Fact.Of("planted", actionItem.Length > 0 ? actionItem : "seeds", planted) } : none;
        }
        if (Counted.TryGetValue(tool, out var c))
        {
            var m = c.pattern.Match(text);
            if (!m.Success || int.Parse(m.Groups[1].Value) == 0) return none;
            int count = m.Groups.Count > 3 && m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : int.Parse(m.Groups[1].Value);
            return new List<Fact> { Fact.Of(c.words, m.Groups.Count > 2 ? m.Groups[2].Value : "", count) };
        }
        if (Named.TryGetValue(tool, out var n))
        {
            var m = n.pattern.Match(text);
            return m.Success ? new List<Fact> { Fact.Of(n.words, m.Groups[1].Value) } : none;
        }
        if (tool == "talk_to")
        {
            var facts = new List<Fact>();
            if (Talked.Match(text) is { Success: true } t) facts.Add(Fact.Of("talked with", t.Groups[1].Value));
            if (Gift.Match(text) is { Success: true } g) facts.Add(Fact.Of("gave a gift", g.Groups[1].Value));
            return facts;
        }
        if (Picked.Contains(tool) && Gained(text) is { Empty: false } picked)
            return new List<Fact> { new() { Words = Harvested, Things = picked } };
        return none;
    }

    /// <summary>"put in your chest: 30 Pumpkin" / "took from ฟ้า's chest: 5 Coal", from the chest ledger's entry.</summary>
    /// <param name="by">Another farmer who did it at this farmer's chest ("ส้ม took from your chest: 5 Coal"); null: the farmer itself.</param>
    private static List<Fact> ChestFacts(Entry e, string player, Func<string, string> name, string? by = null)
    {
        var facts = new List<Fact>();
        if (e.Args.ValueKind != JsonValueKind.Object || !e.Args.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
            return facts;
        var owner = ArgStr(e.Args, "owner");
        string whose = owner.Length == 0 ? "a chest" : owner == player ? "your chest" : $"{name(owner)}'s chest";
        foreach (var ch in changes.EnumerateArray())
        {
            var action = ArgStr(ch, "action");
            var item = ArgStr(ch, "item");
            int count = ch.TryGetProperty("count", out var cv) && cv.ValueKind == JsonValueKind.Number && cv.TryGetInt32(out var k) ? k : 0;
            if (item.Length == 0 || count <= 0 || action is not ("put" or "took")) continue;
            var words = (by != null ? by + " " : "") + (action == "put" ? $"put in {whose}" : $"took from {whose}");
            var f = facts.FirstOrDefault(x => x.Words == words);
            if (f == null) facts.Add(f = new Fact { Words = words });
            f.Things.Add(item, count);
        }
        return facts;
    }

    // ------------------------------------------------------------------ facts to text

    private static bool IsChest(string words) => words.EndsWith(" chest", StringComparison.Ordinal);

    private static string Things(Fact f)
    {
        var words = f.Words;
        if (words is "watered crops" or "tilled tiles" or "cleared tiles")
            return $"{words}: {f.Things.Sum}";
        if (words == "fished")
            return $"fished, {f.Things.N.GetValueOrDefault("casts")} casts";
        bool counts = WithCounts.Contains(words) || IsChest(words);
        var listed = string.Join(", ", f.Things.Keys.Select(k =>
        {
            var s = counts ? $"{f.Things.N[k]} {k}" : k;
            if (f.From.TryGetValue(k, out var owners) && !owners.Empty)
                s += " (" + string.Join(", ", owners.Keys.Select(o => $"{owners.N[o]} {(owners.N[o] == 1 ? "plant was" : "plants were")} {o}'s")) + ")";
            return s;
        }));
        return $"{words}: {(listed.Length > 0 ? listed : "nothing")}";
    }

    /// <summary>The day in order, one line per thing done; the same thing again at the same place joins the line before it.</summary>
    public static List<string> Lines(IEnumerable<string> jsonl, string player, Func<string, string?> nameOf) =>
        Lines(Facts(Read(jsonl), player, nameOf));

    private static List<string> Lines(List<(Entry e, List<Fact> facts)> all)
    {
        var blocks = new List<(string time, string place, List<Fact> facts)>();
        foreach (var (e, facts) in all)
        {
            if (blocks.Count > 0 && blocks[^1].place == e.Place && blocks[^1].facts.Select(f => f.Words).SequenceEqual(facts.Select(f => f.Words)))
            {
                for (int i = 0; i < facts.Count; i++) blocks[^1].facts[i].Add(facts[i]);
                continue;
            }
            blocks.Add((e.Time, e.Place, facts.Select(f => f.Copy()).ToList()));
        }
        return blocks.Select(b => $"- {b.time} {b.place}: " + string.Join("; ", b.facts.Select(Things))).ToList();
    }

    /// <summary>The day added up in one line, so nobody has to add (or guess) the numbers; "" when nothing was done.</summary>
    public static string Totals(IEnumerable<string> jsonl, string player, Func<string, string?> nameOf)
    {
        var entries = Read(jsonl);
        return Totals(entries, Facts(entries, player, nameOf), player);
    }

    private static string Totals(List<Entry> entries, List<(Entry e, List<Fact> facts)> all, string player)
    {
        var sums = new Dictionary<string, Fact>();
        var order = new List<string>();
        foreach (var (_, facts) in all)
            foreach (var f in facts)
            {
                if (!sums.TryGetValue(f.Words, out var s)) { sums[f.Words] = s = new Fact { Words = f.Words }; order.Add(f.Words); }
                s.Add(f);
            }
        var parts = TotalsOrder.Where(sums.ContainsKey).Select(w => Things(sums[w])).ToList();
        parts.AddRange(order.Where(IsChest).Select(w => Things(sums[w])));
        if (sums.TryGetValue("gave a gift", out var gift)) parts.Add(Things(gift));
        if (sums.TryGetValue("talked with", out var talked)) parts.Add("talked with: " + string.Join(", ", talked.Things.Keys));
        if (parts.Count == 0) return "";
        // results only: an event's entry can carry another farmer's wallet
        var money = entries.Where(e => e.Player == player && e.Kind == "result" && e.Money.HasValue).Select(e => e.Money!.Value).ToList();
        if (money.Count > 0) parts.Add($"money: {money[0]}g -> {money[^1]}g");
        return "In all: " + string.Join("; ", parts);
    }

    /// <summary>The day's lines (the newest <see cref="MaxLines"/>) and its totals; "" when the log has nothing for this farmer.</summary>
    public static string Record(IEnumerable<string> jsonl, string player, Func<string, string?> nameOf)
    {
        var entries = Read(jsonl);
        var all = Facts(entries, player, nameOf);
        var found = Lines(all);
        if (found.Count == 0) return "";
        int left = found.Count - MaxLines;
        if (left > 0)
            found = new[] { $"(the first {left} lines are left out; the totals below count them)" }.Concat(found.Skip(left)).ToList();
        var total = Totals(entries, all, player);
        if (total.Length > 0) found.Add(total);
        return string.Join("\n", found);
    }
}
