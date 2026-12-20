using Xunit;
using StardewMCP.Agent;

namespace StardewMCP.Tests;

public class SeatMapTests
{
    private static SeatMap FourSeats() => new(4);

    [Fact]
    public void The_first_save_seats_screens_1_to_3_as_P2_to_P4()
    {
        var map = FourSeats();
        Assert.Equal(0, map.SeatOf(0));
        Assert.Equal(1, map.SeatOf(1));
        Assert.Equal(2, map.SeatOf(2));
        Assert.Equal(3, map.SeatOf(3));
        Assert.Equal(2, map.SeatOf(2)); // asked again: the same seat
        Assert.Equal(-1, map.FirstFree);
    }

    [Fact]
    public void A_save_loaded_again_seats_the_new_screen_ids_from_P2()
    {
        // 2026-12-20: after a second load in one game process the farmhand screens were 4, 5 and 6. Clamped to the
        // seat range they all became P4, so P2 and P3 never joined and every multi-seat smoke case was skipped.
        var map = FourSeats();
        foreach (int screen in new[] { 1, 2, 3 })
            map.SeatOf(screen);

        map.Clear(); // the host returned to the title screen

        Assert.Equal(1, map.FirstFree);
        Assert.Equal(1, map.SeatOf(4));
        Assert.Equal(2, map.SeatOf(5));
        Assert.Equal(3, map.SeatOf(6));
        Assert.Equal(1, map.SeatOf(4));
    }

    [Fact]
    public void A_closing_screen_that_still_ticks_after_the_reset_does_not_keep_its_seat()
    {
        var map = FourSeats();
        foreach (int screen in new[] { 1, 2, 3 })
            map.SeatOf(screen);
        map.Clear();

        map.SeatOf(2); // an old screen ticks once more before the game removes it
        map.Keep(new[] { 0 }); // the host's next tick: only its own screen is left

        Assert.Equal(1, map.SeatOf(4));
        Assert.Equal(2, map.SeatOf(5));
    }

    [Fact]
    public void A_screen_that_leaves_frees_only_its_own_seat()
    {
        var map = FourSeats();
        foreach (int screen in new[] { 1, 2, 3 })
            map.SeatOf(screen);

        map.Keep(new[] { 0, 1, 3 }); // P3's screen closed

        Assert.Equal(1, map.SeatOf(1));
        Assert.Equal(3, map.SeatOf(3)); // P4 stays P4, it does not slide down
        Assert.Equal(2, map.FirstFree);
        Assert.Equal(2, map.SeatOf(7)); // the screen that joins next is P3
    }

    [Fact]
    public void A_screen_beyond_the_last_seat_gets_none_and_takes_nobody_elses()
    {
        var map = FourSeats();
        foreach (int screen in new[] { 1, 2, 3 })
            map.SeatOf(screen);

        Assert.Equal(-1, map.SeatOf(4));
        Assert.Equal(3, map.SeatOf(3));
    }

    [Fact]
    public void The_host_screen_is_always_P1()
    {
        var map = FourSeats();
        map.Clear();
        map.Keep(new int[0]);
        Assert.Equal(0, map.SeatOf(0));
    }
}
