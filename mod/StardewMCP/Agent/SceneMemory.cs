using System.Collections.Generic;
using System.Linq;

namespace StardewMCP.Agent;

/// <summary>
/// What a farmer keeps of a story scene for the rest of its day, in one line of the day record: who was in it, what it was
/// about, what it was asked and what it answered. A day is cut into several AI sessions and only the record goes from one to
/// the next; with nothing but "a scene with Penny" in it, two AIs left the scene out of that evening's diary (2026-12-30).
/// No game types, so it is tested without the game.
/// </summary>
public static class SceneMemory
{
    private const int LineChars = 110;

    /// <param name="with">Who was in it, "" for nobody.</param>
    /// <param name="gist">The closing line of the scene (<see cref="CutsceneGists.Of"/>), or null.</param>
    /// <param name="said">Its spoken lines in order ("Sam: Hi!"); told when there is neither a gist nor an answer.</param>
    /// <param name="answers">What the farmer was asked, and what it chose.</param>
    public static string Of(string with, string? gist, IReadOnlyList<string> said, IReadOnlyList<(string Asked, string Answered)> answers)
    {
        var parts = new List<string>();
        if (gist != null) parts.Add(gist.Trim('(', ')').Replace("Looking back: ", "").TrimEnd('.'));
        parts.AddRange(answers.Select(a => (a.Asked.Length > 0 ? $"to \"{Clip(a.Asked)}\" " : "") + $"you answered \"{Clip(a.Answered)}\""));
        if (parts.Count == 0) parts.AddRange((said.Count > 3 ? said.Take(2).Append(said[^1]) : said).Select(s => $"\"{Clip(s)}\""));
        var who = with.Length > 0 ? $"with {with}" : "alone";
        return parts.Count > 0 ? $"{who} ({string.Join("; ", parts)})" : who;
    }

    /// <summary>The spoken lines among a scene's lines: not the pictures and answers in brackets.</summary>
    public static List<string> Spoken(IEnumerable<string> lines) => lines.Where(l => l.Length > 0 && !l.StartsWith('(')).ToList();

    private static string Clip(string s) => s.Length > LineChars ? s[..LineChars].TrimEnd() + "…" : s;
}
