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

    /// <summary>
    /// A scene the player has to play a part of with the controls (walk to a spot on the beach, Abigail's arcade game): nobody
    /// would, so it would hang until its time limit. Skipped and told instead, even when heart events play.
    /// </summary>
    public static bool NeedsPlayer(IEnumerable<string>? commands) =>
        commands?.Any(c => c.Trim() is var t && (t.StartsWith("playerControl", StringComparison.OrdinalIgnoreCase) ||
                                                 t.StartsWith("cutscene AbigailGame", StringComparison.OrdinalIgnoreCase))) == true;
}
