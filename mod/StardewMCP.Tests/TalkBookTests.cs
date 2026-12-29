using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

public class TalkBookTests
{
    [Fact]
    public void The_same_line_again_means_they_repeat_themselves_on_that_map_today()
    {
        var book = new TalkBook();
        Assert.False(book.Hear(3, "Gus", "Saloon", "Welcome!"));
        Assert.False(book.Repeats(3, "Gus", "Saloon"));
        Assert.False(book.Hear(3, "Pam", "Saloon", "Welcome!")); // another villager's words
        Assert.True(book.Hear(3, "Gus", "Saloon", "Welcome!"));
        Assert.True(book.Repeats(3, "Gus", "Saloon"));
        Assert.False(book.Repeats(3, "Gus", "Town"));
        Assert.False(book.Repeats(4, "Gus", "Saloon")); // a new day
        Assert.False(book.Hear(4, "Gus", "Saloon", "Welcome!"));
    }

    [Fact]
    public void Another_save_starts_clean()
    {
        var book = new TalkBook();
        book.Hear(1, "Gus", "Saloon", "Hi");
        book.Clear();
        Assert.False(book.Hear(1, "Gus", "Saloon", "Hi"));
    }
}
