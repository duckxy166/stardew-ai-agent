using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace StardewMCP.Agent;

/// <summary>What <see cref="CutsceneText"/> has to ask the game while it reads a scene.</summary>
/// <param name="NameOf">An actor's id in the script ("Abigail") to the name players see.</param>
/// <param name="Translate">A spoken text, or the translation key that stands for it, to the text.</param>
/// <param name="Fill">One spoken piece with the farmer's name, farm and gender filled in.</param>
/// <param name="Script">Another script the scene goes on with: (map, key) to its commands, null when there is none.</param>
/// <param name="Chosen">Whether the farmer has the answer or letter a fork asks for.</param>
public sealed record CutsceneVoice(Func<string, string> NameOf, Func<string, string> Translate, Func<string, string> Fill,
                                   Func<string, string, IReadOnlyList<string>?> Script, Func<string, bool> Chosen);

/// <summary>
/// The story of a cutscene as text, read from its script: who says what, what is shown, who feels what, what the farmer is
/// asked. A scene the mod skips is told to the AI this way, so its farmer remembers what happened in front of it. No game
/// types, so it is tested without the game.
/// </summary>
public static class CutsceneText
{
    /// <summary>The longest scene of the game has about 100 lines; this only stops a script that never ends.</summary>
    public const int MaxLines = 160;
    private const int MaxScripts = 6;

    // Character.*Emote in the game: the bubble over a head
    private static readonly Dictionary<string, string> Emotes = new()
    {
        ["8"] = "puzzled", ["12"] = "angry", ["16"] = "surprised", ["20"] = "full of love", ["24"] = "sleepy", ["28"] = "sad",
        ["32"] = "happy", ["36"] = "against it", ["40"] = "lost for words", ["56"] = "humming a tune", ["60"] = "blushing"
    };

    private static readonly Regex Hidden = new(@"%(?:fork|noturn|revealtaste\S*)|\[[\d ]+\]", RegexOptions.IgnoreCase);
    private static readonly Regex Portrait = new(@"\$(?:neutral|\d+|[a-zA-Z])(?!\w)");
    private static readonly Regex Spaces = new(@"\s+");

    /// <summary>The scene's lines in order. A question is told with its answers; what an answer would have led to is not.</summary>
    /// <param name="map">The map whose event data the script comes from.</param>
    public static List<string> Lines(IReadOnlyList<string> commands, string map, CutsceneVoice voice)
    {
        var lines = new List<string>();
        int scripts = 0;
        for (int i = 0; i < commands.Count && lines.Count < MaxLines; i++)
        {
            var a = Args(commands[i]);
            if (a.Count == 0) continue;
            string Arg(int n) => n < a.Count ? a[n] : "";
            switch (a[0].ToLowerInvariant())
            {
                case "speak":
                    Speech(Who(Arg(1), voice), Arg(2), voice, lines);
                    break;
                case "textabovehead":
                    Add(lines, $"{Who(Arg(1), voice)}: ", Clean(voice.Translate(Arg(2)), voice));
                    break;
                case "message":
                    Add(lines, "", Clean(voice.Translate(Arg(1)), voice));
                    break;
                case "spritetext":
                    Add(lines, "", Clean(voice.Translate(Arg(2)), voice));
                    break;
                case "emote" when Emotes.TryGetValue(Arg(2), out var mood):
                    var felt = $"({Who(Arg(1), voice)}: {mood})";
                    if (lines.Count == 0 || lines[^1] != felt) lines.Add(felt);
                    break;
                case "question":
                    Ask(lines, voice.Translate(Arg(2)).Split('#'), voice);
                    break;
                case "quickquestion":
                    // "quickQuestion question#answer#answer(break)what the first answer does(break)..."
                    Ask(lines, commands[i].Trim()["quickQuestion".Length..].Split("(break)")[0].Trim().Trim('"').Split('#'), voice);
                    break;
                case "changelocation":
                    map = Arg(1);
                    break;
                case "changetotemporarymap":
                    map = "Temp";
                    break;
                case "switchevent" or "fork":
                    // "fork key" waits for an answer given in this scene; "fork requirement key" can be met from before
                    bool fork = a[0].Equals("fork", StringComparison.OrdinalIgnoreCase);
                    if (fork && (a.Count < 3 || !voice.Chosen(a[1]))) break;
                    if (scripts++ < MaxScripts && voice.Script(map, fork ? a[2] : Arg(1)) is { } next)
                    {
                        commands = next;
                        i = -1;
                    }
                    break;
            }
        }
        return lines;
    }

    /// <summary>The villagers the script puts in the scene (its third field: "farmer 13 6 3 Abigail 3 6 2"), as players know them.</summary>
    public static List<string> People(IReadOnlyList<string> commands, CutsceneVoice voice)
    {
        var a = commands.Count > 2 ? Args(commands[2]) : new List<string>();
        var people = new List<string>();
        for (int i = 0; i + 3 < a.Count; i += 4)
            if (!IsFarmer(a[i]) && voice.NameOf(a[i].TrimEnd('?')) is { Length: > 0 } name && !people.Contains(name))
                people.Add(name);
        return people;
    }

    /// <summary>The scene as the AI's next result tells it; "" when it showed neither words nor people.</summary>
    public static string Told(string place, IReadOnlyCollection<string> people, IReadOnlyCollection<string> lines)
    {
        if (people.Count == 0 && lines.Count == 0) return "";
        var sb = new StringBuilder($"A scene took place in front of you at {place}");
        if (people.Count > 0) sb.Append(", with ").Append(string.Join(", ", people));
        if (lines.Count == 0) return sb.Append(". Nobody said a word.").ToString();
        sb.Append(". You lived through it and remember it:");
        foreach (var l in lines) sb.Append("\n      ").Append(l);
        return sb.ToString();
    }

    // ------------------------------------------------------------------ one line of dialogue

    /// <summary>
    /// A villager's line in the game's dialogue format: '#' separates pieces, "$b" starts a new box, "$q" a question whose answers
    /// follow as "$r id points key#answer", "$y 'question_answer_reply_...'" a quick one, "$h" picks a portrait.
    /// </summary>
    private static void Speech(string who, string raw, CutsceneVoice voice, List<string> lines)
    {
        raw = voice.Translate(raw).Split("||")[0];
        if (raw.StartsWith("$p ")) raw = raw[(raw.LastIndexOf('|') + 1)..]; // depends on an answer: the last is said without one
        var said = new List<string>();
        var answers = new List<string>();
        var pieces = raw.Split('#');
        for (int i = 0; i < pieces.Length; i++)
        {
            var piece = pieces[i].Trim();
            if (piece.Length == 0) continue;
            var token = piece.Split(' ')[0];
            if (token == "$r")
            {
                if (++i < pieces.Length) answers.Add(Clean(pieces[i], voice));
            }
            else if (token == "$y")
            {
                var parts = piece[2..].Trim().Trim('\'').Split('_');
                said.Add(Clean(parts[0], voice));
                for (int k = 1; k < parts.Length; k += 2) answers.Add(Clean(parts[k], voice));
                break; // what follows belongs to the replies
            }
            else if (token is not ("$b" or "$e" or "$k" or "$q" or "$t" or "$action" or "$1" or "$c"))
                said.Add(Clean(piece, voice));
        }
        Add(lines, $"{who}: ", string.Join(" ", said.Where(s => s.Length > 0)));
        if (answers.Count > 0) lines.Add(Unanswered(answers));
    }

    private static void Ask(List<string> lines, string[] parts, CutsceneVoice voice)
    {
        var all = parts.Select(p => Clean(p, voice)).ToList();
        if (all.Count == 0) return;
        Add(lines, "Question: ", all[0]);
        if (all.Count > 1) lines.Add(Unanswered(all.Skip(1)));
    }

    private static string Unanswered(IEnumerable<string> answers) =>
        "(You could have answered: " + string.Join(" / ", answers.Where(x => x.Length > 0).Select(x => $"\"{x}\"")) + ". The moment passed before you did.)";

    private static void Add(List<string> lines, string head, string text)
    {
        if (text.Length > 0) lines.Add(head + text);
    }

    private static string Clean(string text, CutsceneVoice voice)
    {
        text = voice.Fill(Hidden.Replace(text, "")); // hidden tokens first: the game acts on %fork while it fills in names
        text = Portrait.Replace(text, "").Replace('^', ' ');
        return Spaces.Replace(text, " ").Trim();
    }

    private static bool IsFarmer(string actor) => actor.StartsWith("farmer", StringComparison.OrdinalIgnoreCase);

    private static string Who(string actor, CutsceneVoice voice)
    {
        actor = actor.TrimEnd('?');
        if (!IsFarmer(actor)) return voice.NameOf(actor);
        return actor.Length == "farmer".Length ? "You" : "Another farmer"; // farmer2...: the others in a shared scene
    }

    /// <summary>A command's words; a quoted text is one word, <c>\"</c> is a quote inside it.</summary>
    internal static List<string> Args(string command)
    {
        var args = new List<string>();
        var word = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < command.Length; i++)
        {
            char ch = command[i];
            if (ch == '\\' && i + 1 < command.Length && command[i + 1] == '"') { word.Append('"'); any = true; i++; }
            else if (ch == '"') { quoted = !quoted; any = true; }
            else if (ch == ' ' && !quoted)
            {
                if (any) args.Add(word.ToString());
                word.Clear();
                any = false;
            }
            else { word.Append(ch); any = true; }
        }
        if (any) args.Add(word.ToString());
        return args;
    }
}
