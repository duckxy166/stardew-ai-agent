using System;
using System.Collections.Generic;

namespace StardewMCP.Agent;

/// <summary>
/// The rules of a profession choice that need no game: which two professions a level offers, which choices a farmer still owes,
/// and how long the night waits for the AI to choose. Game-free so the unit tests compile it; <see cref="Professions"/> uses it.
/// </summary>
public static class ProfessionRules
{
    /// <summary>How a result starts when the night waits for its AI's choice: its day is not over yet (the built-in brain reads it).</summary>
    public const string NightAsk = "The night waits for your choice:";

    /// <summary>Skills with professions: Farming, Fishing, Foraging, Mining, Combat (the game's skill numbers; 5 is Luck, which has none).</summary>
    public const int Skills = 5;

    /// <summary>The two professions offered at (skill, level); null while a level 10 waits for the level 5 choice.</summary>
    public static int[]? Options(Func<int, bool> has, int skill, int level)
    {
        int b = skill * 6;
        if (level == 5) return new[] { b, b + 1 };
        if (has(b)) return new[] { b + 2, b + 3 };
        if (has(b + 1)) return new[] { b + 4, b + 5 };
        return null;
    }

    /// <summary>Choices the farmer's skill levels have earned and its professions don't show, level 5 before level 10.</summary>
    public static List<(int Skill, int Level)> Owed(Func<int, int> levelOf, Func<int, bool> has)
    {
        var owed = new List<(int, int)>();
        for (int skill = 0; skill < Skills; skill++)
        {
            int b = skill * 6, level = levelOf(skill);
            if (level >= 5 && !has(b) && !has(b + 1)) owed.Add((skill, 5));
            if (level >= 10 && !has(b + 2) && !has(b + 3) && !has(b + 4) && !has(b + 5)) owed.Add((skill, 10));
        }
        return owed;
    }

    /// <summary>
    /// Whether the overnight chooser stays open for the AI, asked once a second. <paramref name="inCall"/>: the seat's own
    /// go_to_bed (or its choice before this one) is still running and hands the chooser over. <paramref name="asked"/>: the AI was
    /// told about this chooser. <paramref name="there"/>: its client is attached and was not released by the runner.
    /// <paramref name="seconds"/> counts the AI's time and stands still while the operator holds the game; <paramref name="limit"/> 0 = no limit.
    /// </summary>
    public static bool NightWaits(bool inCall, bool asked, bool there, bool held, int limit, ref int seconds)
    {
        if (inCall) return true;
        if (!asked || !there) return false;
        if (held) return true;
        seconds++;
        return limit <= 0 || seconds <= limit;
    }
}
