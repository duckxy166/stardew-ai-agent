using System;
using System.Collections.Generic;

namespace StardewMCP.Agent;

/// <summary>
/// go_to_bed's journal rule (user 2026-12-16): every go_to_bed needs a journal written after the farmer's last action of the
/// day. It used to need only that today had a journal at all, so a diary written at 7:30 or 6:00 stayed the day's diary after
/// 50 more minutes of play (Season 1). Changing its mind and not going to bed needs nothing; woken in bed, answering and
/// lying down again needs nothing either (talking is not an action); getting up and doing something does need a new
/// journal, which replaces the day's diary and lessons.
/// Game-free so the unit tests compile it; each seat's <see cref="AgentRuntime"/> owns one. Only the AI's own actions count.
/// </summary>
public sealed class BedJournal
{
    /// <summary>Actions that are not something the farmer did: going to bed itself, and answering what the game put up.</summary>
    private static readonly HashSet<string> NotDoing = new(StringComparer.Ordinal) { "go_to_bed", "respond", "close_menu", "menu" };

    private int _day = -1;
    private bool _actedSinceJournal;
    private string? _lastAction, _lastActionTime, _journalTime;

    /// <summary>An action of the farmer's own started (not an instant call) at <paramref name="time"/> of farm day <paramref name="day"/>.</summary>
    public void Acted(string tool, int day, string time)
    {
        if (NotDoing.Contains(tool)) return;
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
    /// Null when go_to_bed may go on; otherwise why not, in the farmer's words. <paramref name="journalOnFile"/>: today's journal
    /// exists (journals.txt, which survives a restart of the game; a restart forgets the actions, not the journal).
    /// </summary>
    public string? Refusal(int day, bool journalOnFile)
    {
        Roll(day);
        if (!journalOnFile)
            return "Write today's journal first: call journal with your diary, lessons and plan (it costs no game time), " +
                   $"then call go_to_bed again. Farm day {day} has no journal yet.";
        if (_actedSinceJournal)
            return $"You wrote today's journal{(_journalTime != null ? " at " + _journalTime : "")}, but the day went on after it " +
                   $"(your last action: {_lastAction} at {_lastActionTime}). Write it again from the whole day: it replaces today's " +
                   "diary and lessons and updates your plan. Then call go_to_bed again.";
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
