using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Pathfinding;

namespace StardewMCP.Agent;

/// <summary>
/// Walks a farmer along a planned route like the game's <see cref="PathFindController"/>, but the way a held key would.
/// Two things made every AI walk in jerky taps on its own screen, while the same farmer looked fine walking past on the
/// other screens (those draw it from its position, not from its input):
/// <list type="bullet">
/// <item>The game reads the keyboard and gamepad for every screen while its window has focus, and with no key held it
/// halts the farmer every tick. That restarts the walk animation and turns running off, so the farmer slid along on the
/// first frame of its stride. <see cref="ControlInput_Prefix"/> skips that input step on a screen whose farmer this
/// controller walks.</item>
/// <item>The base controller stands still for one tick on every tile it reaches. <see cref="moveCharacter"/> goes on
/// towards the next tile in the same tick; the last tile still ends the walk the base way.</item>
/// <item>The game lets any character with a controller walk through walls (<c>Character.shouldCollideWithBuildingLayer</c> is
/// false while <c>controller</c> is set), so a route planned through a wall was walked through it and the farmer was left
/// inside when the walk ended (Beach (29,32), Town (64,85), the Town river on day 2). <see cref="BuildingLayer_Postfix"/>
/// keeps the walls for a farmer this controller walks, with the game's own sliding around corners.</item>
/// </list>
/// </summary>
public sealed class WalkController : PathFindController
{
    private readonly Character _walker;
    internal Point? NextStep => pathToEndPoint.Count == 0 ? null : pathToEndPoint.Peek();

    /// <param name="path">The tiles to step on, the first one on top.</param>
    public WalkController(Stack<Point> path, Character walker, GameLocation location) : base(path, walker, location)
    {
        _walker = walker;
        NPCSchedule = false;
        finalFacingDirection = -1; // keep facing the way the last step went (the base turns the farmer to face up)
    }

    protected override void moveCharacter(GameTime time)
    {
        // Warped to another map on the way: the rest of the route was for the old one, and the base update() drops an empty route.
        if (_walker.currentLocation?.NameOrUniqueName != location?.NameOrUniqueName)
        {
            pathToEndPoint.Clear();
            return;
        }
        while (pathToEndPoint.Count > 1 && Reached(pathToEndPoint.Peek()))
        {
            pathToEndPoint.Pop();
            timerSinceLastCheckPoint = 0;
        }
        // When a wide horse's centre is already horizontally inside its next tile, keep that lane.
        // The base controller's narrow-box edge correction tries to centre it before moving north/south,
        // which can push a valid two-column route into the building beside it.
        if (_walker is Farmer farmer && farmer.mount != null && pathToEndPoint.Count > 0)
        {
            var step = pathToEndPoint.Peek();
            var box = farmer.GetBoundingBox();
            if (box.Width > 60 && !Reached(step))
            {
                int direction = WalkMath.WideBoxDirection(step.X, step.Y, box.X, box.Y, box.Width, box.Height);
                farmer.movementDirections.Clear();
                switch (direction)
                {
                    case 0: farmer.SetMovingUp(true); break;
                    case 1: farmer.SetMovingRight(true); break;
                    case 2: farmer.SetMovingDown(true); break;
                    case 3: farmer.SetMovingLeft(true); break;
                    default: farmer.Halt(); return;
                }
                farmer.MovePosition(time, Game1.viewport, location); // original game collision, speed, sliding and warps
                return;
            }
        }
        base.moveCharacter(time); // includes the game's own last-waypoint completion
    }

    private bool Reached(Point tile)
    {
        var box = _walker.GetBoundingBox();
        return WalkMath.OnTile(tile.X, tile.Y, box.X, box.Y, box.Width, box.Height);
    }

    /// <summary>Harmony prefix on <c>Game1.UpdateControlInput</c>: false (skip it) while this controller walks the screen's farmer.</summary>
    internal static bool ControlInput_Prefix() => Game1.player?.controller is not WalkController;

    /// <summary>
    /// Harmony postfix on <c>Character.shouldCollideWithBuildingLayer</c>: a farmer this controller walks collides with walls
    /// like a farmer walked with the keyboard. If the game does not let a farmer walk somewhere, neither does a walk.
    /// </summary>
    internal static void BuildingLayer_Postfix(Character __instance, ref bool __result) =>
        __result = WalkMath.CollidesWithWalls(__result, __instance is Farmer, __instance.controller is WalkController);
}
