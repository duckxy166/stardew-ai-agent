using System.Collections.Generic;

namespace StardewMCP.Agent;

/// <summary>
/// What a farmer heard each villager say today, so talk_to knows the game's own limit on conversations: a villager has a few
/// things to say a day, then nothing, and at some places repeats one line for as long as they stand there. Only the day's
/// first talk gives friendship. No game types, so it is tested without the game.
/// </summary>
public sealed class TalkBook
{
    private int _day = -1;
    private readonly HashSet<(string Npc, string Line)> _heard = new();
    private readonly HashSet<(string Npc, string Map)> _repeats = new();

    public void Clear()
    {
        _heard.Clear();
        _repeats.Clear();
        _day = -1;
    }

    /// <summary>A villager said this. True when they said the very same today already: here they only repeat themselves now.</summary>
    public bool Hear(int day, string npc, string map, string line)
    {
        NewDay(day);
        if (line.Length == 0 || _heard.Add((npc, line))) return false;
        _repeats.Add((npc, map));
        return true;
    }

    /// <summary>The villager was found repeating themselves on this map today.</summary>
    public bool Repeats(int day, string npc, string map)
    {
        NewDay(day);
        return _repeats.Contains((npc, map));
    }

    /// <summary>
    /// Whether a villager's line goes on in another talk: "Nice spot.#$e#I love the air." is one entry on their pile, but the box
    /// closes at "$e" and the rest waits for the next talk ("$b" only starts a new box of the same talk).
    /// </summary>
    /// <param name="goesOn">The part shown now runs on into the next box.</param>
    /// <param name="later">The parts after it; the game marks one that runs on with "{".</param>
    public static bool MoreInAnotherTalk(bool goesOn, IEnumerable<string> later)
    {
        foreach (var part in later)
        {
            if (string.IsNullOrWhiteSpace(part)) continue;
            if (!goesOn) return true;
            goesOn = part.Contains('{');
        }
        return false;
    }

    private void NewDay(int day)
    {
        if (day == _day) return;
        Clear();
        _day = day;
    }
}
