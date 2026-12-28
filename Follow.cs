using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The view goes on with Link once he is past a line, which moves along with it. A warp from one room of a joined floor to another
/// leaves that line where it was in the first, and may bring the view in past the floor's edge: either way it would never move again,
/// and Link walks out of the picture.
/// </summary>
public static class Follow
{
    // The limits of the view for the whole floor: up and down, then across (first, last).
    private const int BoundsY = 0x602, BoundsX = 0x60a, Last = 4, Whole = 2;
    // Where the lines are in the view, how far apart the two of a pair are, and how much one can be off in the game's own rooms.
    private const int LineX = 0x7f, LineY = 0x77, Apart = 2, Off = 32;

    /// <summary>Before a game frame in which Link can walk, on a joined floor.</summary>
    public static void Mend()
    {
        var m = Game.Memory;
        if (m.quadrant_fullsize_x != Whole || m.quadrant_fullsize_y != Whole)
            return;
        int left = m.Word(BoundsX), top = m.Word(BoundsY), right = m.Word(BoundsX + Last), bottom = m.Word(BoundsY + Last);
        if (right < left || bottom < top)
            return;
        int x = Math.Clamp((int)(short)m.BG2HOFS_copy2, left, right), y = Math.Clamp((int)(short)m.BG2VOFS_copy2, top, bottom);
        if (x != (short)m.BG2HOFS_copy2 || y != (short)m.BG2VOFS_copy2)
            Exits.Move(m, x, y);
        int across = x - left + LineX, down = y - top + LineY;
        if (Math.Abs((short)(m.camera_x_coord_scroll_low - across)) >= Off)
            (m.camera_x_coord_scroll_low, m.camera_x_coord_scroll_hi) = ((ushort)across, (ushort)(across + Apart));
        if (Math.Abs((short)(m.camera_y_coord_scroll_low - down)) >= Off)
            (m.camera_y_coord_scroll_low, m.camera_y_coord_scroll_hi) = ((ushort)down, (ushort)(down + Apart));
    }
}
