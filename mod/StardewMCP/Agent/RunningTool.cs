using System;

namespace StardewMCP.Agent;

/// <summary>
/// The tool whose code is running right now on a seat, in whichever lane: <see cref="AgentRuntime.CurrentTool"/> only sees
/// the action lane, so money moved by an instant tool (pay) was booked under the action running beside it, or under
/// nothing (review of PR #98). Each lane enters it around the steps of its call. Game-free (unit tests).
/// </summary>
public sealed class RunningTool
{
    public string? Name { get; private set; }

    /// <summary>Marks <paramref name="tool"/> as running until the returned scope is disposed; scopes nest.</summary>
    public Scope Enter(string tool)
    {
        var outer = Name;
        Name = tool;
        return new Scope(this, outer);
    }

    public readonly struct Scope : IDisposable
    {
        private readonly RunningTool _owner;
        private readonly string? _outer;

        internal Scope(RunningTool owner, string? outer)
        {
            _owner = owner;
            _outer = outer;
        }

        public void Dispose() => _owner.Name = _outer;
    }
}
