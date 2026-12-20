using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewMCP.Agent;

/// <summary>What a crab pot is doing, read from its catch, its ready flag and its bait.</summary>
public enum CrabPotState
{
    /// <summary>A catch waits in the pot.</summary>
    Catch,
    /// <summary>Bait is in, nothing caught yet.</summary>
    Baited,
    /// <summary>Empty and it catches nothing until someone puts bait in.</summary>
    NeedsBait,
    /// <summary>Empty, and it catches without bait (the Luremaster profession).</summary>
    NoBaitNeeded,
    /// <summary>The catch and the ready flag disagree: another screen is collecting it this moment. Left alone.</summary>
    Unsettled
}

/// <summary>One crab pot as the crab_pots tool sees it. <paramref name="Owner"/> is a seat id, or null when nobody knows whose it is.</summary>
public sealed record CrabPotView(int X, int Y, string? Owner, CrabPotState State, string Catch = "", int CatchCount = 0, string Bait = "");

/// <summary>
/// The rules of the crab_pots tool that need no game: what state a pot is in, which pots a round visits and how a pot is
/// described. Game-free (unit tests); the tool itself is in CrabPotTools.cs.
/// </summary>
public static class CrabPotRules
{
    /// <summary>
    /// The game sets the catch and the ready flag together overnight and clears both when the pot is emptied. On a split
    /// screen the two arrive one after the other, so a pot with only one of them is in between and is not touched.
    /// </summary>
    public static CrabPotState StateOf(bool hasCatch, bool ready, bool baited, bool needsBait) =>
        hasCatch && ready ? CrabPotState.Catch
        : hasCatch || ready ? CrabPotState.Unsettled
        : baited ? CrabPotState.Baited
        : needsBait ? CrabPotState.NeedsBait
        : CrabPotState.NoBaitNeeded;

    /// <summary>
    /// A round takes your own pots. Another farmer's pot, and one whose owner is unknown, only when it is named or with
    /// whose=all: taking it is the farmer's own decision (ask in chat whose it is, take it, or leave it), never a side effect.
    /// </summary>
    public static bool Mine(string? owner, string me) => owner == me;

    /// <summary>Worth the walk: there is a catch to take, or the pot wants bait and there is bait to give.</summary>
    public static bool Worth(CrabPotState state, bool haveBait) =>
        state == CrabPotState.Catch || (state == CrabPotState.NeedsBait && haveBait);

    /// <summary>The pots of a round without named tiles, nearest first.</summary>
    public static List<CrabPotView> Round(IEnumerable<CrabPotView> pots, string me, bool all, bool haveBait, int fromX, int fromY) =>
        pots.Where(p => (all || Mine(p.Owner, me)) && Worth(p.State, haveBait))
            .OrderBy(p => Math.Abs(p.X - fromX) + Math.Abs(p.Y - fromY)).ThenBy(p => p.Y).ThenBy(p => p.X)
            .ToList();

    /// <summary>
    /// How many of the catch a press of the pot's action button moved into the farmer's inventory: the pot held a catch
    /// before and none after, and the farmer carries more of that item (a full inventory leaves the catch in the pot; a
    /// book can double it, so the number is counted, not assumed).
    /// </summary>
    public static int CatchTaken(bool hadCatch, bool stillHolds, int carriedBefore, int carriedAfter) =>
        hadCatch && !stillHolds ? Math.Max(0, carriedAfter - carriedBefore) : 0;

    /// <summary>"yours", "Gemini's" or "owner unknown".</summary>
    public static string Whose(string? owner, string me, Func<string, string> name) =>
        owner == null ? "owner unknown" : owner == me ? "yours" : name(owner) + "'s";

    public static string Describe(CrabPotView p) => p.State switch
    {
        CrabPotState.Catch => $"{(p.CatchCount > 1 ? p.CatchCount + " x " : "")}{p.Catch} READY to collect",
        CrabPotState.Baited => $"baited ({p.Bait}), nothing caught yet (a catch comes overnight)",
        CrabPotState.NeedsBait => "empty, needs bait",
        CrabPotState.NoBaitNeeded => "empty, catches without bait",
        _ => "being emptied by someone else right now"
    };

    /// <summary>One line of the list: "- (12,34) yours: Crayfish READY to collect".</summary>
    public static string Line(CrabPotView p, string me, Func<string, string> name) =>
        $"- ({p.X},{p.Y}) {Whose(p.Owner, me, name)}: {Describe(p)}";
}
