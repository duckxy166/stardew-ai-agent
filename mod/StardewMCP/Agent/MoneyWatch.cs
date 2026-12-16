using HarmonyLib;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Tools;
using SObject = StardewValley.Object;

namespace StardewMCP.Agent;

/// <summary>
/// Sees every change of a farmer's own money as it happens (Farmer.Money's setter, which the game only lets the farmer's
/// own screen call) and adds it to that seat's <see cref="DayStats"/> with what moved it: the shipping bin overnight, a
/// shop's charge and what it sells, the AI tool running, the open menu. The game's few other paths (a wallet changed
/// from outside) are settled from the cash at the end of the day (<see cref="MoneyBook.Settle"/>).
/// </summary>
public static class MoneyWatch
{
    /// <summary>The amount of the shop charge running now (above 0 buying, below 0 selling), 0 outside one. Game thread.</summary>
    private static int _charge;

    /// <summary>What the shop is selling right now: "seed", "tool" or null.</summary>
    private static string? _buying;

    public static void Apply(IManifest manifest)
    {
        var harmony = new Harmony(manifest.UniqueID + ".money");
        harmony.Patch(AccessTools.PropertySetter(typeof(Farmer), nameof(Farmer.Money)),
            prefix: new HarmonyMethod(typeof(MoneyWatch), nameof(SetMoney_Prefix)),
            postfix: new HarmonyMethod(typeof(MoneyWatch), nameof(SetMoney_Postfix)));
        harmony.Patch(AccessTools.Method(typeof(ShopMenu), nameof(ShopMenu.chargePlayer)),
            prefix: new HarmonyMethod(typeof(MoneyWatch), nameof(Charge_Prefix)),
            finalizer: new HarmonyMethod(typeof(MoneyWatch), nameof(Charge_Finalizer)));
        harmony.Patch(AccessTools.Method(typeof(ShopMenu), "tryToPurchaseItem"),
            prefix: new HarmonyMethod(typeof(MoneyWatch), nameof(Purchase_Prefix)),
            finalizer: new HarmonyMethod(typeof(MoneyWatch), nameof(Purchase_Finalizer)));
    }

    /// <summary>Money given to <paramref name="to"/> from outside its own screen (the pay tool): the setter never sees it.</summary>
    public static void Received(PlayerSlot to, int amount) =>
        to.Runtime.Stats.MoneyChanged(amount, new MoneyMoment(Tool: "pay"));

    private static void SetMoney_Prefix(Farmer __instance, out int __state) => __state = __instance.Money;

    private static void SetMoney_Postfix(Farmer __instance, int __state)
    {
        int delta = __instance.Money - __state;
        var seat = Players.Current;
        if (delta == 0 || seat.Role != SeatRole.Ai || !ReferenceEquals(__instance, Game1.player))
            return;
        seat.Runtime.Stats.MoneyChanged(delta, new MoneyMoment(
            Night: Game1.newDay,
            ShopCharge: _charge,
            Buying: _buying,
            Tool: seat.Runtime.Running.Name, // not CurrentTool: that is the action lane only, and pay is instant
            Menu: Game1.activeClickableMenu?.GetType().Name));
    }

    private static void Charge_Prefix(int amount) => _charge = amount;

    private static System.Exception? Charge_Finalizer(System.Exception? __exception)
    {
        _charge = 0;
        return __exception;
    }

    private static void Purchase_Prefix(ISalable item) =>
        _buying = item switch
        {
            SObject { Category: SObject.SeedsCategory } => "seed",
            Tool => "tool",
            _ => null
        };

    private static System.Exception? Purchase_Finalizer(System.Exception? __exception)
    {
        _buying = null;
        return __exception;
    }
}
