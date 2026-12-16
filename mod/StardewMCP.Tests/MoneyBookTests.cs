using Xunit;
using StardewMCP.Agent;

namespace StardewMCP.Tests;

public class MoneyBookTests
{
    private static readonly MoneyMoment Night = new(Night: true);
    private static readonly MoneyMoment BuySeeds = new(ShopCharge: 200, Buying: "seed", Menu: "ShopMenu");
    private static readonly MoneyMoment SellInShop = new(ShopCharge: -120, Menu: "ShopMenu");

    [Fact]
    public void Each_farmer_has_its_own_income_and_spending()
    {
        // Season 1: income.earned was the farm's total for everyone, so the farmer who spent his money on seeds looked
        // like the one who earned least. ส้ม buys seeds, ฟ้า ships, เขียว sells to Pierre: three different books.
        var som = new MoneyBook();
        som.Add(-500, BuySeeds);
        var fah = new MoneyBook();
        fah.Add(300, Night);
        var khiao = new MoneyBook();
        khiao.Add(120, SellInShop);

        Assert.Equal(0, som.Earned);
        Assert.Equal(500, som[MoneyWhy.Seeds]);
        Assert.Equal(500, som.Spent);
        Assert.Equal(300, fah.Earned);
        Assert.Equal(300, fah[MoneyWhy.Shipped]);
        Assert.Equal(120, khiao[MoneyWhy.Sold]);
        Assert.Equal(0, khiao[MoneyWhy.Shipped]);
    }

    [Theory]
    [InlineData(-200, false, 200, "seed", null, null, MoneyWhy.Seeds)]
    [InlineData(-2000, false, 2000, "tool", null, "ShopMenu", MoneyWhy.Tools)]
    [InlineData(-50, false, 50, null, null, "ShopMenu", MoneyWhy.Shop)]
    [InlineData(-25, false, 0, null, "crack_geode", "ShopMenu", MoneyWhy.Shop)]
    [InlineData(-4000, false, 0, null, "build", null, MoneyWhy.Buildings)]
    [InlineData(-10000, false, 0, null, "upgrade_house", null, MoneyWhy.Buildings)]
    [InlineData(-4000, false, 0, null, null, "CarpenterMenu", MoneyWhy.Buildings)]
    [InlineData(-800, false, 0, null, "buy_animal", null, MoneyWhy.Animals)]
    [InlineData(-100, false, 0, null, "pay", null, MoneyWhy.ToFarmers)]
    [InlineData(100, false, 0, null, "pay", null, MoneyWhy.FromFarmers)]
    [InlineData(-90, false, 0, null, "go_to_bed", null, MoneyWhy.OtherSpending)]
    [InlineData(750, true, 0, null, "go_to_bed", "ShippingMenu", MoneyWhy.Shipped)]
    [InlineData(60, false, -60, null, "sell", "ShopMenu", MoneyWhy.Sold)]
    [InlineData(500, false, 0, null, "quest", null, MoneyWhy.OtherIncome)]
    public void Each_change_is_put_where_it_came_from(int delta, bool night, int charge, string? buying, string? tool, string? menu, MoneyWhy want) =>
        Assert.Equal(want, MoneyBook.Classify(delta, new MoneyMoment(night, charge, buying, tool, menu)));

    [Fact]
    public void Money_paid_by_another_farmer_is_income_but_not_earned()
    {
        var b = new MoneyBook();
        b.Add(100, new MoneyMoment(Tool: "pay"));
        Assert.Equal(100, b.In);
        Assert.Equal(0, b.Earned);
    }

    [Fact]
    public void Settling_puts_what_no_hook_saw_under_other_so_the_book_matches_the_cash()
    {
        var b = new MoneyBook();
        b.Add(-500, BuySeeds);
        b.Add(300, Night);
        b.Settle(1000, 900); // the hooks saw -200, the cash says -100: 100 came in unseen
        Assert.Equal(100, b[MoneyWhy.OtherIncome]);
        Assert.Equal(900 - 1000, b.In - b.Spent);

        var c = new MoneyBook();
        c.Settle(1000, 900);
        Assert.Equal(100, c[MoneyWhy.OtherSpending]);
        Assert.Equal(0, c.In);
    }

    [Theory]
    [InlineData(true, true, true, true)]    // a plant that is gone (parsnip): the game returns true
    [InlineData(true, false, false, true)]  // a plant that grows back (strawberry): the game returns false, it was picked
    [InlineData(true, false, true, false)]  // full inventory: still ripe, nothing taken
    [InlineData(false, false, false, false)] // not ripe: the call did nothing
    public void A_harvest_is_read_from_the_soil_not_only_from_the_games_answer(bool readyBefore, bool removed, bool readyAfter, bool took) =>
        Assert.Equal(took, HarvestRule.Took(readyBefore, removed, readyAfter));
}
