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
    [InlineData(-25, false, 0, null, "crack_geode", null, MoneyWhy.Shop)] // review of #98: the tool charges with no shop open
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

    [Fact]
    public void An_instant_pay_beside_a_running_action_is_booked_as_pay()
    {
        // Review of PR #98: pay is instant (observation lane) and the money hook read the action lane's tool, so the payer's
        // change was booked under the harvest running beside it. Each lane marks its call while it steps it, as
        // AgentRuntime.Lane.Step does; the hook reads whichever is running.
        var running = new RunningTool();
        var book = new MoneyBook();
        using (running.Enter("harvest_all"))
        {
            // the action lane yields; between its steps the observation lane steps pay
        }
        using (running.Enter("pay"))
            book.Add(-100, new MoneyMoment(Tool: running.Name));
        Assert.Null(running.Name); // between steps nothing runs
        using (running.Enter("harvest_all"))
            book.Add(-5, new MoneyMoment(Tool: running.Name)); // anything the action itself spends is not pay
        Assert.Equal(100, book[MoneyWhy.ToFarmers]);
        Assert.Equal(5, book[MoneyWhy.OtherSpending]);
    }

    [Fact]
    public void Running_tool_scopes_nest_and_restore()
    {
        var running = new RunningTool();
        using (running.Enter("farm"))
        {
            using (running.Enter("pay"))
                Assert.Equal("pay", running.Name);
            Assert.Equal("farm", running.Name);
        }
        Assert.Null(running.Name);
    }

    [Fact]
    public void Separate_wallets_are_explained_after_settling_a_shared_purse_is_not()
    {
        // CodeRabbit on #101: with shared wallets the book only sees this farmer's own setter calls and is not settled, so
        // money can fall 1000 -> 900 with no income and no spending. The file says so instead of claiming it adds up.
        var own = new MoneyBook();
        own.Add(-50, new MoneyMoment(ShopCharge: 50, Buying: "seed"));
        Assert.False(own.Explains(1000, 900)); // 50 the hooks did not see
        own.Settle(1000, 900);
        Assert.True(own.Explains(1000, 900));

        var shared = new MoneyBook(); // another farmer spent 100 from the purse: nothing of it reaches this book
        Assert.False(shared.Explains(1000, 900));
        Assert.Equal(0, shared.In);
        Assert.Equal(0, shared.Spent);
    }
}
