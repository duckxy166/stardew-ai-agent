namespace StardewMCP.Agent;

// The part of WorldText that needs no game types, moved here unchanged so the unit tests
// (mod/StardewMCP.Tests) can compile it.
public static partial class WorldText
{
    /// <summary>Game clock (e.g. 1350, or 2600 for 2 AM) as "13:50".</summary>
    public static string FormatTime(int t)
    {
        int h = t / 100, m = t % 100;
        return $"{h:00}:{m:00}";
    }

    public static string DirName(int d) => d switch { 0 => "up", 1 => "right", 2 => "down", 3 => "left", _ => "?" };

    /// <summary>
    /// A mine level as the player sees it: floors 1-120 in the Mines, and floor 1+ in the Skull Cavern where
    /// the game's level 121 is the first Skull Cavern floor (#55).
    /// </summary>
    public static string MineFloorName(int level) =>
        level >= 121 ? $"Skull Cavern floor {level - 120}" : level == 0 ? "Mine entrance" : $"floor {level}";

    /// <summary>Distinguish mine nodes that share the internal object name "Stone"; unknown IDs keep the ordinary rock label.</summary>
    public static string StoneName(string itemId) => itemId switch
    {
        "2" => "Diamond Node", "4" => "Ruby Node", "6" => "Jade Node",
        "8" => "Amethyst Node", "10" => "Topaz Node", "12" => "Emerald Node",
        "14" => "Aquamarine Node", "44" => "Gem Node", "46" => "Mystic Stone",
        "75" => "Geode Node", "76" => "Frozen Geode Node", "77" => "Magma Geode Node",
        "751" or "849" => "Copper Node", "290" or "850" => "Iron Node",
        "764" or "VolcanoGoldNode" => "Gold Node", "765" => "Iridium Node",
        "95" => "Radioactive Node", "819" => "Omni Geode Node", "25" => "Mussel Node",
        "843" or "844" => "Cinder Shard Node", "816" or "817" => "Fossil Node", "818" => "Clay Node",
        "BasicCoalNode0" or "BasicCoalNode1" or "VolcanoCoalNode0" or "VolcanoCoalNode1" => "Coal Node",
        "CalicoEggStone_0" or "CalicoEggStone_1" or "CalicoEggStone_2" => "Calico Egg Node", _ => "Stone"
    };
}
