using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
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
        Assert.False(seat.Attached);
        var t = seat.Begin();
        Assert.True(seat.Attached);
        Assert.False(seat.Finish(t, delivered: true));
        Assert.True(seat.Attached);
    }

    [Fact]
    public void An_answer_nobody_reads_detaches_the_seat()
    {
        var seat = new SeatContact();
        var bed = seat.Begin(); // go_to_bed, held all night
        Assert.True(seat.Finish(bed, delivered: false)); // the answer goes to a closed connection
        Assert.False(seat.Attached);
        seat.Begin(); // the runner starts a new session: attached again
        Assert.True(seat.Attached);
    }

    [Fact]
    public void A_lost_answer_of_an_older_request_keeps_a_newer_session_attached()
    {
        var seat = new SeatContact();
        var old = seat.Begin();
        var fresh = seat.Begin();
        Assert.False(seat.Finish(old, delivered: false));
        Assert.True(seat.Attached);
        Assert.False(seat.Finish(fresh, delivered: true));
        Assert.True(seat.Attached);
    }

    [Fact]
    public void Ending_the_session_during_a_call_detaches_once_that_call_is_over()
    {
        var seat = new SeatContact();
        var call = seat.Begin();
        Assert.False(seat.Ended()); // a call is still being answered: not yet
        Assert.True(seat.Attached);
        Assert.True(seat.Finish(call, delivered: true)); // now it is over: detached
        Assert.False(seat.Attached);
        Assert.False(seat.Ended());
    }

    [Fact]
    public void A_request_after_the_end_of_a_session_keeps_the_seat_attached()
    {
        var seat = new SeatContact();
        var call = seat.Begin();
        seat.Ended();
        var next = seat.Begin(); // a new session started while the old call ran
        Assert.False(seat.Finish(call, delivered: true));
        Assert.False(seat.Finish(next, delivered: true));
        Assert.True(seat.Attached);
    }

    // CodeRabbit on #101: only a request attaches; an older batch still being dispatched adds no contact
    [Fact]
    public void An_old_request_cannot_attach_a_client_a_newer_one_showed_is_gone()
    {
        var seat = new SeatContact();
        var a = seat.Begin();
        var b = seat.Begin();
        Assert.True(seat.Finish(b, delivered: false)); // the newer answer could not be written: gone
        Assert.False(seat.Finish(a, delivered: false));
        Assert.False(seat.Attached);
    }

    [Fact]
    public void A_stopped_brain_is_detached()
    {
        var seat = new SeatContact();
        seat.Mark();
        seat.Detach();
        Assert.False(seat.Attached);
        seat.Mark();
        Assert.True(seat.Attached);
    }

    [Fact]
    public void The_built_in_brain_attaches_without_http()
    {
        var seat = new SeatContact();
        seat.Mark();
        Assert.True(seat.Attached);
        Assert.True(seat.Ended());
    }

    // ------------------------------------------------------------------ the HTTP side (a real listener on this machine)

    private static (HttpListener listener, int port) Listen()
    {
        for (int attempt = 0; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var l = new HttpListener();
            l.Prefixes.Add($"http://localhost:{port}/");
            try { l.Start(); return (l, port); }
            catch (HttpListenerException) when (attempt < 5) { }
        }
    }

    private static async Task<TcpClient> Post(int port)
    {
        var client = new TcpClient();
        await client.ConnectAsync("localhost", port); // by name: on Linux the "localhost" listener may sit on ::1 only, so 127.0.0.1 was refused (CI, 2026-12-17)
        var body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";
        var req = $"POST /mcp/p1 HTTP/1.1\r\nHost: localhost:{port}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n{body}";
        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(req));
        return client;
    }

    // A client killed with a reply on its way gets a reset: the write fails and the seat is detached. A client that closes
    // cleanly before a small answer is NOT seen (http.sys buffers the write; tried on Windows 11), which is why the runner
    // releases a seat whose session ended (POST /api/release_freeze) instead of relying on this alone.
    [Fact]
    public async Task An_answer_to_a_client_that_stopped_waiting_is_not_delivered()
    {
        var (listener, port) = Listen();
        try
        {
            var client = await Post(port);
            var ctx = await listener.GetContextAsync();
            client.Client.LingerState = new LingerOption(true, 0);
            client.Close(); // the CLI was stopped while its call ran
            await Task.Delay(300);
            var answer = "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"text\":\"" + new string('x', 200_000) + "\"}}";
            Assert.False(await McpTransport.TrySend(ctx.Response, 200, answer, "stardew-p1"));
        }
        finally { listener.Close(); }
    }

    [Fact]
    public async Task An_answer_to_a_waiting_client_is_delivered()
    {
        var (listener, port) = Listen();
        try
        {
            using var client = await Post(port);
            var ctx = await listener.GetContextAsync();
            Assert.True(await McpTransport.TrySend(ctx.Response, 200, "{\"ok\":true}", "stardew-p1"));
            var buf = new byte[4096];
            int n = await client.GetStream().ReadAsync(buf);
            var reply = Encoding.ASCII.GetString(buf, 0, n);
            Assert.Contains("200", reply.Split('\n')[0]);
            Assert.Contains("Mcp-Session-Id: stardew-p1", reply);
        }
        finally { listener.Close(); }
    }
}
