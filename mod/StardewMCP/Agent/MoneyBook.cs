using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewMCP.Agent;

/// <summary>What moved a farmer's money.</summary>
public enum MoneyWhy
{
    /// <summary>The shipping bin's pay overnight.</summary>
    Shipped,
    /// <summary>Sold to a shop.</summary>
    Sold,
    /// <summary>Paid by another farmer (the pay tool).</summary>
    FromFarmers,
    /// <summary>Any other money in: quests, mail, found money...</summary>
    OtherIncome,
    /// <summary>Seeds and saplings bought in a shop.</summary>
    Seeds,
    /// <summary>A tool or its upgrade bought in a shop (Clint).</summary>
    Tools,
    /// <summary>Everything else bought in a shop, and a shop's fees (geodes, the movie ticket).</summary>
    Shop,
    /// <summary>Robin: farm buildings and house upgrades.</summary>
    Buildings,
    /// <summary>Marnie's animals.</summary>
    Animals,
    /// <summary>Paid to another farmer (the pay tool).</summary>
    ToFarmers,
    /// <summary>Any other money out: the pass-out fee, the hospital, a backpack...</summary>
    OtherSpending
}

/// <summary>Where the farmer was when its money changed.</summary>
/// <param name="Night">The night is running (the shipping bin pays then).</param>
/// <param name="ShopCharge">Inside a shop's charge: above 0 buying, below 0 selling, 0 outside.</param>
/// <param name="Buying">What the shop is selling right now: "seed", "tool" or null.</param>
/// <param name="Tool">The AI tool running on the farmer's seat, or null.</param>
/// <param name="Menu">The open menu's type name, or null.</param>
public readonly record struct MoneyMoment(bool Night = false, int ShopCharge = 0, string? Buying = null, string? Tool = null, string? Menu = null);

/// <summary>
/// One farmer's money over one day, by what moved it. Every change of the farmer's own money is added as it happens
/// (<see cref="MoneyWatch"/>); <see cref="Settle"/> puts what no hook saw (the game's rare direct paths) under "other", so
/// income minus spending is always the change in cash. Season 1: <c>income.earned</c> was the whole farm's total and the
/// narration said ส้ม had the least money because he planned worse, when he had spent it on seeds and owned the most crops.
/// Only a farm with separate wallets has money of each farmer's own: with a shared purse every farmer's money is the farm's,
/// and the game pays the whole shipping bin to the host. The stats file says which (<c>wallets</c>).
/// Game-free (unit tests); each seat's <see cref="DayStats"/> keeps one per day.
/// </summary>
public sealed class MoneyBook
{
    private readonly Dictionary<MoneyWhy, long> _sum = Enum.GetValues<MoneyWhy>().ToDictionary(w => w, _ => 0L);

    public static bool IsIncome(MoneyWhy why) => why <= MoneyWhy.OtherIncome;

    public static MoneyWhy Classify(int delta, MoneyMoment m)
    {
        if (delta > 0)
            return m.Tool == "pay" ? MoneyWhy.FromFarmers
                 : m.Night ? MoneyWhy.Shipped
                 : m.ShopCharge < 0 ? MoneyWhy.Sold
                 : MoneyWhy.OtherIncome;
        if (m.ShopCharge > 0)
            return m.Buying switch { "seed" => MoneyWhy.Seeds, "tool" => MoneyWhy.Tools, _ => MoneyWhy.Shop };
        return m.Tool switch
        {
            "pay" => MoneyWhy.ToFarmers,
            "build" or "upgrade_house" => MoneyWhy.Buildings,
            "buy_animal" => MoneyWhy.Animals,
            "crack_geode" => MoneyWhy.Shop, // Clint's fee, charged by the tool with no shop open
            _ => m.Menu switch
            {
                "CarpenterMenu" => MoneyWhy.Buildings,
                "PurchaseAnimalsMenu" => MoneyWhy.Animals,
                "ShopMenu" => MoneyWhy.Shop,
                _ => MoneyWhy.OtherSpending
            }
        };
    }

    public void Add(int delta, MoneyMoment m)
    {
        if (delta != 0)
            _sum[Classify(delta, m)] += Math.Abs((long)delta);
    }

    public long this[MoneyWhy why] => _sum[why];

    /// <summary>What the farmer made itself: shipping, selling and other income; money paid by farmers is not earned.</summary>
    public long Earned => _sum[MoneyWhy.Shipped] + _sum[MoneyWhy.Sold] + _sum[MoneyWhy.OtherIncome];

    public long In => _sum.Where(kv => IsIncome(kv.Key)).Sum(kv => kv.Value);

    public long Spent => _sum.Where(kv => !IsIncome(kv.Key)).Sum(kv => kv.Value);

    /// <summary>Cash went from <paramref name="start"/> to <paramref name="end"/>: what the hooks did not see goes under other
    /// income or other spending. Only for a farmer's own wallet: a shared purse also moves with the other farmers' changes,
    /// which this farmer's book never sees, so it is not settled and does not add up to the change in cash.</summary>
    public void Settle(long start, long end)
    {
        long unseen = end - start - (In - Spent);
        if (unseen > 0) _sum[MoneyWhy.OtherIncome] += unseen;
        else if (unseen < 0) _sum[MoneyWhy.OtherSpending] += -unseen;
    }

    /// <summary>Income minus spending is the change in cash from <paramref name="start"/> to <paramref name="end"/>: always
    /// after <see cref="Settle"/>; with a shared purse, only by chance.</summary>
    public bool Explains(long start, long end) => In - Spent == end - start;
}

/// <summary>Whether a call of the game's Crop.harvest harvested the plant. It returns true only when the plant is gone:
/// a plant that grows back (strawberry, blueberry, green bean) returns false although it was picked, so harvests and
/// thefts of those were never counted. Game-free (unit tests).</summary>
public static class HarvestRule
{
    /// <param name="readyBefore">The soil held a ripe crop before the call.</param>
    /// <param name="removed">Crop.harvest returned true: the plant is to be removed.</param>
    /// <param name="readyAfter">The crop is still ripe after the call (it gave nothing: full inventory).</param>
    public static bool Took(bool readyBefore, bool removed, bool readyAfter) => readyBefore && (removed || !readyAfter);
}
