using System.Collections.Generic;

namespace StardewMCP.Agent;

/// <summary>
/// Which seat each of the game's screens plays. A screen's id (SMAPI <c>Context.ScreenId</c>, the game's instance id) is
/// never used twice while the game runs: the farmhand screens of the first save are 1, 2 and 3, those of a save loaded
/// after it are 4, 5 and 6. A seat is a place (P1..P4), so a screen seen for the first time takes the lowest seat that
/// no living screen holds. Used as the seat index, ids 4..6 all landed on the last seat and P2 and P3 never came back
/// (2026-12-20). Game thread only.
/// </summary>
public sealed class SeatMap
{
    private const int Free = -1;

    /// <summary>Seat → screen id. Seat 0 is the host screen, id 0, for as long as the game runs.</summary>
    private readonly int[] _screens;

    public SeatMap(int seats)
    {
        _screens = new int[seats];
        Clear();
    }

    /// <summary>
    /// The seat of a screen. A screen not seen before takes the lowest free farmhand seat; -1 when every seat is taken.
    /// </summary>
    public int SeatOf(int screenId)
    {
        if (screenId <= 0)
            return 0;
        for (int seat = 1; seat < _screens.Length; seat++)
            if (_screens[seat] == screenId)
                return seat;
        int free = FirstFree;
        if (free > 0)
            _screens[free] = screenId;
        return free;
    }

    /// <summary>The seat the next new screen takes, or -1 when every seat is taken.</summary>
    public int FirstFree
    {
        get
        {
            for (int seat = 1; seat < _screens.Length; seat++)
                if (_screens[seat] == Free)
                    return seat;
            return -1;
        }
    }

    /// <summary>Free the seats whose screen is not among <paramref name="liveScreens"/> (the game closed it).</summary>
    public void Keep(IReadOnlyCollection<int> liveScreens)
    {
        for (int seat = 1; seat < _screens.Length; seat++)
        {
            if (_screens[seat] == Free)
                continue;
            bool live = false;
            foreach (int id in liveScreens)
                if (id == _screens[seat])
                {
                    live = true;
                    break;
                }
            if (!live)
                _screens[seat] = Free;
        }
    }

    /// <summary>Free every farmhand seat (the save closed).</summary>
    public void Clear()
    {
        _screens[0] = 0;
        for (int seat = 1; seat < _screens.Length; seat++)
            _screens[seat] = Free;
    }
}
