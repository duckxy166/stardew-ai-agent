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
    /// <paramref name="gameRequired"/> is who it waits for now (empty: everyone online); <paramref name="setByUs"/> says that
    /// list was written here, so it means "everyone but the camera" and follows farmers who come online later. A list the
    /// game wrote itself (the movie's ticket holders) keeps its farmers and only loses the camera.
    /// </summary>
    public static HashSet<long>? Required(string check, IReadOnlyCollection<long> gameRequired, bool setByUs,
                                         IReadOnlyCollection<long> online, IReadOnlyCollection<long> cameras)
    {
        if (NightChecks.Contains(check) || cameras.Count == 0)
            return null;
        var want = gameRequired.Count == 0 || setByUs
            ? online.Where(id => !cameras.Contains(id)).ToHashSet()
            : gameRequired.Where(id => !cameras.Contains(id)).ToHashSet();
        if (want.Count == 0 || want.SetEquals(gameRequired))
            return null; // only the camera is there, or nothing changes
        return want;
    }
}
