using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using StardewModdingAPI;
using StardewValley;

namespace StardewMCP.Agent;

/// <summary>Who sent a tool call. Decides its lane and whether run control may hold or refuse it.</summary>
public enum CallSource
{
    /// <summary>The smoke-test hooks (<c>/api/debug/*</c>): always the action lane, never held or refused by run control.</summary>
    Debug,
    /// <summary>An MCP client on the seat's endpoint (<c>/mcp/pN</c>).</summary>
    Agent,
    /// <summary>The mod's built-in AI for the seat (Agent/Brain).</summary>
    Brain,
    /// <summary>A program reading through the HTTP API on the seat's screen (/api/briefing, /api/relationships): not the AI.</summary>
    Runner
}

/// <summary>
/// A tool call waiting for (or running on) the game thread. Its life: queued, running (<see cref="AgentRuntime.CurrentCall"/>),
/// answered. The answer goes out once, through <see cref="Answer"/>, from whoever ends it: the lane when the coroutine finishes,
/// run control or a client deadline when it never started, <see cref="ReplyDeadline"/> when a sleeper is answered early
/// while go_to_bed keeps running. A running call that was answered early still finishes in its lane, but its later result
/// only goes to the log.
/// </summary>
public class PendingCall
{
    public ToolDef Tool = null!;
    public JsonElement Args;
    /// <summary>Observes only: keeps the world frozen and may answer during the seat's own action.</summary>
    public bool Instant;
    public CallSource Source;
    /// <summary>The save (<see cref="GameSession.Generation"/>) an AI's call was admitted for; a call of an earlier one is dropped.</summary>
    public int Generation;
    /// <summary>Sent by the AI playing the seat (MCP client or built-in brain): <see cref="RunControl"/> holds and refuses these.</summary>
    public bool FromAgent => Source is CallSource.Agent or CallSource.Brain;
    public DateTime Queued = DateTime.UtcNow;
    /// <summary>Completes with the answer. Await it; complete it only through <see cref="Answer"/>.</summary>
    public TaskCompletionSource<(bool ok, string text)> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>Reason code, partial flag and counts of the answer; set together with it by <see cref="Answer"/>.</summary>
    public ToolOutcome? Outcome { get; private set; }

    /// <summary>The caller has its answer (the call may still be running, see the class summary).</summary>
    public bool Answered => Done.Task.IsCompleted;

    /// <summary>Give the caller its answer. Only the first answer counts; false when the call was answered already.</summary>
    public bool Answer(bool ok, string text, ToolOutcome outcome)
    {
        lock (Done)
        {
            if (Done.Task.IsCompleted) return false;
            Outcome = outcome; // before the task completes: the awaiting side reads it right after
            return Done.TrySetResult((ok, text));
        }
    }
}

/// <summary>
/// Runs one seat's tool calls on the game thread as coroutines. Actions run one at a time in
/// order; instant observations (look, status, think...) run in their own lane so they answer
/// even while that seat's own action is running. Freezing the world is <see cref="WorldClock"/>'s job.
/// </summary>
public class AgentRuntime
{
    private readonly IMonitor _monitor;
    private readonly ConcurrentQueue<PendingCall> _actions = new();
    private readonly ConcurrentQueue<PendingCall> _observations = new();
    private readonly Lane _actionLane;
    private readonly Lane _observeLane;
    private int _globalTicks;
    private int _eventTicks;

    public PlayerLog Log { get; }

    /// <summary>This seat's numbers for the day in progress; written as stats_NNN.json when the day rolls over (#25).</summary>
    public DayStats Stats { get; }

    /// <summary>Profession choices (skill, level) waiting for choose_profession, and the game day they were offered.</summary>
    public List<Microsoft.Xna.Framework.Point> PendingProfessions { get; } = new();
    public int PendingProfessionDay { get; set; }
    /// <summary>The choices an earlier night left open were read from the loaded farmer (<see cref="Professions.Recover"/>).</summary>
    public bool ProfessionsRead { get; set; }
    /// <summary>The overnight chooser this AI was asked about (<see cref="Professions.Ask"/>).</summary>
    public Professions.NightChoice? NightChoice { get; set; }
    /// <summary>The night still needs this seat's AI for a profession: /api/state "nightChoice", so a runner does not end its session at the day change.</summary>
    public bool NightNeedsAI { get; private set; }
    /// <summary>choose_profession answered the night's chooser and now sleeps on until the morning, as go_to_bed would.</summary>
    public bool SleepsOn { get; set; }
    /// <summary>Farm day the "too early for bed" note was given (once a day, see go_to_bed).</summary>
    public int EarlyBedDay { get; set; }
    public ModConfig Config { get; }
    public IModHelper Helper { get; }

    /// <summary>The story scenes this seat is in, and friendship milestones (StoryWatcher.cs).</summary>
    public StoryWatcher Story { get; private set; } = new();

    /// <summary>What villagers said to this farmer today (talk_to). See TalkBook.cs.</summary>
    public TalkBook Talks { get; } = new();

    /// <summary>Stuck/loop detector for this seat's calls: repeated failures, no progress. Hints per day: <c>Guard.HintsToday</c>. See LoopGuard.cs.</summary>
    public LoopGuard Guard { get; private set; }

    /// <summary>Holds the first action of a new task until the seat has said why with think. See ThinkGate.cs.</summary>
    public ThinkGate Think { get; } = new();

    /// <summary>Whether go_to_bed needs a new journal: one written after the farmer's last action of the day. See BedJournal.cs.</summary>
    public BedJournal Bed { get; } = new();

    /// <summary>
    /// The running go_to_bed was answered because someone talked to the sleeper (<see cref="Perception"/>): the farmer still lies
    /// ready for the night, and its AI's next action decides (<see cref="SleepRules.BackToSleep"/>). Game thread.
    /// </summary>
    public bool AwakeInBed { get; set; }

    /// <summary>Someone talked to this sleeper and its AI has sent nothing since: /api/state "wokenInBed", the runner relaunches a seat whose session has ended.</summary>
    public volatile bool WakeUnheard;

    /// <summary>What the sleeper was told when someone talked to it (who, and the messages), for /api/state "wake" while <see cref="WakeUnheard"/>.</summary>
    public volatile string? WakeText;

    /// <summary>go_to_bed is ended to lie on in bed: its cleanup leaves the sleep ready check open. Game thread.</summary>
    internal bool StayInBed;

    /// <summary>What the farmer walked past during the running action (forage, spots to dig...). See <see cref="Sightings"/>.</summary>
    public SightLog Sights { get; } = new();

    /// <summary>What the running action took from the other farmers. See <see cref="Perception.TellThefts"/>.</summary>
    public TheftTally Thefts { get; } = new();

    /// <summary>True while an action that lets game time pass is running (or an event plays by itself or fades out, see <see cref="StoryWatcher"/>).</summary>
    public bool ActionRunning => _actionLane.Current is { Instant: false } || Story.Playing || Story.Closing;

    private volatile bool _inDanger, _waitsForScene;
    /// <summary>This seat's next action waits until another AI's story scene is over (<see cref="SceneTurn"/>). Set on the seat's own tick.</summary>
    public bool WaitsForScene => _waitsForScene;

    /// <summary>The seats as <see cref="SceneTurn"/> sees them.</summary>
    internal static SceneSeat[] SceneSeats() => Players.Slots.Select(s =>
        new SceneSeat(s.Role == SeatRole.Ai, s.Role == SeatRole.Human, s.Runtime.Story.Holds, s.Runtime._inDanger)).ToArray();

    private void SeeScenes()
    {
        _inDanger = Context.IsWorldReady && Game1.currentLocation?.characters.Any(n => n is StardewValley.Monsters.Monster { Health: > 0 }) == true;
        _waitsForScene = Context.IsWorldReady &&
                         SceneTurn.Waits(new SceneSeat(Players.Current.Role == SeatRole.Ai, false, Story.Holds, _inDanger), SceneSeats());
    }

    public string? CurrentTool => _actionLane.Current?.Tool.Name;
    /// <summary>The tool whose code runs this moment, in either lane (an instant pay beside a running action); null between steps.</summary>
    public RunningTool Running { get; } = new();
    /// <summary>The call in the action lane (check <see cref="PendingCall.Instant"/>), or null. <see cref="Perception"/> reads it.</summary>
    public PendingCall? CurrentCall => _actionLane.Current;

    /// <summary>
    /// Stop the running action now and give <paramref name="result"/> to the AI as its result (not a failure).
    /// False when no non-instant action is running. Used by <see cref="Perception"/>; any other event source can use it too.
    /// </summary>
    public bool Interrupt(string result) => _actionLane.Interrupt(result);

    /// <summary>go_to_bed is past the day change and waiting for this farmer to wake up (needs the world running).</summary>
    public bool WakingUp => SleepsOn || _actionLane.Current?.Tool.Name == "go_to_bed" && Context.IsWorldReady && Game1.Date.TotalDays > _actionLane.CallStartDay;
    /// <summary>The "reason" the running action was given (what the viewers see), or null when no action runs. Used by the pass-out record.</summary>
    public string? CurrentReason => _actionLane.Current is { Instant: false } c ? AgentTools.Reason(c.Args) : null;

    public AgentRuntime(IModHelper helper, IMonitor monitor, ModConfig config, PlayerLog log)
    {
        Helper = helper;
        _monitor = monitor;
        Config = config;
        Log = log;
        Stats = new DayStats(log);
        _actionLane = new Lane(this, pausable: true);
        _observeLane = new Lane(this, pausable: false);

        Guard = new LoopGuard(config, log, monitor);
        Think.Enabled = config.ThinkBeforeNewTask;
    }

    /// <summary>
    /// Queue a call. Tools marked <see cref="ToolDef.Instant"/> go to the observation lane (they answer even during the
    /// seat's own action), except debug ops: those and everything else wait their turn in the action lane.
    /// </summary>
    public Task<(bool ok, string text)> Enqueue(ToolDef tool, JsonElement args, CallSource source) =>
        EnqueueCall(tool, args, source).Done.Task;

    /// <summary>Like <see cref="Enqueue"/>, but returns the call so the caller can read its <see cref="PendingCall.Outcome"/> after <see cref="PendingCall.Done"/>.</summary>
    public PendingCall EnqueueCall(ToolDef tool, JsonElement args, CallSource source)
    {
        var call = new PendingCall { Tool = tool, Args = args, Instant = tool.Instant || tool.InstantFor?.Invoke(args) == true, Source = source };
        if (call.FromAgent && RunControl.StopNow)
        {
            call.Answer(false, RunControl.StopMessage, new ToolOutcome(false, Reasons.Interrupted, false, null));
            return call;
        }
        if (call.FromAgent)
        {
            WakeUnheard = false; // its AI is there and has seen what woke it (or will, in this call's result)
            if (!GameSession.TryAdmit(out var generation))
            {
                call.Answer(false, NoSaveText, new ToolOutcome(false, Reasons.NotReady, false, null));
                return call;
            }
            call.Generation = generation;
        }
        (source != CallSource.Debug && call.Instant ? _observations : _actions).Enqueue(call);
        return call;
    }

    /// <summary>
    /// The save ended (<see cref="GameSession"/>): answer every waiting and running call so no HTTP request or brain waits on a
    /// farmer that is gone, and forget this seat's per-save memory (loop guard, heart events, sightings, profession offers).
    /// Game thread. The runtime itself stays: seats keep theirs for the next save.
    /// </summary>
    private const string NoSaveText = "No save is loaded (title screen or loading). Wait until the game is loaded, then try again.";

    public void Reset()
    {
        const string text = "The save was closed (back to the title screen). Wait until the game is loaded again.";
        var outcome = new ToolOutcome(false, Reasons.NotReady, false, null);
        _actionLane.Abort(text, outcome);
        _observeLane.Abort(text, outcome);
        foreach (var q in new[] { _actions, _observations })
            while (q.TryDequeue(out var call))
                call.Answer(false, text, outcome);
        Guard = new LoopGuard(Config, Log, _monitor);
        Think.Reset();
        Bed.Reset();
        AwakeInBed = StayInBed = false;
        WakeUnheard = false;
        Story = new StoryWatcher();
        Talks.Clear();
        Sights.Clear();
        Thefts.Clear();
        PendingProfessions.Clear();
        PendingProfessionDay = 0;
        ProfessionsRead = false;
        NightChoice = null;
        NightNeedsAI = SleepsOn = false;
        EarlyBedDay = 0;
        _eventTicks = 0;
    }

    /// <summary>
    /// Answer this seat's AI calls still waiting in the action lane (only those queued at least <paramref name="olderThanSeconds"/>)
    /// with <paramref name="text"/> as a failure; the lane drops them when their turn comes. Game thread. Returns how many.
    /// </summary>
    public int AnswerQueued(string text, double olderThanSeconds = 0)
    {
        int n = 0;
        foreach (var call in _actions)
        {
            if (!call.FromAgent || call.Answered || (DateTime.UtcNow - call.Queued).TotalSeconds < olderThanSeconds)
                continue;
            if (call.Answer(false, text, new ToolOutcome(false, Reasons.NotReady, false, null))) n++;
        }
        return n;
    }

    /// <summary>Called every tick of this seat's screen (UpdateTicked).</summary>
    public void Tick()
    {
        _globalTicks++;
        Professions.Recover(this);
        AutoHandleOverlays();
        PassOut.Tick(this);
        QuestEvents.Tick(this);
        AgentTools.FishingTick(this); // plays an open fishing minigame while this seat runs the fish tool
        SocialTools.Tick(Log.Player);
        ReplyDeadline.Tick(this); // the client's own deadline first, as when it was part of Perception
        Perception.Tick(this);
        Story.Tick(this);
        WorldProgress.Tick(this);
        Romance.Tick(this);
        Stats.Tick();
        NightEvents.Tick(this);
        Sightings.Tick(this);
        SleeperDecides();
        SeeScenes();
        _actionLane.Tick(_actions);
        _observeLane.Tick(_observations);
        NightNeedsAI = Context.IsWorldReady && Professions.NightNeedsAI(this);
    }

    /// <summary>
    /// A sleeper someone talked to (<see cref="AwakeInBed"/>) sent an action, which waits behind its go_to_bed: go_to_bed lies on
    /// in bed, still ready for the night; anything else gets the farmer up first (the ready check's own Cancel). Once the night
    /// has begun it is too late to get up: the calls are answered so they never run on tomorrow's farmer.
    /// </summary>
    private void SleeperDecides()
    {
        if (!AwakeInBed) return;
        if (_actionLane.Current is not { Tool.Name: "go_to_bed", Answered: true })
        {
            AwakeInBed = false;
            return;
        }
        // calls answered while they waited (a deadline refused them) are dropped here as the lane would, or one left at the head
        // would keep every later action from reaching this decision
        while (_actions.TryPeek(out var head) && head.Answered) _actions.TryDequeue(out _);
        if (!_actions.TryPeek(out var next)) return;
        if (!Perception.SleepCheckCancelable())
        {
            if (AnswerQueued("The night began while you lay in bed: you are asleep until the morning.") > 0)
                Log.Add("system", text: "Refused a call sent from bed: the night has begun");
            return;
        }
        StayInBed = SleepRules.BackToSleep(next.Tool.Name);
        AwakeInBed = false;
        _actionLane.Interrupt(StayInBed ? "Lay on in bed." : "Got up.");
    }

    private void AutoHandleOverlays()
    {
        // A person at the keyboard watches their own cutscenes, names their own animals and closes their own menus.
        if (Players.Current.Role == SeatRole.Human) return;
        if (!Context.IsWorldReady && Game1.activeClickableMenu is not StardewValley.Menus.ShippingMenu && Game1.activeClickableMenu is not StardewValley.Menus.LevelUpMenu)
            return;

        if (_globalTicks % 60 == 0)
        {
            switch (Game1.activeClickableMenu)
            {
                case StardewValley.Menus.ShippingMenu sm:
                    AgentTools.ClickShippingOk(sm);
                    break;
                case StardewValley.Menus.LevelUpMenu lm when lm.isActive:
                    if (lm.isProfessionChooser)
                        Professions.WatchNight(lm, this);
                    else
                        lm.okButtonClicked();
                    break;
                case StardewValley.Menus.NamingMenu nm:
                    // Not named here any more (#53): the AI chooses with name(text); NamingTools.cs has the fallbacks.
                    Naming.Observe(this, nm);
                    break;
            }
        }

        if (Game1.eventUp && Game1.CurrentEvent != null && !Game1.CurrentEvent.isFestival)
        {
            _eventTicks++;
            if (Story.OnEvent(this))
            {
                // An event the StoryWatcher plays (a hatched egg; story scenes unless PlayScenes is off): not skipped, not auto-answered.
            }
            else if (_eventTicks == 90)
            {
                Story.Skip(this);
            }
            else if (_eventTicks > 180 && _eventTicks % 60 == 0 && Game1.activeClickableMenu is StardewValley.Menus.DialogueBox db)
            {
                if (db.isQuestion && db.responses?.Length > 0) db.selectedResponse = 0;
                db.receiveLeftClick(0, 0);
            }
        }
        else
        {
            _eventTicks = 0;
            Story.OnNoEvent(this);
        }
    }

    /// <summary>Runs queued calls one at a time, stepping the current coroutine once per tick.</summary>
    private class Lane
    {
        private readonly AgentRuntime _rt;
        private readonly bool _pausable;
        private readonly Stack<IEnumerator> _stack = new();
        private CallContext? _ctx;
        private Stopwatch _watch = new();
        private int _ticksInCall;
        public int CallStartDay { get; private set; }
        /// <summary>This farmer's health on the previous tick of the running action, for the damage interrupt.</summary>
        private int _lastHealth;

        public PendingCall? Current { get; private set; }

        /// <param name="pausable">Action lane: non-instant coroutines hold still while the world is frozen.</param>
        public Lane(AgentRuntime rt, bool pausable)
        {
            _rt = rt;
            _pausable = pausable;
        }

        public void Tick(ConcurrentQueue<PendingCall> queue)
        {
            if (Current == null && !RunControl.ShouldHold(queue) && !WaitsForScene(queue))
                while (queue.TryDequeue(out var next))
                {
                    if (next.Answered) // answered while it waited (AnswerQueued, run control): dropped
                        continue;
                    if (next.FromAgent && next.Generation != GameSession.Generation)
                    {
                        // admitted for a save that has closed since (it slipped in while the reset drained the queue)
                        next.Answer(false, NoSaveText, new ToolOutcome(false, Reasons.NotReady, false, null));
                        continue;
                    }
                    Start(next);
                    break;
                }
            if (Current != null)
                Step();
        }

        /// <summary>An agent's next action waits for another farmer's scene; observations and debug ops don't.</summary>
        private bool WaitsForScene(ConcurrentQueue<PendingCall> queue)
        {
            if (!_pausable || !_rt.WaitsForScene) return false;
            while (queue.TryPeek(out var head))
            {
                if (!head.Answered) return head is { FromAgent: true, Instant: false };
                queue.TryDequeue(out _); // answered while it waited: the one behind it is the next
            }
            return false;
        }

        private void Start(PendingCall call)
        {
            Current = call;
            _ctx = new CallContext();
            _ticksInCall = 0;
            CallStartDay = Context.IsWorldReady ? Game1.Date.TotalDays : 0;
            _lastHealth = Context.IsWorldReady ? Game1.player.health : 0;
            _watch = Stopwatch.StartNew();
            _stack.Clear();
            _rt.Stats.OnCallStart(call.Tool.Name, call.Instant);
            if (!call.Instant) _rt.Sights.Clear(); // a new action has seen nothing yet, even one refused below

            // after a planned session break, no more actions (#30), but a story scene is watched and answered to its end first
            if (!(_rt.Story.Holds && call.Tool.Name == "respond") && SessionBreaks.Refuse(_rt.Log, call, out var breakMessage))
            {
                _ctx.Fail(breakMessage);
                Finish();
                return;
            }

            // A farmer in a story scene can't act (the game moves it): only watching on or answering makes sense.
            if (!call.Instant && call.FromAgent && _rt.Story.Holds && call.Tool.Name != "respond")
            {
                _ctx.Fail(Reasons.NotReady, _rt.Story.Notice());
                Finish(held: true);
                return;
            }

            // The night waits at a profession choice: nothing else can be done in it.
            if (!call.Instant && call.FromAgent && call.Tool.Name != "choose_profession" && Professions.NightText(_rt) is { Length: > 0 } choose)
            {
                _ctx.Fail(Reasons.NotReady, "You are asleep. " + choose);
                Finish(held: true);
                return;
            }

            // A new task needs its decision and reason said first (ThinkGate): refused before it is logged as an action.
            if (!call.Instant && call.FromAgent && _rt.Think.Refuse(call.Tool.Name, AgentLog.FarmDay, out var thinkFirst))
            {
                _ctx.Fail(Reasons.NotReady, thinkFirst);
                Finish(held: true);
                return;
            }

            if (!call.Instant)
                _rt.Log.Add("action", call.Tool.Name, AgentTools.Reason(call.Args), AgentTools.ArgsForLog(call.Args));

            try
            {
                if (call.Tool.NeedsWorld && !Context.IsWorldReady)
                {
                    _ctx.Fail(Reasons.NotReady, "The game world is not loaded (title screen or loading). Wait and try again.");
                    Finish();
                    return;
                }

                // Loop guard: the same call already failed again and again, so don't run it a fifth time.
                if (_rt.Guard.Refuse(call, out var refusal))
                {
                    _ctx.Fail(refusal);
                    Finish();
                    return;
                }

                // stopped before it finishes, an action still says what it put in or took from the inventory (a tool can say more)
                if (!call.Instant && Context.IsWorldReady)
                    _ctx.Progress = AgentTools.InventoryProgress();
                using (_rt.Running.Enter(call.Tool.Name))
                    _stack.Push(call.Tool.Run(call.Args, _ctx));
            }
            catch (Exception ex)
            {
                _ctx.Fail(Reasons.Error, $"Error: {ex.Message}");
                Finish();
            }
        }

        private void Step()
        {
            // While the world is frozen (an AI is thinking) a running action holds still, so its
            // stuck/re-plan counters and timeouts don't advance either.
            if (_pausable && !Current!.Instant && WorldClock.WorldPaused)
                return;

            _ticksInCall++;
            // go_to_bed waits for the others until 2:00 AM at the latest and keeps its own, longer limit
            if (_ticksInCall > 60 * 60 * 6 && Current!.Tool.Name != "go_to_bed" && !_rt.SleepsOn)
            {
                _ctx!.Fail(Reasons.Timeout, "Action timed out after 6 minutes of real time.");
                Finish();
                return;
            }

            if (Current!.Tool.Name != "go_to_bed" && !_rt.SleepsOn && CallStartDay > 0 && Context.IsWorldReady &&
                Game1.Date.TotalDays > CallStartDay && Game1.activeClickableMenu == null && !Game1.fadeToBlack && !Game1.newDay)
            {
                _rt.Log.Add("system", text: $"Passed out / new day: farm day {AgentLog.FarmDay}");
                _ctx!.Result = $"You passed out (2:00 AM or exhausted)! It is now farm day {AgentLog.FarmDay}. Stop here.";
                _ctx.Reason = Reasons.Interrupted;
                _ctx.Partial = true;
                Finish();
                return;
            }

            // Hurt by a monster close by: end the call so the AI can react (fight, eat, leave) instead of finishing a long action.
            if (!Current!.Instant && Context.IsWorldReady && AgentTools.DamageInterrupt(Current.Tool.Name, ref _lastHealth) is { } hurt)
            {
                _ctx!.Result = hurt;
                Finish();
                return;
            }

            using var running = _rt.Running.Enter(Current!.Tool.Name); // whose code moves the money, whichever lane (MoneyWatch)
            try
            {
                // Run until the coroutine yields a "wait one tick" (null) or finishes.
                while (_stack.Count > 0)
                {
                    var top = _stack.Peek();
                    if (!top.MoveNext())
                    {
                        _stack.Pop();
                        continue;
                    }
                    if (top.Current is IEnumerator nested)
                    {
                        _stack.Push(nested);
                        continue;
                    }
                    return; // yielded null: wait for next tick
                }
            }
            catch (Exception ex)
            {
                _rt._monitor.Log($"Tool {Current?.Tool.Name} crashed: {ex}", LogLevel.Error);
                _ctx!.Fail(Reasons.Error, $"Error: {ex.Message}");
            }
            Finish();
        }

        /// <summary>Drop the running action where it stands. Disposing the coroutines runs their finally blocks (e.g. a harvest still reports its thefts).</summary>
        public bool Interrupt(string result)
        {
            if (Current == null || Current.Instant) return false;
            string progress = "";
            try { progress = _ctx?.Progress?.Invoke() ?? ""; }
            catch (Exception ex) { _rt._monitor.Log($"Tool {Current.Tool.Name} could not say how far it got: {ex.Message}", LogLevel.Warn); }
            while (_stack.Count > 0)
            {
                try { (_stack.Pop() as IDisposable)?.Dispose(); }
                catch (Exception ex) { _rt._monitor.Log($"Tool {Current.Tool.Name} failed while being interrupted: {ex.Message}", LogLevel.Warn); }
            }
            _ctx!.Ok = true;
            _ctx.Result = progress.Length > 0 ? result + "\n" + progress : result;
            Finish();
            return true;
        }

        /// <summary>Drop the running call without a result (the save ended): its coroutines are disposed, the caller gets <paramref name="text"/>.</summary>
        public void Abort(string text, ToolOutcome outcome)
        {
            if (Current == null) return;
            var call = Current;
            while (_stack.Count > 0)
            {
                try { (_stack.Pop() as IDisposable)?.Dispose(); }
                catch (Exception ex) { _rt._monitor.Log($"Tool {call.Tool.Name} failed while being dropped: {ex.Message}", LogLevel.Warn); }
            }
            Current = null;
            _ctx = null;
            call.Answer(false, text, outcome);
        }

        /// <param name="held">The think gate held the call back: it never ran, so it is not a failed attempt for the loop guard.</param>
        private void Finish(bool held = false)
        {
            var call = Current!;
            var ctx = _ctx!;
            // a call ended before its coroutines did (timeout, damage, pass-out, a refusal): their cleanup still runs (fish
            // takes in its line, go_to_bed gets out of the ready check)
            while (_stack.Count > 0)
            {
                try { (_stack.Pop() as IDisposable)?.Dispose(); }
                catch (Exception ex) { _rt._monitor.Log($"Tool {call.Tool.Name} failed while being ended: {ex.Message}", LogLevel.Warn); }
            }
            Current = null;
            _ctx = null;

            // the farmer did something: a journal written before it no longer covers the day (go_to_bed asks for a new one)
            if (Context.IsWorldReady &&
                BedJournal.Counts(call.Tool.Name, call.FromAgent, call.Instant, ctx.Ok, _ticksInCall, Game1.player.isInBed.Value))
                _rt.Bed.Acted(call.Tool.Name, AgentLog.FarmDay, WorldText.FormatTime(Game1.timeOfDay));

            var text = ctx.Result;
            // Loop guard: "you tried this 3 times", "you haven't done anything for a while".
            var hint = _rt.Guard.End(call, ctx.Ok, ctx.Result, held);
            if (hint.Length > 0) text = text.TrimEnd() + "\n" + hint;

            // Forage and other finds the farmer walked past, also when the walk was interrupted (in the log too)
            var seen = Context.IsWorldReady ? Sightings.Line(_rt, call) : "";
            if (seen.Length > 0)
            {
                ctx.Result = ctx.Result.TrimEnd() + "\n" + seen;
                text = text.TrimEnd() + "\n" + seen;
            }

            // Whose plants it took, and how many; not while the action that takes them still runs (a think or look ends in between)
            var taken = Context.IsWorldReady && _rt.CurrentCall == null ? Perception.TellThefts(_rt) : "";
            if (taken.Length > 0)
            {
                ctx.Result = ctx.Result.TrimEnd() + "\n" + taken;
                text = text.TrimEnd() + "\n" + taken;
            }

            // a call answered early (ReplyDeadline) leaves what was heard meanwhile for the next result
            var mail = call.Tool.Mail && !call.Answered ? Perception.TakeMail(_rt.Log.Player) : "";
            if (mail.Length > 0) text = text.TrimEnd() + "\n" + mail;
            if (call.Tool.AppendStatus && Context.IsWorldReady)
                text = text.TrimEnd() + "\n" + Observation.OneLine(AgentTools.Footer()); // one line, however many menus are open
            text = SessionBreaks.Annotate(_rt.Log, call, text); // planned session break notice (#30)

            _rt.Stats.OnCallEnd(call.Tool.Name, ctx.Ok, ctx.Result, CallStartDay);
            var outcome = ToolOutcome.From(ctx);
            if (!call.Instant || !ctx.Ok)
                _rt.Log.Add("result", call.Tool.Name, ctx.Result, ok: ctx.Ok, ms: _watch.ElapsedMilliseconds, outcome: outcome);

            call.Answer(ctx.Ok, text, outcome); // false when it was answered early: then this result only went to the log
        }
    }
}
