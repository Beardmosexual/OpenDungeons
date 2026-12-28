using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// From a joined floor to an ordinary room by stairs, a fall or a warp. The game takes the view along as it was, and as it only
/// stops the view at the very line of a limit, one that comes in past it never moves again: Link walks out of the picture.
/// On a joined floor the view is not kept to the quarters of a room, so it is put within those of the new one, in the dark.
/// </summary>
public sealed class Arrivals
{
    // The limits of the view, up and down then across: for a part of a room (first, last), for the whole of it.
    private const int BoundsY = 0x600, BoundsX = 0x608, FirstOfPart = 0, FirstOfWhole = 2, LastOfPart = 4, LastOfWhole = 6;
    private const int Play = 7, Half = 0x100, Tall = 0x110, Wide = 0x100, Low = 0x10, Door = 2, StraightUp = 18, StraightDown = 19;

    private bool _left;

    /// <summary>The game is at another moment.</summary>
    public void Clear() => _left = false;

    /// <summary>After a game frame. <paramref name="joined"/>: the room on the screen is on a joined floor; <paramref name="waits"/>: it is not yet the one the game has.</summary>
    public void After(bool joined, bool waits)
    {
        var m = Game.Memory;
        if (m.player_is_indoors == 0 || m.main_module_index != Play || joined && m.submodule_index == 0)
        {
            _left = joined && m.player_is_indoors != 0;
            return;
        }
        // (Through a door and on straight stairs the game moves the view over itself, and waits for it.)
        if (!_left || joined || waits || m.submodule_index is Door or StraightUp or StraightDown)
            return;
        int top = m.Word(BoundsY + FirstOfWhole), left = m.Word(BoundsX + FirstOfWhole);
        if (m.Word(BoundsY + LastOfWhole) - top != Tall || m.Word(BoundsX + LastOfWhole) - left != Wide)
            return;   // still the floor's
        int y = top + (m.link_quadrant_y != 0 ? Half : 0), x = left + (m.link_quadrant_x != 0 ? Half : 0);
        m.SetWord(BoundsY + FirstOfPart, (ushort)y);
        m.SetWord(BoundsY + LastOfPart, (ushort)(y + Low));
        m.SetWord(BoundsX + FirstOfPart, (ushort)x);
        m.SetWord(BoundsX + LastOfPart, (ushort)x);
        int viewX = m.quadrant_fullsize_x != 0 ? Math.Clamp((int)m.BG2HOFS_copy2, left, left + Wide) : x;
        int viewY = m.quadrant_fullsize_y != 0 ? Math.Clamp((int)m.BG2VOFS_copy2, top, top + Tall) : Math.Clamp((int)m.BG2VOFS_copy2, y, y + Low);
        Exits.Move(m, viewX, viewY);
        if (m.submodule_index == 0)
            _left = false;
    }
}
