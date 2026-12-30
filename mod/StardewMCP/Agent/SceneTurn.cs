using System.Collections.Generic;
using System.Linq;

namespace StardewMCP.Agent;

/// <summary>One seat as <see cref="SceneTurn"/> sees it. InDanger: monsters are on its map.</summary>
public readonly record struct SceneSeat(bool Ai, bool Human, bool InScene, bool InDanger);

/// <summary>
/// Who waits while a story scene plays (user 2026-12-30). When only AIs play, the game stands by for the scene: the clock
/// stops, and the other AIs finish what they are doing and start nothing new until it is over, so nobody comes out of a scene
/// into the evening and nobody gets free time from it. With a person at the keyboard nothing stops: the day goes on, as in
/// the game's own co-op. No game types, so it is tested without the game.
/// </summary>
public static class SceneTurn
{
    /// <summary>The game clock stands: an AI is in a scene and no person plays.</summary>
    public static bool ClockStands(IReadOnlyCollection<SceneSeat> seats) => seats.Any(s => s.Ai && s.InScene) && !seats.Any(s => s.Human);

    /// <summary>An AI's thinking stops the world (<paramref name="option"/>: FreezeTimeWhileThinking), but never for a person at the keyboard.</summary>
    public static bool ThinkingStopsTheWorld(bool option, IReadOnlyCollection<SceneSeat> seats) => option && !seats.Any(s => s.Human);

    /// <summary>
    /// This seat's next action waits for another's scene, and its thinking does not stop the world meanwhile. Not among monsters:
    /// those keep moving while the scene plays, so there it goes on as always, and the world stands still while it thinks.
    /// </summary>
    public static bool Waits(SceneSeat me, IReadOnlyCollection<SceneSeat> seats) => me.Ai && !me.InScene && !me.InDanger && ClockStands(seats);
}
