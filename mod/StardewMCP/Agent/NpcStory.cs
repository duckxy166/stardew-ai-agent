using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.TokenizableStrings;

namespace StardewMCP.Agent;

/// <summary>Story events for the director and story log, heart-event lookup and the relationship report for the runner.</summary>
public static class NpcStory
{
    /// <summary>
    /// What the map's Data/Events asset says of event <paramref name="id"/> (<see cref="EventRules.Scene"/>): one of its scenes or
    /// not, and for a heart event the villager and the hearts it needs. Best effort: any failure means "not one of its scenes".
    /// </summary>
    internal static (bool Known, string? Npc, int Hearts) Scene(GameLocation? loc, string id)
    {
        if (loc == null || id.Length == 0) return (false, null, 0);
        try
        {
            // the game's own lookup: a cabin has the farmhouse's scenes, the new trailer the old one's too
            if (!loc.TryGetLocationEvents(out _, out var events)) return (false, null, 0);
            var (known, npc, points) = EventRules.Scene(events.Keys, id);
            return (known, npc, points / NpcInfo.PointsPerHeart);
        }
        catch (Exception)
        {
            return (false, null, 0); // no events asset for this map
        }
    }

    /// <summary>What <see cref="CutsceneText"/> asks of the game while it reads the script of <paramref name="ev"/>. This seat's screen only.</summary>
    internal static CutsceneVoice Voice(Event ev)
    {
        var me = Game1.player;
        // The game's own name and gender rules hang on a Dialogue, whoever says it
        var filler = new Dialogue(null, null, "...");
        return new CutsceneVoice(
            NameOf: id => ev.getActorByName(id)?.displayName is { Length: > 0 } shown ? shown : NPC.GetDisplayName(id),
            Translate: text => TokenParser.ParseText(Game1.content.IsValidTranslationKey(text) ? Game1.content.LoadString(text) : text) ?? "",
            Fill: text => filler.ReplacePlayerEnteredStrings(filler.checkForSpecialCharacters(Dialogue.applyGenderSwitch(me.Gender, text))),
            Script: (map, key) =>
            {
                if (Game1.currentLocation is { } here && here.Name == map && here.TryGetLocationEvents(out _, out var own) && own.TryGetValue(key, out var mine))
                    return Event.ParseCommands(mine, me);
                var asset = $"Data\\Events\\{map}";
                return Game1.content.DoesAssetExist<Dictionary<string, string>>(asset) &&
                       Game1.content.Load<Dictionary<string, string>>(asset).TryGetValue(key, out var script)
                    ? Event.ParseCommands(script, me) : null;
            },
            Chosen: id => me.mailReceived.Contains(id) || me.dialogueQuestionsAnswered.Contains(id),
            ItemName: id => ItemRegistry.GetData(id)?.DisplayName ?? "");
    }

    /// <summary>
    /// A story event for the director and story log. Until /api/events (#42) exists it is a log entry:
    /// kind "event", tool = the event type (cutscene, heart_event_start, heart_event_end, gift, birthday, friendship_milestone,
    /// bouquet_given, dating_started, proposal, wedding), args = its data.
    /// </summary>
    internal static void Emit(PlayerLog log, string type, string text, object? data = null) =>
        log.Add("event", tool: type, text: text, args: data);

    /// <summary>One farmer's friendships as the runner writes them into relationships.md. Game thread only.</summary>
    internal static object Report(Farmer who, string seat)
    {
        var book = NpcKnowledge.Book(who);
        var villagers = NpcInfo.Social()
            .OrderBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(n =>
            {
                var v = NpcInfo.Of(who, n);
                var tastes = new Dictionary<string, List<string>>();
                if (book.Tastes.TryGetValue(n.Name, out var known))
                    foreach (var word in new[] { "loved", "liked", "neutral", "disliked", "hated" })
                    {
                        var names = known.Where(kv => NpcInfo.TasteWord(kv.Value) == word).Select(kv => NpcInfo.ItemName(kv.Key)).OrderBy(x => x).ToList();
                        if (names.Count > 0) tastes[word] = names;
                    }
                object? last = null;
                if (book.LastGift.TryGetValue(n.Name, out var g))
                    last = new { day = g.Day, item = NpcInfo.ItemName(g.ItemId), reaction = NpcInfo.TasteWord(g.Taste), points = g.Points };
                return new
                {
                    name = v.Name,
                    displayName = v.DisplayName,
                    location = v.Location,
                    x = v.X,
                    y = v.Y,
                    met = v.Met,
                    hearts = v.Hearts,
                    points = v.Points,
                    talkedToday = v.TalkedToToday,
                    giftsToday = v.GiftsToday,
                    giftsThisWeek = v.GiftsThisWeek,
                    status = v.Status,
                    birthday = new { season = v.BirthdaySeason, day = v.BirthdayDay },
                    tastes,
                    lastGift = last
                };
            })
            .ToList();
        return new
        {
            player = seat,
            name = who.Name,
            day = AgentLog.FarmDay,
            season = Game1.currentSeason,
            dayOfMonth = Game1.dayOfMonth,
            year = Game1.year,
            knownTastes = NpcKnowledge.Count(who),
            villagers
        };
    }

    /// <summary>
    /// GET /api/relationships: asks every AI seat (on its own game thread, in its observation lane) for its farmer's
    /// friendships. Seats that do not answer within 5 seconds are left out.
    /// </summary>
    public static async Task<object> ReportAsync()
    {
        var op = AgentTools.RelationshipsOp();
        var pending = Players.Slots
            .Where(s => s.Role == SeatRole.Ai && s.Active)
            .Select(s => s.Runtime.Enqueue(op, default, CallSource.Runner))
            .ToList();
        if (pending.Count > 0)
            await Task.WhenAny(Task.WhenAll(pending), Task.Delay(5000));

        var players = new List<JsonElement>();
        foreach (var task in pending)
        {
            if (!task.IsCompletedSuccessfully || !task.Result.ok) continue;
            using var doc = JsonDocument.Parse(task.Result.text);
            players.Add(doc.RootElement.Clone());
        }
        return new { ready = players.Count > 0, players };
    }
}
