using System;
using System.Collections.Generic;

namespace StardewMCP.Agent;

/// <summary>
/// One seat's "say why before something new" rule (user 2026-12-03): the first action of a new task, an action whose tool
/// differs from the seat's previous action, is refused until the seat has called <c>think</c> since that previous action.
/// The same work again (another harvest after a harvest) needs no new thought, and observations (instant tools: look,
/// status, say, think itself...) are never held. The viewers read every decision and its reason in the thought box: before
/// this, Claude seats called think about once a day while the others did 15-25 times.
/// Game-free so the unit tests compile it; each seat's <see cref="AgentRuntime"/> owns one.
/// </summary>
public sealed class ThinkGate
{
    /// <summary>Actions that answer something the game put in front of the farmer, not a choice of what to do next.</summary>
    private static readonly HashSet<string> Answers = new(StringComparer.Ordinal) { "respond", "close_menu", "menu" };

    private string? _lastAction;
    private bool _thought;
    private int _day = -1;

    /// <summary>Off by config (<c>ThinkBeforeNewTask</c>): nothing is ever refused.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The seat called think: its next action may start something new.</summary>
    public void Thought() => _thought = true;

    /// <summary>
    /// Before an action (not an instant call) starts: true, with the text to fail it with, when it begins a new task without a
    /// think since the previous action. <paramref name="day"/> is the farm day: the first action of each day is a new task.
    /// An action that runs (not refused) becomes the previous action and uses up the thought.
    /// </summary>
    public bool Refuse(string tool, int day, out string text)
    {
        text = "";
        if (!Enabled || Answers.Contains(tool))
            return false;
        if (day != _day)
        {
            _day = day;
            _lastAction = null;
        }
        bool newTask = _lastAction != tool;
        if (newTask && !_thought)
        {
            text = "Not started: before something new, call think and say what you decided to do and why " +
                   $"(in your own words, 2-4 full sentences: what you notice, how you feel, what you decide and why), then call {tool} again. " +
                   (_lastAction == null
                       ? "This is your first action of the day."
                       : $"Doing the same thing again ({_lastAction} after {_lastAction}) needs no new think.");
            return true;
        }
        _lastAction = tool;
        _thought = false;
        return false;
    }

    /// <summary>A new save: forget the previous action and thought.</summary>
    public void Reset()
    {
        _lastAction = null;
        _thought = false;
        _day = -1;
    }
}
