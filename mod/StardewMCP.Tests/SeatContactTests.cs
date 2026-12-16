using StardewMCP.Agent;
using Xunit;

namespace StardewMCP.Tests;

// Season 1 day 3: เขียว's session had ended in bed; called out of bed at 20:20, the seat held everyone for the 300 s think
// timeout though no AI was left to think. A seat whose client is gone must not hold the world.
public class SeatContactTests
{
    [Fact]
    public void A_seat_is_attached_from_its_first_request()
    {
        var seat = new SeatContact();
        Assert.False(seat.Connected);
        var t = seat.Begin();
        Assert.True(seat.Connected);
        Assert.False(seat.Finish(t, delivered: true));
        Assert.True(seat.Connected);
    }

    [Fact]
    public void An_answer_nobody_reads_detaches_the_seat()
    {
        var seat = new SeatContact();
        var bed = seat.Begin(); // go_to_bed, held all night
        Assert.True(seat.Finish(bed, delivered: false)); // woken: the answer goes to a closed connection
        Assert.False(seat.Connected);

        seat.Begin(); // the runner starts a new session: attached again
        Assert.True(seat.Connected);
    }

    [Fact]
    public void A_lost_answer_of_an_older_request_keeps_a_newer_session_attached()
    {
        var seat = new SeatContact();
        var old = seat.Begin();
        var fresh = seat.Begin();
        Assert.False(seat.Finish(old, delivered: false));
        Assert.True(seat.Connected);
        Assert.False(seat.Finish(fresh, delivered: true));
        Assert.True(seat.Connected);
    }

    [Fact]
    public void Ending_the_session_detaches_only_with_nothing_in_flight()
    {
        var seat = new SeatContact();
        var call = seat.Begin();
        Assert.False(seat.Ended()); // a call is still being answered
        Assert.True(seat.Connected);
        seat.Finish(call, delivered: true);
        Assert.True(seat.Ended());
        Assert.False(seat.Connected);
        Assert.False(seat.Ended()); // already detached
    }
}
