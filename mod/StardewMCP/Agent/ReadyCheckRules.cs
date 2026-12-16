using System.Collections.Generic;
using System.Linq;

namespace StardewMCP.Agent;

/// <summary>
/// Which farmers a co-op ready check waits for, so the camera seat never holds one up. A ready check that the game opens
/// without naming farmers waits for everyone online, the parked camera farmer too, and the camera never answers: with it
/// counted nobody got into the Egg Festival on Season 1 day 13 (3/4 ready). The checks the game can open (1.6, read from
/// its code and its festival and wedding data):
///   * <c>sleep</c>: bed, and the 2:00 AM pass-out;
///   * <c>festivalStart</c> at a festival's gate, <c>festivalEnd</c> on leaving (the leave box, or the festival's own
///     <c>waitForOtherPlayers festivalEnd</c>), <c>startContest</c> / <c>endContest</c> (Egg Festival, Festival of Ice);
///   * <c>weddingEnd&lt;farmer id&gt;</c> at the end of a wedding, <c>MainEvent_&lt;festival&gt;</c> (dedicated host only);
///   * <c>start_movie_&lt;showing&gt;</c>: the game names the farmers who bought a ticket;
///   * <c>wakeup</c> and <c>ready_for_save</c> during the night: every screen answers them by itself, the camera's too,
///     and the save needs every farmer, so they are left as the game has them.
/// Game-free (unit tests); <see cref="Bedtime"/> applies it on the host every second.
/// </summary>
public static class ReadyCheckRules
{
    /// <summary>Checks the game answers by itself on every screen during the night; the save needs every farmer in them.</summary>
    public static readonly IReadOnlyList<string> NightChecks = new[] { "wakeup", "ready_for_save" };

    /// <summary>
    /// The farmers <paramref name="check"/> should wait for, or null to leave it as it is.
    /// <paramref name="gameRequired"/> is who it waits for now (empty: everyone online). <paramref name="everyone"/>: the check
    /// means "everyone online" (the game gave no list, or the list is the one written here for it), so it becomes everyone but
    /// the camera and follows farmers who come online later. Otherwise the list is the game's own (the movie's ticket holders):
    /// it keeps its farmers and only loses the camera.
    /// </summary>
    public static HashSet<long>? Required(string check, IReadOnlyCollection<long> gameRequired, bool everyone,
                                         IReadOnlyCollection<long> online, IReadOnlyCollection<long> cameras)
    {
        if (NightChecks.Contains(check) || cameras.Count == 0)
            return null;
        var want = gameRequired.Count == 0 || everyone
            ? online.Where(id => !cameras.Contains(id)).ToHashSet()
            : gameRequired.Where(id => !cameras.Contains(id)).ToHashSet();
        if (want.Count == 0 || want.SetEquals(gameRequired))
            return null; // only the camera is there, or nothing changes
        return want;
    }
}

/// <summary>
/// What was written into each open ready check and whether it stood for "everyone online", by check object (a new day makes
/// new ones), so a list written here is told from the game's own on the next tick. Without the second part the movie's
/// ticket holders, once the camera was taken out, became everyone online on the next tick (review of PR #98).
/// Game-free (unit tests); <see cref="Bedtime"/> keeps one on the host.
/// </summary>
public sealed class ReadyCheckBook
{
    private readonly Dictionary<object, (HashSet<long> ids, bool everyone)> _wrote = new(ReferenceEqualityComparer.Instance);

    /// <summary>Forget the checks that are no longer open.</summary>
    public void KeepOnly(IEnumerable<object> open)
    {
        var keep = new HashSet<object>(open, ReferenceEqualityComparer.Instance);
        foreach (var gone in _wrote.Keys.Where(k => !keep.Contains(k)).ToList())
            _wrote.Remove(gone);
    }

    /// <summary>The farmers to write into <paramref name="check"/> this tick, or null; <paramref name="everyone"/> is what to
    /// pass to <see cref="Wrote"/> with them.</summary>
    public HashSet<long>? Next(object check, string name, IReadOnlyCollection<long> gameRequired,
                               IReadOnlyCollection<long> online, IReadOnlyCollection<long> cameras, out bool everyone)
    {
        bool ours = _wrote.TryGetValue(check, out var w) && w.ids.SetEquals(gameRequired); // the game did not rewrite it since
        everyone = gameRequired.Count == 0 || ours && w.everyone;
        return ReadyCheckRules.Required(name, gameRequired, everyone, online, cameras);
    }

    /// <summary><paramref name="ids"/> were written into <paramref name="check"/> (the object the game holds after the write).</summary>
    public void Wrote(object check, HashSet<long> ids, bool everyone) => _wrote[check] = (ids, everyone);
}
