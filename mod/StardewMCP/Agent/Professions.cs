using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace StardewMCP.Agent;

/// <summary>
/// Profession choices at skill level 5 and 10. They are permanent and shape the strategy, so the overnight chooser is not
/// clicked for the AI: the night waits while it chooses with choose_profession (<see cref="Ask"/>), and the choice is in the
/// night's save. An AI that can't be asked (passed out, session over, no answer) keeps the choice for the day
/// (<see cref="Defer"/>): status shows it, also after the save is loaded again (<see cref="Recover"/>). One still open at
/// bedtime falls back to <see cref="ModConfig.DefaultProfession"/>.
/// </summary>
public static class Professions
{
    private static readonly string[] Skills = { "Farming", "Fishing", "Foraging", "Mining", "Combat" };

    public static string SkillName(int skill) => skill >= 0 && skill < Skills.Length ? Skills[skill] : $"skill {skill}";

    public static int SkillIndex(string name) => System.Array.FindIndex(Skills, s => s.Equals(name.Trim(), System.StringComparison.OrdinalIgnoreCase));

    /// <summary>The two professions offered at (skill, level); null while a level 10 waits for the level 5 choice.</summary>
    public static int[]? Options(Farmer p, Point choice) => ProfessionRules.Options(p.professions.Contains, choice.X, choice.Y);

    /// <summary>The game's title on one line (a translation may break it in two).</summary>
    public static string Title(int id) => LevelUpMenu.getProfessionTitleFromNumber(id).Replace("\n", " ");

    private static string Text(int id)
    {
        var d = LevelUpMenu.getProfessionDescription(id);
        return $"{Title(id)}: {string.Join(" ", d.Skip(1).Select(s => s.Trim()).Where(s => s.Length > 0))}";
    }

    /// <summary>Status lines for the seat's open choices, or "" when there are none.</summary>
    public static string PendingText(AgentRuntime rt, Farmer p)
    {
        if (rt.PendingProfessions.Count == 0) return "";
        var lines = rt.PendingProfessions.Select(c => $"Pending profession choice (permanent): {SkillName(c.X)} {c.Y} — {OptionsText(p, c)}");
        return string.Join("\n", lines) + "\nUse choose_profession(option 0 or 1) before bed, or the default is picked for you.";
    }

    private static string OptionsText(Farmer p, Point choice) => Options(p, choice) is { } opts
        ? string.Join("  ", opts.Select((id, i) => $"{i}) {Text(id)}"))
        : $"choose the {SkillName(choice.X)} 5 profession first";

    private static Point ChoiceOf(LevelUpMenu lm, AgentRuntime rt) =>
        new(rt.Helper.Reflection.GetField<int>(lm, "currentSkill").GetValue(), rt.Helper.Reflection.GetField<int>(lm, "currentLevel").GetValue());

    // ------------------------------------------------------------------ the night

    /// <summary>A chooser the night waits at: the menu, its choice, what go_to_bed had noted at bedtime, and the AI's seconds so far.</summary>
    public sealed class NightChoice
    {
        public LevelUpMenu Menu { get; init; } = null!;
        public Point Choice { get; init; }
        public int DayBefore { get; init; }
        public int MoneyBefore { get; init; }
        public int Seconds;
    }

    /// <summary>The chooser on this screen that the AI was asked about, or null.</summary>
    public static NightChoice? Asked(AgentRuntime rt) =>
        rt.NightChoice is { } n && ReferenceEquals(Game1.activeClickableMenu, n.Menu) && n.Menu is { isActive: true, isProfessionChooser: true } ? n : null;

    /// <summary>What an asked AI reads while its night waits, or "" (status, the footer, and a refused action).</summary>
    public static string NightText(AgentRuntime rt) => Asked(rt) is { } n
        ? $"Level up in the night: {SkillName(n.Choice.X)} {n.Choice.Y}. Choose your profession (permanent): {OptionsText(Game1.player, n.Choice)}  Use choose_profession(option 0 or 1)."
        : "";

    /// <summary>
    /// go_to_bed's wait loop: the chooser came up. Ends the call so the AI can choose, like a question or a naming box in the
    /// night (#53). False when there is nothing to ask yet (the menu still fades in) or a level 10 that waits for its level 5.
    /// </summary>
    public static bool Ask(CallContext c, AgentRuntime rt, int dayBefore, int moneyBefore)
    {
        if (Game1.activeClickableMenu is not LevelUpMenu { isActive: true, isProfessionChooser: true } lm || !lm.CanReceiveInput()) return false;
        var choice = ChoiceOf(lm, rt);
        if (Options(Game1.player, choice) == null)
        {
            Defer(lm, rt);
            return false;
        }
        rt.NightChoice = new NightChoice { Menu = lm, Choice = choice, DayBefore = dayBefore, MoneyBefore = moneyBefore };
        rt.Log.Add("system", text: $"Level up in the night: {SkillName(choice.X)} {choice.Y}, the AI chooses: {OptionsText(Game1.player, choice)}");
        c.Result = $"{ProfessionRules.NightAsk} you reached {SkillName(choice.X)} level {choice.Y} and choose a profession (below). You sleep on after that.";
        return true;
    }

    /// <summary>The overnight chooser is up, looked at once a second: keep it for a later choice when nobody is there to make it now.</summary>
    public static void WatchNight(LevelUpMenu lm, AgentRuntime rt)
    {
        var asked = Asked(rt);
        int seconds = asked?.Seconds ?? 0;
        bool waits = ProfessionRules.NightWaits(
            inCall: rt.CurrentCall is { Answered: false, Tool.Name: "go_to_bed" or "choose_profession" },
            asked: asked != null,
            there: Players.Current is { Contact.Attached: true, Released: false },
            held: RunControl.Holding,
            limit: rt.Config.ThinkTimeoutSeconds,
            ref seconds);
        if (asked != null) asked.Seconds = seconds;
        if (!waits) Defer(lm, rt);
    }

    /// <summary>
    /// Once per loaded save on each AI seat: choices offered in an earlier night and never made. The list of open choices lives
    /// in memory, so closing the save lost it (Season 1, days 16 and 17); the farmer's levels and professions still tell.
    /// The game queues them for tonight's level-up screens again (Game1.fixProblems): taken out, or they would come twice.
    /// </summary>
    public static void Recover(AgentRuntime rt)
    {
        if (rt.ProfessionsRead || !Context.IsWorldReady || Players.Current.Role != SeatRole.Ai) return;
        rt.ProfessionsRead = true;
        var p = Game1.player;
        foreach (var (skill, level) in ProfessionRules.Owed(p.GetUnmodifiedSkillLevel, p.professions.Contains))
        {
            var choice = new Point(skill, level);
            p.newLevels.RemoveWhere(l => l == choice);
            if (rt.PendingProfessions.Contains(choice)) continue;
            rt.PendingProfessions.Add(choice);
            rt.PendingProfessionDay = Game1.Date.TotalDays;
            rt.Log.Add("system", text: $"{SkillName(skill)} {level} profession choice still open from before the save was loaded");
        }
    }

    /// <summary>Asked, or in bed for the night (also after a first choice) with a profession level still to come: the night needs this AI (/api/state).</summary>
    public static bool NightNeedsAI(AgentRuntime rt) =>
        Asked(rt) != null ||
        rt.CurrentCall is { Answered: false, Tool.Name: "go_to_bed" or "choose_profession" } && Game1.player.isInBed.Value &&
        Game1.player.newLevels.Any(l => l.Y is 5 or 10 && l.X < ProfessionRules.Skills);

    /// <summary>The chooser without a choice: save it for the AI and close the menu without picking.</summary>
    public static void Defer(LevelUpMenu lm, AgentRuntime rt)
    {
        var choice = ChoiceOf(lm, rt);

        // A choice left from an earlier day (passed out instead of going to bed) is settled first.
        int today = Game1.Date.TotalDays;  // AgentLog.FarmDay reads 0 while the night menus are up
        if (rt.PendingProfessions.Count > 0 && rt.PendingProfessionDay != today)
            ResolveDefaults(rt, Game1.player, "not chosen before the day ended");
        rt.PendingProfessionDay = today;
        if (!rt.PendingProfessions.Contains(choice))
            rt.PendingProfessions.Add(choice);
        rt.Log.Add("system", text: $"Level up: {SkillName(choice.X)} {choice.Y} profession choice saved for the AI");

        Close(lm, rt);
    }

    /// <summary>The exit the menu takes after a click, minus adding a profession. Without the newLevels entry the game won't show it again.</summary>
    public static void Close(LevelUpMenu lm, AgentRuntime rt)
    {
        rt.NightChoice = null;
        lm.RemoveLevelFromLevelList();
        lm.informationUp = false;
        lm.isProfessionChooser = false;
        lm.isActive = false;
    }

    /// <summary>Take option 0/1 for a pending choice. Returns the result text, or null with an error in <paramref name="error"/>.</summary>
    public static string? Choose(AgentRuntime rt, Farmer p, Point choice, int option, out string error)
    {
        error = "";
        var opts = Options(p, choice);
        if (opts == null) { error = $"Choose the {SkillName(choice.X)} 5 profession first."; return null; }
        if (option != 0 && option != 1) { error = "option must be 0 or 1."; return null; }
        int id = opts[option];
        if (!p.professions.Contains(id))
        {
            p.professions.Add(id);
            // The game's immediate perks: Fighter +15 and Defender +25 max health.
            int extra = id == 24 ? 15 : id == 27 ? 25 : 0;
            p.maxHealth += extra;
            p.health += extra;
        }
        rt.PendingProfessions.Remove(choice);
        return $"{SkillName(choice.X)} {choice.Y}: you are now a {Title(id)}. {Text(id)}";
    }

    /// <summary>Pick the configured default for every open choice and log it.</summary>
    public static void ResolveDefaults(AgentRuntime rt, Farmer p, string why)
    {
        foreach (var choice in rt.PendingProfessions.OrderBy(c => c.Y).ToList())
        {
            var text = Choose(rt, p, choice, rt.Config.DefaultProfession == 1 ? 1 : 0, out var err);
            rt.Log.Add("system", text: text != null ? $"Profession auto-picked ({why}): {text}" : $"Profession auto-pick failed: {err}");
            if (text == null) rt.PendingProfessions.Remove(choice);
        }
    }

    public static string Owned(Farmer p) =>
        string.Join(", ", p.professions.Where(id => id >= 0 && id < 30).Select(Title));
}
