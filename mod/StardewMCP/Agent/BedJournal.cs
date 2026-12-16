using System;
using System.Collections.Generic;

namespace StardewMCP.Agent;

/// <summary>
/// go_to_bed's journal rule (user 2026-12-16): every go_to_bed needs a journal written after the farmer's last action of the
/// day. It used to need only that today had a journal at all, so a diary written at 7:30 or 6:00 stayed the day's diary after
/// 50 more minutes of play (Season 1). Changing its mind and not going to bed needs nothing; woken in bed and lying down again
/// needs nothing either (talking is not an action); getting up and doing something does need a new journal, which replaces
/// the day's diary and lessons.
/// Game-free so the unit tests compile it; each seat's <see cref="AgentRuntime"/> owns one.
/// </summary>
public sealed class BedJournal
{
    /// <summary>Actions that are not something the farmer did: going to bed itself, and answering what the game put up.</summary>
    private static readonly HashSet<string> NotDoing = new(StringComparer.Ordinal) { "go_to_bed", "respond", "close_menu", "menu" };

    /// <summary>Lying or standing on the bed: the farmer has not got up for these.</summary>
    private static readonly HashSet<string> InBedOnly = new(StringComparer.Ordinal) { "rest", "wait" };

    private int _day = -1;
    private bool _actedSinceJournal;
    private string? _lastAction, _lastActionTime, _journalTime;

    /// <summary>
    /// Whether a finished call counts as something the farmer did: the AI's own action (not an instant call, not go_to_bed or an
    /// answer to the game) that did something: it succeeded, or it ran for game time before it failed. A call refused at once
    /// (no path, a think first...) did nothing; rest or wait while still in bed did not get the farmer up.
    /// </summary>
    public static bool Counts(string tool, bool fromAgent, bool instant, bool ok, int ranTicks, bool inBed) =>
        fromAgent && !instant && !NotDoing.Contains(tool) && (ok || ranTicks > 1) && !(inBed && InBedOnly.Contains(tool));

    /// <summary>The farmer did <paramref name="tool"/> (see <see cref="Counts"/>), ending at <paramref name="time"/> of farm day <paramref name="day"/>.</summary>
    public void Acted(string tool, int day, string time)
    {
        Roll(day);
        _actedSinceJournal = true;
        _lastAction = tool;
        _lastActionTime = time;
    }

    /// <summary>The journal for <paramref name="day"/> was written at <paramref name="time"/>. A catch-up journal of an earlier day leaves today alone.</summary>
    public void Journaled(int day, int today, string time)
    {
        if (day != today) return;
        Roll(day);
        _actedSinceJournal = false;
        _journalTime = time;
    }

    /// <summary>
    /// Null when go_to_bed may go on; otherwise why not, as facts. <paramref name="journalOnFile"/>: today's journal exists
    /// (journals.txt, which survives a restart of the game; a restart forgets the actions, not the journal).
    /// </summary>
    public string? Refusal(int day, bool journalOnFile)
    {
        Roll(day);
        if (!journalOnFile)
            return $"Not in bed: go_to_bed needs a journal written after your last action of the day, and farm day {day} has no journal yet.";
        if (_actedSinceJournal)
            return $"Not in bed: go_to_bed needs a journal written after your last action of the day. Today's journal was written" +
                   $"{(_journalTime != null ? " at " + _journalTime : "")}; your last action, {_lastAction}, ended at {_lastActionTime}.";
        return null;
    }

    /// <summary>A new save: forget the day.</summary>
    public void Reset()
    {
        _day = -1;
        _actedSinceJournal = false;
        _lastAction = _lastActionTime = _journalTime = null;
    }

    private void Roll(int day)
    {
        if (day == _day) return;
        _day = day;
        _actedSinceJournal = false;
        _lastAction = _lastActionTime = _journalTime = null;
    }
}

/// <summary>
/// What reaches a farmer lying in bed for the night, and what its next action does (user 2026-12-16). Only someone talking to
/// it (an @mention) reaches it: it hears that in bed, still ready for the night, and its AI decides. Before, any event got it
/// out of bed: on Season 1 day 8 and day 13 เขียว got up only because ฟ้า "came into view". Game-free so the tests compile it.
/// </summary>
public static class SleepRules
{
    /// <summary>Whether an event of this kind (<see cref="SeenEvent.Kind"/>) reaches a sleeper; the others wait for its morning result.</summary>
    public static bool Wakes(string eventKind) => eventKind == "mention";

    /// <summary>
    /// A woken sleeper's next action: go_to_bed lies on where it is (true: still ready for the night, no walk, no journal check);
    /// any other action gets it up first (false: no longer ready, and <see cref="BedJournal"/> counts what it then does).
    /// </summary>
    public static bool BackToSleep(string tool) => tool == "go_to_bed";
}
