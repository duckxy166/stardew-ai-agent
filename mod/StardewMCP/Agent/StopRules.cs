using System;
using System.Collections.Generic;

namespace StardewMCP.Agent;

/// <summary>What the game looks like at the moment a running action might be stopped; <see cref="Perception"/> reads it from the game.</summary>
/// <param name="MenuOpen">A menu or dialogue box is open on the farmer's screen.</param>
/// <param name="EventUp">An event plays: a cutscene, or a festival (its whole day is an event).</param>
/// <param name="FestivalFreeTime">A festival in which the farmer can walk about now (not Lewis's speech or another scripted part).</param>
/// <param name="FishWaiting">The fish tool's line is in the water and nothing has bitten (no nibble, no hook, no minigame).</param>
public readonly record struct StopScene(bool MenuOpen = false, bool Warping = false, bool Fading = false, bool NewDay = false,
                                        bool EventUp = false, bool FestivalFreeTime = false, bool UsingTool = false, bool InBed = false,
                                        bool Walking = false, bool OnAnotherFarmer = false, bool FishWaiting = false);

/// <summary>
/// Which running actions an interrupt (a mention, a gift...) or the client's deadline may stop, and when: only where nothing is
/// half done. Game-free so the unit tests compile it.
/// </summary>
public static class StopRules
{
    /// <summary>
    /// Tools that may be stopped: a wait at any time, a rest once in bed, go_to_bed only while it waits in bed for the others
    /// (the game lets a sleeper cancel then), fish while its line waits for a bite (Season 1: a farmer fishing could not answer
    /// a call until every cast was done), the others while the farmer walks.
    /// </summary>
    public static readonly IReadOnlySet<string> Stoppable = new HashSet<string>(StringComparer.Ordinal)
    {
        "walk_to", "travel_to", "wait", "rest", "go_to_bed", "use_tool", "plant", "harvest", "interact", "talk_to", "ship", "fish"
    };

    /// <summary>
    /// Whether <paramref name="tool"/> may be stopped now with nothing half done: never mid-swing, in a menu (but a sleeper's
    /// ready check), during a warp, fade or cutscene. A festival is an event from start to end: a wait there stops in the
    /// festival's free time (Season 1 day 13: a farmer waiting at the Egg Festival could not be called to the egg hunt).
    /// go_to_bed's walk home is stopped only for a client deadline (<paramref name="bedWalk"/>), never by an event.
    /// </summary>
    public static bool SafeToStop(string tool, bool asleep, bool bedWalk, StopScene s)
    {
        if (!Stoppable.Contains(tool) || (tool == "go_to_bed" && !asleep && !bedWalk)) return false;
        bool cutscene = s.EventUp && !(tool == "wait" && s.FestivalFreeTime);
        if ((s.MenuOpen && !asleep) || s.Warping || s.Fading || s.NewDay || cutscene)
            return false;
        // the line is in the water and nothing bit: pulling it in loses nothing (never once a fish nibbles or the minigame runs)
        if (tool == "fish" && s.FishWaiting) return true;
        if (s.UsingTool) return false;
        if (asleep || tool == "wait" || (tool == "rest" && s.InBed)) return true;
        // farmers don't collide: stopping on another's tile stacks them, so the walk goes on to the next free tile first
        return s.Walking && !s.OnAnotherFarmer;
    }
}

/// <summary>What a festival is doing, as a wait sees it: whether one is on, which script runs, and whether the farmer can move.</summary>
/// <param name="Script">Tells the festival's scripts apart: the set-up with its free time, then the main event Lewis starts.</param>
/// <param name="ControlId">The game's id of the part the farmer plays ("eggFestival" for the free time, "eggHunt" for the hunt).</param>
public readonly record struct FestivalPhase(bool On, string Script, bool Control, string? ControlId)
{
    public static readonly FestivalPhase None = new(false, "", false, null);

    /// <summary>The festival's free time or another part the farmer plays (it can move): a wait there may be stopped.</summary>
    public bool FreeTime => On && Control;

    /// <summary>
    /// From the game: an event is up (<paramref name="eventUp"/>) and it is a festival, its id and the identity of its running
    /// script (the main event's script replaces the set-up's when Lewis starts it), and whether the farmer can move
    /// (Event.playerControlSequence, with its id). Anything but a festival is <see cref="None"/>.
    /// </summary>
    public static FestivalPhase Of(bool eventUp, bool isFestival, string id, int scriptIdentity, bool control, string? controlId) =>
        eventUp && isFestival ? new FestivalPhase(true, $"{id}#{scriptIdentity}", control, controlId) : None;
}

/// <summary>
/// A wait at a festival. The festival's clock stands still from start to end, so a wait counted in game minutes never ended:
/// on Season 1 day 13 เขียว's 10 minutes at 9:50 ran through the whole egg hunt and ended at 22:00, when the festival was over
/// (0 eggs). Here a wait ends when the festival moves on to a part the farmer can play (Lewis's speech is over and the contest
/// starts, or the festival ends), or after the real time those game minutes would take while the world runs.
/// Game-free so the unit tests compile it.
/// </summary>
public sealed class FestivalWait
{
    private readonly FestivalPhase _start;
    private readonly int _limitTicks;
    private int _ran;

    /// <param name="msPerTenMinutes">Real milliseconds a running game takes for ten game minutes (the game's 7000).</param>
    public FestivalWait(FestivalPhase start, int minutes, int msPerTenMinutes, int ticksPerSecond = 60)
    {
        _start = start;
        _limitTicks = (int)Math.Max(1, (long)minutes * msPerTenMinutes * ticksPerSecond / 10 / 1000);
    }

    /// <summary>A game tick spent on something else (listening through a line of Lewis's speech): it counts if the world ran.</summary>
    public void Ran(bool worldRunning)
    {
        if (worldRunning) _ran++;
    }

    /// <summary>One game tick of the wait (<paramref name="worldRunning"/>: not frozen). Null to wait on, else why the wait ends.</summary>
    public string? Tick(FestivalPhase now, bool worldRunning)
    {
        if (!now.On) return "the festival is over";
        if (now.Control && (now.Script != _start.Script || now.ControlId != _start.ControlId || !_start.Control))
            return now.ControlId == "eggHunt" ? "the egg hunt has started" : "the festival moved on and you can move again";
        if (worldRunning && ++_ran >= _limitTicks)
            return "the time you meant to wait has passed (the festival's clock stands still)";
        return null;
    }
}
