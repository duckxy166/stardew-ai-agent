using System.Text.Json;

namespace StardewMCP.Agent;

internal static class ToolTargetRules
{
    // Invalid values must not silently fall back to ordinary, potentially destructive tool use.
    internal static bool TryUntillOnly(JsonElement args, out bool value)
    {
        value = false;
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("untill_only", out var flag)) return true;
        if (flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return false;
        value = flag.GetBoolean();
        return true;
    }

    /// <summary>Only bare, unoccupied HoeDirt may be un-tilled; the caller verifies the terrain type.</summary>
    internal static bool CanUntill(bool isPickaxe, bool hasCrop, bool hasObject) => isPickaxe && !hasCrop && !hasObject;
}
