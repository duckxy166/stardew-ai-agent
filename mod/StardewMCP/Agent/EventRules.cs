using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewMCP.Agent;

/// <summary>Which cutscenes must play to their end instead of being skipped. No game types, so it is tested without the game.</summary>
public static class EventRules
{
    /// <summary>
    /// The scene of an egg that hatched in an incubator. The animal is only added, and the incubator only emptied, when the
    /// scene's own <c>animalNaming</c> command gets a name: skipped before that, the egg stays ready forever (#111).
    /// </summary>
    public static bool IsHatching(IEnumerable<string>? commands) =>
        commands?.Any(c => c.Trim().Split(' ')[0].Equals("animalNaming", StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>The search for Haley's bracelet on the beach: the one part played with the controls that the mod plays for the farmer.</summary>
    public const string BraceletSearch = "haleyBeach";

    /// <summary>
    /// A scene the player has to play a part of with the controls that the mod does not know: nobody would, so it would hang
    /// until its time limit. Skipped and told instead, even when scenes play.
    /// </summary>
    public static bool NeedsPlayer(IEnumerable<string>? commands) =>
        commands?.Any(c => c.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } a &&
                           a[0].Equals("playerControl", StringComparison.OrdinalIgnoreCase) && (a.Length < 2 || a[1] != BraceletSearch)) == true;

    /// <summary>The arrival by bus: it only plays before a farm's first day and ends by starting that day.</summary>
    public const string Arrival = "60367";

    /// <summary>
    /// The arcade game in Abigail's scene has no AI controls: where it starts (its index, -1 when the scene has none), so it is
    /// replaced and the scene goes on as after a lost try.
    /// </summary>
    public static int ArcadeGame(IReadOnlyList<string>? commands)
    {
        for (int i = 0; i < (commands?.Count ?? 0); i++)
            if (commands![i].Trim().Equals("cutscene AbigailGame", StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>
    /// What Data/Events says of the scene <paramref name="id"/> on its map: whether it is one of the map's own scenes ("id/condition/..."),
    /// and the villager and friendship points it asks for when it is a heart event ("f Abigail 500"). Scenes the game starts
    /// itself (a wedding, waking up at the clinic) are not in there with conditions.
    /// </summary>
    public static (bool Known, string? Npc, int Points) Scene(IEnumerable<string> keys, string id)
    {
        foreach (var key in keys)
        {
            var parts = key.Split('/');
            if (parts.Length < 2 || parts[0].Trim() != id) continue;
            foreach (var pre in parts.Skip(1))
            {
                var t = pre.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (t.Length >= 3 && t[0] == "f" && int.TryParse(t[2], out var points)) return (true, t[1], points);
            }
            return (true, null, 0);
        }
        return (false, null, 0);
    }
}
