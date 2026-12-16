using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace StardewMCP.Agent;

/// <summary>
/// Whether an MCP client is attached to a seat right now, as far as the mod can tell. Only an attached seat holds the world
/// while it thinks (<see cref="WorldClock"/>); <see cref="PlayerSlot.Connected"/> ("an AI has played this seat", read by the
/// stats, the bedtime warning, heart events and naming) is a different thing and is not changed here.
/// A request attaches the seat. It is detached when its client ends the MCP session (DELETE; with a call still being answered
/// it waits for that call to end), or when the answer to its newest request could not be written because the client is gone.
/// Before, a seat counted as attached for good after its first call: a sleeper whose session had ended was called out of bed
/// and held everyone for the 300 s think timeout (Season 1 day 3, 20:20). A client killed while it thinks (no call in flight,
/// no DELETE) cannot be seen from here; the runner releases such a seat (POST /api/release_freeze).
/// Game-free so the unit tests compile it; thread-safe (the HTTP threads and the game thread both use it).
/// </summary>
public sealed class SeatContact
{
    private readonly object _lock = new();
    private long _ticket, _endAt = -1;
    private int _inFlight;
    private bool _attached;

    /// <summary>A client is attached. A built-in brain sets it through <see cref="Mark"/>.</summary>
    public bool Attached
    {
        get { lock (_lock) return _attached; }
    }

    /// <summary>Contact that is not an HTTP request (the built-in brain): attached. HTTP clients attach only in <see cref="Begin"/>.</summary>
    public void Mark()
    {
        lock (_lock) _attached = true;
    }

    /// <summary>The built-in brain stopped or crashed: no longer attached until it, or a client, makes contact again.</summary>
    public void Detach()
    {
        lock (_lock)
        {
            _attached = false;
            _endAt = -1;
        }
    }

    /// <summary>A request from the seat's client arrived: attached. Returns the request's ticket for <see cref="Finish"/>.</summary>
    public long Begin()
    {
        lock (_lock)
        {
            _attached = true;
            _inFlight++;
            _endAt = -1; // a request after a DELETE: the client is still there
            return ++_ticket;
        }
    }

    /// <summary>
    /// The request with <paramref name="ticket"/> is over; <paramref name="delivered"/> false when its answer could not be written
    /// (the client had gone). That detaches the seat unless a newer request arrived meanwhile, and so does a DELETE that waited
    /// for this request. True when it detached the seat.
    /// </summary>
    public bool Finish(long ticket, bool delivered)
    {
        lock (_lock)
        {
            _inFlight = Math.Max(0, _inFlight - 1);
            if (!_attached) return false;
            bool lost = !delivered && ticket == _ticket;
            bool ended = _inFlight == 0 && _endAt == _ticket;
            if (!lost && !ended) return false;
            _attached = false;
            _endAt = -1;
            return true;
        }
    }

    /// <summary>The client ended its MCP session (DELETE). Detaches now, or once the calls still being answered are over. True when it detached now.</summary>
    public bool Ended()
    {
        lock (_lock)
        {
            if (!_attached) return false;
            if (_inFlight > 0)
            {
                _endAt = _ticket;
                return false;
            }
            _attached = false;
            return true;
        }
    }
}

/// <summary>Writing an MCP reply, and telling a client that has gone from one that got its answer. Game-free.</summary>
public static class McpTransport
{
    /// <summary>
    /// Send <paramref name="json"/> (null: just the status, no body) and close the response. False only when the connection is
    /// gone under the write (the client stopped waiting): anything that went wrong before the write is not this, and throws.
    /// </summary>
    public static async Task<bool> TrySend(HttpListenerResponse res, int status, string? json, string? sessionId)
    {
        try
        {
            res.StatusCode = status;
            if (json != null)
            {
                if (sessionId != null) res.Headers["Mcp-Session-Id"] = sessionId;
                var bytes = Encoding.UTF8.GetBytes(json);
                res.ContentType = "application/json; charset=utf-8";
                res.ContentLength64 = bytes.Length;
                await res.OutputStream.WriteAsync(bytes);
            }
            res.Close();
            return true;
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
        {
            try { res.Abort(); } catch { /* already gone */ }
            return false;
        }
    }
}
