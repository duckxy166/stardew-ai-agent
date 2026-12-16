namespace StardewMCP.Agent;

/// <summary>
/// Whether an AI is attached to a seat right now, as far as the mod can tell: only such a seat holds the world while it thinks
/// (<see cref="WorldClock"/>). Any request from the seat's AI attaches it. It is detached when its client ends the MCP session
/// (DELETE) with nothing in flight, or when the answer to its newest request cannot be delivered because the client is gone.
/// Before, a seat stayed attached for good after its first call: a sleeper whose session had ended was called out of bed and
/// held everyone for the 300 s think timeout (Season 1 day 3, 20:20). Game-free so the unit tests compile it; thread-safe
/// (the HTTP threads and the game thread both use it).
/// </summary>
public sealed class SeatContact
{
    private readonly object _lock = new();
    private long _ticket;
    private int _inFlight;
    private bool _connected;

    /// <summary>An AI is attached. Set by any contact; a built-in brain and the debug ops set it themselves.</summary>
    public bool Connected
    {
        get { lock (_lock) return _connected; }
        set { lock (_lock) _connected = value; }
    }

    /// <summary>A request from the seat's AI arrived: it is attached. Returns the request's ticket for <see cref="Finish"/>.</summary>
    public long Begin()
    {
        lock (_lock)
        {
            _connected = true;
            _inFlight++;
            return ++_ticket;
        }
    }

    /// <summary>
    /// The request with <paramref name="ticket"/> is over; <paramref name="delivered"/> false when its answer could not be written
    /// (the client had gone). That detaches the seat, unless a newer request arrived meanwhile. True when it detached it.
    /// </summary>
    public bool Finish(long ticket, bool delivered)
    {
        lock (_lock)
        {
            _inFlight = System.Math.Max(0, _inFlight - 1);
            if (delivered || ticket != _ticket || !_connected) return false;
            _connected = false;
            return true;
        }
    }

    /// <summary>The client ended its MCP session (DELETE). Detaches the seat unless a request is still being answered. True when it did.</summary>
    public bool Ended()
    {
        lock (_lock)
        {
            if (_inFlight > 0 || !_connected) return false;
            _connected = false;
            return true;
        }
    }
}
