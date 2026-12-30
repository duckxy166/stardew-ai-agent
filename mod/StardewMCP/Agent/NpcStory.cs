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

/// <summary>
/// Story moments of one seat (#9): villager heart events that play out instead of being skipped, and the
/// friendship milestones the director and story log care about. One per <see cref="AgentRuntime"/>.
///
/// Heart events are opt-in (config PlayHeartEvents, default off). When on, an event counts as a heart event if its
/// key in Data/Events/&lt;map&gt; has a friendship precondition ("f Abigail 750"). Such an event runs with its seat
/// counted as acting (so the world keeps moving), its dialogue lines go to the log, lines are advanced after a short
/// pause, and the event stops at every question so the AI answers with respond().
///
/// The scene of a hatched egg (<see cref="EventRules.IsHatching"/>) always plays, on any seat and without the option: the game
/// adds the animal in its naming box, which the AI answers with name(text) (<see cref="Naming"/> has the fallbacks). Every other
/// event is skipped (<see cref="Skip"/>).
///
/// Either way the farmer was there, so its AI is told the story: the lines it heard when the event played, or the whole scene
/// read from its script (<see cref="CutsceneText"/>) when it was skipped. They ride on the seat's next result ("Events:").
/// </summary>
public class StoryWatcher
{
    private const int LineTicks = 150;               // a line stays up this long (2.5 s) before it is advanced
    private const int MaxPlayTicks = 60 * 60 * 5;    // a heart event that runs longer than 5 minutes is skipped
    private static readonly int[] Milestones = { 2, 4, 6, 8, 10 };

    private object? _event;
    private string _eventId = "", _npc = "";
    private int _hearts, _playTicks, _lineTicks, _questionTicks;
    private DialogueBox? _box;
    private string _lastLine = "";
    private bool _questionLogged;
    private bool _hatching;
    private string[] _script = Array.Empty<string>(); // as the event began: the game rewrites the commands while it plays
    private string _place = "";
    private readonly List<string> _heard = new();      // what a playing event said and showed that the AI has not been told yet
    private bool _toldSome;
    private CutsceneSights? _sights;
    private string[]? _commands;                       // the playing script, and how far into it was looked at
    private int _lookedTo;

    private readonly Dictionary<string, (int Points, string Status)> _seen = new();
    private string _seenKey = "";
    private int _scanTicks;

    /// <summary>A heart event or a hatching is up and this watcher is handling it.</summary>
    public volatile bool Active;

    /// <summary>A story scene holds the farmer: no action but respond makes sense. A hatching doesn't (bedtime names the animal).</summary>
    public bool Holds => Active && !_hatching;

    /// <summary>Play the next heart event whatever PlayHeartEvents says (debug op play_event, for the smoke test).</summary>
    public bool PlayNext { get; set; }

    /// <summary>The event is running by itself: the seat counts as acting. False while a question or a naming box waits for the AI.</summary>
    public volatile bool Playing;

    /// <summary>A skipped event fades out: the seat counts as acting, or the world would freeze on the AI's next thought with
    /// the event still up, and it would read that it is in the scene it was just told.</summary>
    public volatile bool Closing;
    private const int MaxCloseTicks = 60 * 10; // an event that never ends must not keep time running
    private int _closeTicks;

    // ------------------------------------------------------------------ events

    /// <summary>
    /// Called every tick a non-festival event is up. Returns true when it is an event this watcher plays,
    /// so <see cref="AgentRuntime"/> leaves it alone instead of skipping it.
    /// </summary>
    public bool OnEvent(AgentRuntime rt)
    {
        var ev = Game1.CurrentEvent;
        if (!ReferenceEquals(ev, _event))
        {
            End(rt, "ended");
            Begin(rt, ev);
        }
        if (Closing && ++_closeTicks > MaxCloseTicks) Closing = false;
        if (!Active) return false;
        Step(rt);
        return true;
    }

    /// <summary>Called every tick no event is up.</summary>
    public void OnNoEvent(AgentRuntime rt)
    {
        End(rt, "ended");
        _event = null;
        Closing = false;
    }

    private void Begin(AgentRuntime rt, Event? ev)
    {
        _event = ev;
        Closing = false;
        _box = null;
        _lastLine = "";
        _playTicks = _lineTicks = _questionTicks = 0;
        _questionLogged = false;
        _npc = "";
        _script = ev?.eventCommands?.ToArray() ?? Array.Empty<string>();
        _place = Game1.currentLocation?.Name ?? "";
        _heard.Clear();
        _toldSome = false;
        _sights = null;
        _hatching = EventRules.IsHatching(ev?.eventCommands);
        if (_hatching)
        {
            _eventId = $"{ev!.id}";
            Active = true;
            Playing = true;
            rt.Log.Add("system", text: "An egg hatched: playing the scene until the animal has its name");
            return;
        }

        var seat = Players.Current;
        bool play = rt.Config.PlayHeartEvents || PlayNext;
        PlayNext = false;
        if (ev == null || !play || seat.Role != SeatRole.Ai || !seat.Connected)
            return;
        _eventId = $"{ev.id}";
        var (npc, hearts) = NpcStory.HeartEvent(rt.Helper, Game1.currentLocation, _eventId);
        if (npc == null || EventRules.NeedsPlayer(_script)) return;

        _npc = npc;
        _commands = ev.eventCommands;
        _lookedTo = 0;
        _sights = new CutsceneSights(NpcStory.Voice(ev));
        if (_script.Length > 2) _sights.Setup(_script[2]);
        _hearts = hearts;
        Active = true;
        Playing = true;
        rt.Log.Add("system", text: $"Playing heart event {_eventId} ({_npc}, {_hearts} hearts) instead of skipping it");
        NpcStory.Emit(rt.Log, "heart_event_start", $"{Game1.player.Name} is watching a {_npc} heart event",
            new { eventId = _eventId, villager = _npc, hearts = _hearts });
    }

    private void End(AgentRuntime rt, string how)
    {
        if (!Active) return;
        Active = false;
        Playing = false;
        if (_hatching) return;
        if (CutsceneGists.Of(_eventId) is { } gist) _heard.Add(gist);
        TellHeard(rt);
        NpcStory.Emit(rt.Log, "heart_event_end", $"The {_npc} heart event {how}",
            new { eventId = _eventId, villager = _npc, hearts = _hearts, how });
    }

    /// <summary>
    /// Skip the event that is up and tell its AI what happened in it. The scene's text is read before the skip, while its
    /// actors are still there; a script that can't be read never keeps the event from being skipped.
    /// </summary>
    public void Skip(AgentRuntime rt)
    {
        var ev = Game1.CurrentEvent;
        var told = "";
        var people = new List<string>();
        try
        {
            var voice = NpcStory.Voice(ev);
            people = CutsceneText.People(_script, voice);
            var lines = CutsceneText.Lines(_script, _place, voice);
            if (CutsceneGists.Of($"{ev.id}") is { } gist) lines.Add(gist);
            told = CutsceneText.Told(_place, people, lines);
        }
        catch (Exception ex)
        {
            rt.Log.Add("system", text: $"Couldn't read the story of cutscene {ev.id}: {ex.Message}");
        }
        rt.Log.Add("system", text: $"Skipping cutscene ({ev.id})");
        ev.skipEvent();
        Closing = true;
        _closeTicks = 0;
        if (told.Length == 0 || Players.Current.Role != SeatRole.Ai) return; // the camera seat has nobody to tell
        rt.Log.Add("story", text: told, args: new { eventId = $"{ev.id}", skipped = true });
        NpcStory.Emit(rt.Log, "cutscene", $"{Game1.player.Name} lived through a scene{(people.Count > 0 ? " with " + string.Join(", ", people) : "")}",
            new { eventId = $"{ev.id}", villagers = people, skipped = true });
        Tell(rt, people.Count > 0 ? string.Join(", ", people) : null, told);
    }

    /// <summary>Hand the AI the lines of the playing event it has not been told yet.</summary>
    private void TellHeard(AgentRuntime rt)
    {
        if (_heard.Count == 0) return;
        var who = NPC.GetDisplayName(_npc);
        Tell(rt, who, _toldSome ? CutsceneText.ToldMore(_heard) : CutsceneText.Told(_place, new[] { who }, _heard));
        _toldSome = true;
        _heard.Clear();
    }

    /// <summary>Note what the commands the game got past since the last tick showed (the words come from the boxes).</summary>
    private void Look(Event ev)
    {
        if (_sights == null || ev.eventCommands == null) return;
        if (!ReferenceEquals(ev.eventCommands, _commands))
        {
            // a fork starts another script from the top; an inserted command only makes a longer copy of this one
            if (ev.CurrentCommand < _lookedTo) _lookedTo = 0;
            _commands = ev.eventCommands;
        }
        for (; _lookedTo < ev.CurrentCommand && _lookedTo < _commands!.Length; _lookedTo++)
            if (_sights.See(_commands[_lookedTo]) is { } seen) CutsceneText.AddSight(_heard, seen);
    }

    /// <summary>What the AI reads while a scene is up (footer, status), so it knows that this is one and what to do.</summary>
    public string Notice() =>
        _hatching && Active ? "An egg is hatching in front of you: respond watches on until the animal needs its name."
        : Active ? $"A story scene (cutscene) with {NPC.GetDisplayName(_npc)} is playing in front of you. You are in it and can't walk away: respond watches on until it asks you something or ends."
        : Closing ? "The story scene (cutscene) in front of you is over and fades out: you can go on."
        : "A story scene (cutscene) is taking place in front of you. What was said and shown in it comes with your next result.";

    private static void Tell(AgentRuntime rt, string? who, string told)
    {
        if (Players.ById(rt.Log.Player) is { } seat)
            Perception.Notify(seat, "story", who == null ? "a scene took place in front of you" : $"a scene with {who} took place in front of you", told);
    }

    private void Step(AgentRuntime rt)
    {
        if (Game1.activeClickableMenu is NamingMenu)
        {
            // The AI's choice, like a question; how long it may take is up to Naming, not to the limit below.
            Playing = false;
            return;
        }

        if (Game1.CurrentEvent is { } now) Look(now);
        bool frozen = WorldClock.WorldPaused;
        if (!frozen && ++_playTicks > MaxPlayTicks)
        {
            rt.Log.Add("system", text: $"{(_hatching ? "Hatching scene" : "Heart event")} {_eventId} ran for more than 5 minutes: skipping it");
            if (!_hatching && Game1.CurrentEvent is { } late)
            {
                // the rest of the story, from where it stuck
                try { _heard.AddRange(CutsceneText.Lines(late.eventCommands.Skip(late.CurrentCommand).ToArray(), _place, NpcStory.Voice(late))); }
                catch (Exception ex) { rt.Log.Add("system", text: $"Couldn't read the rest of cutscene {_eventId}: {ex.Message}"); }
            }
            Game1.CurrentEvent?.skipEvent();
            End(rt, "was skipped (too long)");
            return;
        }

        if (Game1.activeClickableMenu is not DialogueBox box)
        {
            // Cutscene action without a dialogue box: let it run.
            _box = null;
            _lastLine = "";
            _lineTicks = _questionTicks = 0;
            _questionLogged = false;
            Playing = true;
            return;
        }

        var line = (box.getCurrentString() ?? "").Replace("\n", " ").Replace("^", " ").Trim();
        if (!ReferenceEquals(box, _box) || line != _lastLine)
        {
            _box = box;
            _lastLine = line;
            _lineTicks = _questionTicks = 0;
            _questionLogged = false;
            var speaker = box.characterDialogue?.speaker?.displayName;
            var spoken = speaker == null ? line : $"{speaker}: {line}";
            if (line.Length > 0) rt.Log.Add("story", text: spoken, args: new { eventId = _eventId, villager = _npc }); // a box that closes is empty
            if (line.Length > 0 && !_hatching)
                _heard.Add(CutsceneSights.Face(box.characterDialogue?.CurrentEmotion) is { } face ? $"{spoken} ({face})" : spoken);
        }

        if (box.isQuestion && box.responses?.Length > 0)
        {
            // A choice in somebody's story: the AI answers with respond(option). The seat is not acting, so the
            // world freezes while it thinks, like at any other decision.
            Playing = false;
            if (!_questionLogged)
            {
                _questionLogged = true;
                TellHeard(rt); // what led to the question, before it is answered
                var options = string.Join(" | ", box.responses.Select((r, i) => $"{i}) {r.responseText}"));
                rt.Log.Add("story", text: $"Question: {options}", args: new { eventId = _eventId, villager = _npc });
            }
            int limit = rt.Config.ThinkTimeoutSeconds;
            if (limit > 0 && ++_questionTicks > limit * 60 + 300)
            {
                // The AI never answered (stuck or crashed): take the first option so the event can end.
                rt.Log.Add("system", text: $"No answer to the story question in {limit}s: choosing option 0");
                _questionTicks = 0;
                box.selectedResponse = 0;
                box.receiveLeftClick(0, 0);
            }
            return;
        }

        Playing = true;
        if (!frozen && !box.transitioning && ++_lineTicks > LineTicks)
        {
            _lineTicks = 0;
            box.receiveLeftClick(0, 0);
        }
    }

    /// <summary>
    /// respond() while an event plays and asks nothing: watch it until its next question or naming box, or its end (at most
    /// two minutes a call), instead of failing with "No dialogue is open" or clicking through it line by line. What was said
    /// meanwhile comes with the result.
    /// </summary>
    public IEnumerator WaitForNext(AgentRuntime rt, CallContext c)
    {
        for (int i = 0; i < 60 * 120 && Active; i++)
        {
            if (Game1.activeClickableMenu is DialogueBox { isQuestion: true } or NamingMenu) break;
            yield return null;
        }
        TellHeard(rt);
        c.Result = Game1.activeClickableMenu is NamingMenu ? "A naming box is open: answer it with name(text)."
            : !Active ? "The scene is over."
            : Game1.activeClickableMenu is DialogueBox { isQuestion: true } ? "The scene waits for your answer: respond(option)."
            : "The scene goes on: call respond again to keep watching.";
    }

    // ------------------------------------------------------------------ milestones

    /// <summary>Called every tick of the seat's screen; looks at the friendships once a second.</summary>
    public void Tick(AgentRuntime rt)
    {
        if (!Context.IsWorldReady || ++_scanTicks % 60 != 0 || Players.Current.Role != SeatRole.Ai)
            return;
        var p = Game1.player;
        var key = $"{SaveFolder.Name}|{p.UniqueMultiplayerID}";
        bool baseline = key != _seenKey;   // first look at this save or farmer: remember, report nothing
        if (baseline)
        {
            _seen.Clear();
            _seenKey = key;
        }
        foreach (var kv in p.friendshipData.Pairs)
        {
            int points = kv.Value.Points;
            var status = kv.Value.Status.ToString();
            if (!baseline && _seen.TryGetValue(kv.Key, out var old))
                Compare(rt, p, kv.Key, old.Points, old.Status, points, status);
            _seen[kv.Key] = (points, status);
        }
    }

    private static void Compare(AgentRuntime rt, Farmer p, string villager, int oldPoints, string oldStatus, int points, string status)
    {
        foreach (int m in Milestones)
            if (oldPoints / NpcInfo.PointsPerHeart < m && points / NpcInfo.PointsPerHeart >= m)
                NpcStory.Emit(rt.Log, "friendship_milestone", $"{p.Name} reached {m} hearts with {villager}", new { villager, hearts = m });
        if (status == oldStatus) return;
        switch (status)
        {
            case "Dating":
                NpcStory.Emit(rt.Log, "dating_started", $"{p.Name} is now dating {villager}", new { villager });
                break;
            case "Engaged":
                NpcStory.Emit(rt.Log, "proposal", $"{p.Name} got engaged to {villager}", new { villager });
                break;
            case "Married":
                NpcStory.Emit(rt.Log, "wedding", $"{p.Name} married {villager}", new { villager });
                break;
        }
    }
}

/// <summary>Story events for the director and story log, heart-event lookup and the relationship report for the runner.</summary>
public static class NpcStory
{
    /// <summary>
    /// If event <paramref name="id"/> in the map's Data/Events asset has a friendship precondition ("f NPC points"),
    /// the villager and the hearts it needs; otherwise (null, 0). Best effort: any failure means "not a heart event".
    /// </summary>
    internal static (string? Npc, int Hearts) HeartEvent(IModHelper helper, GameLocation? loc, string id)
    {
        if (loc == null || id.Length == 0) return (null, 0);
        try
        {
            var events = helper.GameContent.Load<Dictionary<string, string>>($"Data/Events/{loc.Name}");
            foreach (var key in events.Keys)
            {
                var parts = key.Split('/');
                if (parts[0].Trim() != id) continue;
                foreach (var pre in parts.Skip(1))
                {
                    var t = pre.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (t.Length >= 3 && t[0] == "f" && int.TryParse(t[2], out var points))
                        return (t[1], points / NpcInfo.PointsPerHeart);
                }
            }
        }
        catch (Exception)
        {
            // No events asset for this map, or an unexpected format: treat as an ordinary cutscene.
        }
        return (null, 0);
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
