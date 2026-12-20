using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Objects;
using SObject = StardewValley.Object;

namespace StardewMCP.Agent;

/// <summary>
/// The crab_pots tool (issue #4): list the crab pots on this map, put the pots you carry into water that can hold one, or
/// walk a round that takes the catches and puts bait back. The rules without the game (state, which pots a round visits,
/// the words) are in <see cref="CrabPotRules"/>.
///
/// The idea of a crab pot round with shared bait came from zanex-dev's co-op plugin
/// (https://github.com/zanex-dev/jizaihou-stardew); this code is written for this mod and shares none of theirs.
/// </summary>
public static partial class AgentTools
{
    /// <summary>Pots one round visits; more are left for the next call so a round never runs into the action timeout.</summary>
    private const int CrabPotMax = 20;

    /// <summary>The sprite a pot shows with a catch inside and the one it shows empty (its own item id).</summary>
    private const int CrabPotFullSprite = 714, CrabPotEmptySprite = 710;

    private const string CrabPotId = "(O)710";

    /// <summary>How far from the farmer place looks for water that can hold a pot, and how many spots it tries to reach.</summary>
    private const int CrabPotSpotRadius = 30, CrabPotSpotTries = 40;

    private const string CrabPotWaterRule = "a pot needs open water with water on both sides of it (left and right, or above and below); " +
                                            "the bank's edge, where you can still walk, does not hold one";

    private static readonly Point[] Diagonals = { new(-1, -1), new(1, -1), new(1, 1), new(-1, 1) };

    private static ToolDef CrabPotsTool() => new()
    {
        Name = "crab_pots",
        Description = "Crab pots on the current map. action=list (default) shows every pot: whose it is, whether a catch is ready, whether it has bait, the bait you carry, " +
                      "and, when you carry a Crab Pot, the nearest water that can hold one. " +
                      "action=place puts the Crab Pots you carry into the water (it finds the spots itself: not every water tile holds a pot) and baits them. " +
                      "action=check walks to the pots, takes the catch and puts one bait from your inventory back in (a baited pot gives a catch the next morning). " +
                      "Without tiles check does your own pots only; name tiles, or whose=all, to do other farmers' pots and pots whose owner is unknown too: taking a catch is allowed, and its owner is told. " +
                      "To take a pot out of the water again, interact with it while it is empty and has no bait (a pot belongs to whoever put it down).",
        Schema = Obj(new
        {
            action = Str("list (default): look only, no walking; place: put the Crab Pots you carry into the water; check: collect the catches and put bait in"),
            tiles = Tiles($"For check: [x,y] tiles of the pots to do, max {CrabPotMax} (default: every pot with a catch, and every empty one when you carry bait). " +
                          "For place: the water tiles to use (default: the nearest ones that can hold a pot)"),
            count = Int("For place: how many pots to put down (default: every Crab Pot you carry, max 10)"),
            whose = Str("For check without tiles. mine (default): your own pots; all: every pot on the map, other farmers' and unknown ones too"),
            bait = Str("For check and place: the bait to put in, e.g. \"Bait\" (default: the first bait in your inventory); \"none\" puts no bait in"),
            reason = Str(ReasonDesc)
        }),
        InstantFor = a => S(a, "action").Trim() is { } act && (act.Length == 0 || act.Equals("list", StringComparison.OrdinalIgnoreCase)),
        Run = CrabPots
    };

    // ------------------------------------------------------------------ reading

    /// <summary>
    /// Whose pot: the seat that put it down (place tool) or the game's owner when that farmer is an AI seat; "@Name" for
    /// another farmer who is not one (a human host); null when nobody knows.
    /// </summary>
    private static string? CrabPotOwner(CrabPot pot)
    {
        if (Ownership.KnownOwnerOf(pot) is { } seat) return seat;
        long id = pot.owner.Value;
        if (id == 0 || id == P.UniqueMultiplayerID) return null;
        return Game1.GetPlayer(id) is { } farmer ? "@" + farmer.Name : null;
    }

    private static string CrabPotOwnerName(string owner) =>
        owner.StartsWith('@') ? owner[1..] : Players.ById(owner) is { } s ? SocialTools.Label(s) : "another farmer";

    private static CrabPotView CrabPotViewOf(CrabPot pot)
    {
        var held = pot.heldObject.Value;
        var state = CrabPotRules.StateOf(held != null, pot.readyForHarvest.Value, pot.bait.Value != null, pot.NeedsBait(P));
        return new CrabPotView((int)pot.TileLocation.X, (int)pot.TileLocation.Y, CrabPotOwner(pot), state,
            held?.DisplayName ?? "", held?.Stack ?? 0, pot.bait.Value?.DisplayName ?? "");
    }

    private static List<CrabPotView> CrabPotViews(GameLocation loc) =>
        loc.Objects.Values.OfType<CrabPot>().Select(CrabPotViewOf).OrderBy(p => p.Y).ThenBy(p => p.X).ToList();

    private static bool IsBait(Item? it) => it is SObject o && o.Category == SObject.baitCategory;

    /// <summary>Slot of the bait called <paramref name="name"/>, or of the first bait when no name is given; -1 when there is none.</summary>
    private static int CrabPotBaitSlot(string name)
    {
        if (name.Length > 0) return FindItem(name, IsBait);
        for (int i = 0; i < P.Items.Count; i++)
            if (IsBait(P.Items[i])) return i;
        return -1;
    }

    private static string CrabPotList()
    {
        var pots = CrabPotViews(Loc);
        if (pots.Count == 0)
            return "No crab pots on this map. A crab pot is crafted (craft, from Fishing level 3) or bought from Willy, and put into the water " +
                   "with crab_pots(action=\"place\"). With bait inside it gives a catch the next morning." + CrabPotSpotsLine();
        string me = Rt.Log.Player;
        var sb = new StringBuilder($"Crab pots on {Loc.Name} ({pots.Count}):");
        foreach (var p in pots)
            sb.Append('\n').Append(CrabPotRules.Line(p, me, CrabPotOwnerName));
        sb.Append(CrabPotSpotsLine());
        var bait = P.Items.Where(IsBait).GroupBy(i => i.DisplayName).Select(g => $"{g.Sum(i => i.Stack)} {g.Key}").ToList();
        sb.Append($"\nBait in your inventory: {(bait.Count > 0 ? string.Join(", ", bait) : "none")}. Free inventory slots: {FreeSlots()}.");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ where a pot can go

    /// <summary>
    /// Water near the farmer that can hold a crab pot, by the game's own test, with a tile beside it the farmer can reach,
    /// nearest first. On a map the look tool draws every water tile alike, and most tiles along a shore fail the test
    /// (a corner, or the bank's edge), so an AI picking tiles by eye rarely finds one.
    /// </summary>
    private static List<Point> CrabPotSpots(GameLocation loc, int max)
    {
        var me = P.TilePoint;
        var beside = Dirs.Concat(Diagonals).ToArray();
        var shore = new List<Point>();
        for (int dx = -CrabPotSpotRadius; dx <= CrabPotSpotRadius; dx++)
            for (int dy = -CrabPotSpotRadius; dy <= CrabPotSpotRadius; dy++)
            {
                int x = me.X + dx, y = me.Y + dy;
                if (!loc.isTileOnMap(x, y) || !CrabPot.IsValidCrabPotLocationTile(loc, x, y)) continue;
                if (beside.Any(d => Pathfinder.IsWalkable(loc, x + d.X, y + d.Y)))
                    shore.Add(new Point(x, y));
            }
        shore.Sort((p, q) => (Math.Abs(p.X - me.X) + Math.Abs(p.Y - me.Y)).CompareTo(Math.Abs(q.X - me.X) + Math.Abs(q.Y - me.Y)));

        var spots = new List<Point>();
        foreach (var t in shore.Take(CrabPotSpotTries))
        {
            if (spots.Count >= max) break;
            bool reach = beside.Any(d =>
            {
                var n = new Point(t.X + d.X, t.Y + d.Y);
                if (n == me) return true;
                return Pathfinder.IsWalkable(loc, n.X, n.Y) && !FarmerOn(loc, n) && new Pathfinder().FindPath(loc, me.ToVector2(), n.ToVector2()) != null;
            });
            if (reach) spots.Add(t);
        }
        return spots;
    }

    /// <summary>For the list, when the farmer carries a pot: where it could go.</summary>
    private static string CrabPotSpotsLine()
    {
        int have = CountOfId(P.Items, CrabPotId);
        if (have == 0) return "";
        var spots = CrabPotSpots(Loc, 5);
        return spots.Count > 0
            ? $"\nYou carry {have} Crab Pot{(have == 1 ? "" : "s")}. Nearest water that can hold one: {string.Join(" ", spots.Select(t => $"({t.X},{t.Y})"))}. crab_pots(action=\"place\") puts them there."
            : $"\nYou carry {have} Crab Pot{(have == 1 ? "" : "s")}, but no water within {CrabPotSpotRadius} tiles can hold one and be reached. Go nearer to the sea, a river or a pond.";
    }

    /// <summary>Put one bait from the inventory into an empty pot; the words for the result, and whether the bait went in.</summary>
    private static (bool ok, string text) CrabPotBait(CrabPot pot, string baitName)
    {
        int slot = CrabPotBaitSlot(baitName);
        if (slot < 0) return (false, "no bait left to put in");
        var bait = (SObject)P.Items[slot];
        string label = bait.DisplayName;
        if (pot.tileIndexToShow == CrabPotFullSprite) pot.tileIndexToShow = CrabPotEmptySprite; // a stale full sprite would throw the new bait away on the next press
        if (!pot.performObjectDropInAction(bait, false, P) || pot.bait.Value == null)
            return (false, $"the pot did not take the {label}");
        bait.Stack--;
        if (bait.Stack <= 0) P.removeItemFromInventory(bait);
        return (true, $"put in {label}"); // the pot stays its owner's: Ownership's hook on the bait
    }

    private static bool CrabPotWantsBait(CrabPot pot) =>
        pot.heldObject.Value == null && !pot.readyForHarvest.Value && pot.bait.Value == null && pot.NeedsBait(P);

    // ------------------------------------------------------------------ the tool

    private static IEnumerator CrabPots(JsonElement a, CallContext c)
    {
        var action = S(a, "action").Trim().ToLowerInvariant();
        if (action.Length == 0 || action == "list")
        {
            c.Result = CrabPotList();
            yield break;
        }
        if (action != "check" && action != "place")
        {
            c.Fail(Reasons.InvalidArgs, "action is list, place or check.");
            yield break;
        }
        if (Game1.activeClickableMenu != null)
        {
            c.Fail(Reasons.MenuOpen, "A menu or dialogue is open. Deal with it first (respond / close_menu).");
            yield break;
        }

        var baitArg = S(a, "bait").Trim();
        bool baitOn = !baitArg.Equals("none", StringComparison.OrdinalIgnoreCase);
        var baitName = baitOn ? baitArg : "";
        if (baitName.Length > 0 && CrabPotBaitSlot(baitName) < 0)
        {
            c.Fail(Reasons.NoItem, $"No bait called \"{baitArg}\" in your inventory. crab_pots() lists the bait you carry.");
            yield break;
        }

        if (action == "place")
        {
            yield return CrabPotPlace(a, c, baitOn, baitName);
            yield break;
        }

        var loc = Loc;
        string me = Rt.Log.Player;
        var named = TileList(a, "tiles");
        List<Point> targets;
        int left = 0;
        if (named.Count > 0)
            targets = named.Take(CrabPotMax).ToList();
        else
        {
            bool all = S(a, "whose").Trim().Equals("all", StringComparison.OrdinalIgnoreCase);
            var round = CrabPotRules.Round(CrabPotViews(loc), me, all, baitOn && CrabPotBaitSlot(baitName) >= 0, P.TilePoint.X, P.TilePoint.Y);
            left = Math.Max(0, round.Count - CrabPotMax);
            targets = round.Take(CrabPotMax).Select(p => new Point(p.X, p.Y)).ToList();
            if (targets.Count == 0)
            {
                c.Result = "Nothing to do: no pot here has a catch for you" + (baitOn ? ", and none of them can take bait you carry" : "") + ".\n" + CrabPotList();
                yield break;
            }
        }

        var before = Snapshot();
        c.Progress = () => Diff(before);
        var lines = new List<string>();
        int collected = 0, baited = 0;
        string stop = "";

        foreach (var t in targets)
        {
            if (Game1.activeClickableMenu != null) { stop = "a menu or dialogue opened"; break; }
            if (Loc != loc) { stop = "you left the map"; break; }
            var at = $"({t.X},{t.Y})";
            if (!loc.Objects.TryGetValue(t.ToVector2(), out var found) || found is not CrabPot pot)
            {
                lines.Add($"- {at} no crab pot here");
                continue;
            }
            var view = CrabPotViewOf(pot);
            var head = $"- {at} {CrabPotRules.Whose(view.Owner, me, CrabPotOwnerName)}: ";
            if (view.State != CrabPotState.Catch && !(view.State == CrabPotState.NeedsBait && baitOn))
            {
                lines.Add(head + "left alone, " + CrabPotRules.Describe(view));
                continue;
            }
            if (view.State == CrabPotState.NeedsBait && CrabPotBaitSlot(baitName) < 0)
            {
                lines.Add(head + "empty, and you have no bait left");
                continue;
            }

            var walk = new CallContext();
            yield return WalkBeside(t, walk);
            if (!walk.Ok)
            {
                lines.Add(head + "skipped, " + walk.Result);
                continue;
            }
            if (Loc != loc) { stop = "you left the map"; break; }
            // the walk took game time: someone else may have emptied it, or pulled the pot out
            if (!loc.Objects.TryGetValue(t.ToVector2(), out found) || !ReferenceEquals(found, pot))
            {
                lines.Add(head + "the pot was gone when you got there");
                continue;
            }

            var did = new List<string>();
            var held = pot.heldObject.Value;
            if (held != null && pot.readyForHarvest.Value)
            {
                if (!P.couldInventoryAcceptThisItem(held))
                    did.Add($"your inventory has no room for the {held.DisplayName}, it stays in the pot");
                else
                {
                    string qid = held.QualifiedItemId, name = held.DisplayName;
                    int had = CountOfId(P.Items, qid);
                    // The game takes the catch only from a pot that shows its full sprite, and a pot learns that sprite when it is
                    // drawn: one this screen has not drawn yet would be treated as an empty pot (which the action button pulls out).
                    pot.tileIndexToShow = CrabPotFullSprite;
                    pot.checkForAction(P, false);
                    yield return Ticks(20);
                    yield return WaitIdle(180);
                    int got = CountOfId(P.Items, qid) - had;
                    if (!loc.Objects.TryGetValue(t.ToVector2(), out var still) || !ReferenceEquals(still, pot))
                    {
                        lines.Add(head + "the pot itself came out of the water (check your inventory, and place it again)");
                        continue;
                    }
                    if (got > 0 && pot.heldObject.Value == null)
                    {
                        collected++;
                        did.Add($"collected {got} x {name}"); // another seat's catch: Ownership's hook on the pot logs the theft
                    }
                    else
                        did.Add($"the {name} could not be collected (the pot still shows: {CrabPotRules.Describe(CrabPotViewOf(pot))})");
                }
            }

            if (baitOn && CrabPotWantsBait(pot))
            {
                var (ok, words) = CrabPotBait(pot, baitName);
                if (ok) baited++;
                did.Add(words);
                yield return Ticks(10);
            }
            lines.Add(head + (did.Count > 0 ? string.Join(", ", did) : "nothing to do, " + CrabPotRules.Describe(CrabPotViewOf(pot))));
        }

        var sb = new StringBuilder($"Crab pots on {loc.Name}: collected {collected} catch{(collected == 1 ? "" : "es")}, put bait in {baited}.");
        foreach (var l in lines)
            sb.Append('\n').Append(l);
        if (stop.Length > 0) sb.Append("\nStopped: ").Append(stop).Append('.');
        if (left > 0) sb.Append($"\n{left} more pot(s) are left for another crab_pots call.");
        var diff = Diff(before);
        if (diff.Length > 0) sb.Append('\n').Append(diff);
        if (collected == 0 && baited == 0)
            c.Fail(sb.ToString());
        else
            c.Result = sb.ToString();
    }

    /// <summary>
    /// action=place: put the crab pots the farmer carries into water that can hold one (the nearest spots, or the tiles
    /// named), through the same call as the place tool, and bait each one.
    /// </summary>
    private static IEnumerator CrabPotPlace(JsonElement a, CallContext c, bool baitOn, string baitName)
    {
        var loc = Loc;
        string me = Rt.Log.Player;
        int have = CountOfId(P.Items, CrabPotId);
        if (have == 0)
        {
            c.Fail(Reasons.NoItem, "You carry no Crab Pot. Craft one (craft, from Fishing level 3) or buy one from Willy.");
            yield break;
        }
        int count = Math.Clamp(I(a, "count", have), 1, Math.Min(have, 10));
        var named = TileList(a, "tiles");
        var targets = named.Count > 0 ? named.Take(count).ToList() : CrabPotSpots(loc, count);
        if (targets.Count == 0)
        {
            c.Fail(Reasons.NotHere, $"No water within {CrabPotSpotRadius} tiles can hold a crab pot and be reached ({CrabPotWaterRule}). Go nearer to the sea, a river or a pond.");
            yield break;
        }

        var before = Snapshot();
        c.Progress = () => Diff(before);
        var lines = new List<string>();
        int placed = 0, baited = 0;
        string stop = "";
        foreach (var t in targets)
        {
            if (Game1.activeClickableMenu != null) { stop = "a menu or dialogue opened"; break; }
            if (Loc != loc) { stop = "you left the map"; break; }
            var head = $"- ({t.X},{t.Y}) ";
            if (loc.Objects.TryGetValue(t.ToVector2(), out var there))
            {
                lines.Add(head + $"already has {there.DisplayName}");
                continue;
            }
            if (!CrabPot.IsValidCrabPotLocationTile(loc, t.X, t.Y))
            {
                lines.Add(head + "cannot hold a pot: " + CrabPotWaterRule);
                continue;
            }
            var walk = new CallContext();
            yield return WalkBeside(t, walk);
            if (!walk.Ok)
            {
                lines.Add(head + "skipped, " + walk.Result);
                continue;
            }
            if (Loc != loc) { stop = "you left the map"; break; }

            int slot = -1;
            for (int i = 0; i < P.Items.Count; i++)
                if (P.Items[i]?.QualifiedItemId == CrabPotId) { slot = i; break; }
            if (slot < 0) { stop = "no Crab Pot left"; break; }
            P.CurrentToolIndex = slot;
            int had = CountOfId(P.Items, CrabPotId);
            Utility.tryToPlaceItem(loc, (SObject)P.Items[slot], t.X * 64 + 32, t.Y * 64 + 32);
            yield return Ticks(8);
            if (CountOfId(P.Items, CrabPotId) >= had || !loc.Objects.TryGetValue(t.ToVector2(), out var put) || put is not CrabPot pot)
            {
                lines.Add(head + "the pot could not be put down here");
                continue;
            }
            Ownership.ClaimPlaced(pot, me);
            placed++;
            var did = "placed";
            if (baitOn && CrabPotWantsBait(pot))
            {
                var (ok, words) = CrabPotBait(pot, baitName);
                if (ok) baited++;
                did += ", " + words;
            }
            lines.Add(head + did);
        }

        var sb = new StringBuilder($"Crab pots on {loc.Name}: placed {placed}, put bait in {baited}.");
        foreach (var l in lines)
            sb.Append('\n').Append(l);
        if (stop.Length > 0) sb.Append("\nStopped: ").Append(stop).Append('.');
        if (placed > baited && baitOn) sb.Append("\nA pot without bait catches nothing: bring bait and run crab_pots(action=\"check\").");
        var diff = Diff(before);
        if (diff.Length > 0) sb.Append('\n').Append(diff);
        if (placed == 0)
            c.Fail(Reasons.NotHere, sb.ToString());
        else
            c.Result = sb.ToString();
    }

    /// <summary>
    /// Walk next to a tile and face it, as <see cref="WalkAdjacent"/>, but a corner counts too: the action button reaches the
    /// eight tiles around the farmer, and a pot in a bend of the shore may have no straight neighbour to stand on (or another
    /// farmer stands on the only one). Used by crab_pots and by interact.
    /// </summary>
    private static IEnumerator WalkBeside(Point target, CallContext c)
    {
        var straight = new CallContext();
        yield return WalkAdjacent(target, straight);
        if (straight.Ok) yield break;

        var loc = Loc;
        var me = P.TilePoint;
        Point? best = null;
        int bestLen = int.MaxValue;
        foreach (var d in Diagonals)
        {
            var n = new Point(target.X + d.X, target.Y + d.Y);
            if (n == me) { best = n; bestLen = 0; break; }
            if (!Pathfinder.IsWalkable(loc, n.X, n.Y) || FarmerOn(loc, n)) continue;
            var path = new Pathfinder().FindPath(loc, me.ToVector2(), n.ToVector2());
            if (path != null && path.Count < bestLen) { best = n; bestLen = path.Count; }
        }
        if (best == null)
        {
            c.Fail(straight.Reason ?? Reasons.NoPath, straight.Result);
            yield break;
        }
        if (best.Value != me)
        {
            yield return WalkTo(best.Value, c);
            if (!c.Ok) yield break;
        }
        Face(target);
    }
}
