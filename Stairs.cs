using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Stairs out of a joined room: the game first moves the view inside that room, and starts once it is there, with Link waiting at
/// their foot. The view goes there on his way to them instead. Near an edge the game's camera would pull it past it again every
/// frame, so it is held meanwhile.
/// </summary>
public sealed class Stairs
{
    // The limits of the view up and down, for a room in parts and a whole one (room_bounds_y).
    private const int Bounds = 0x600, BoundsCount = 4, BoundsX = 0x608, LastOfPart = 4;
    private const int RoomSize = 512, ViewLimit = 0x110, ViewWide = 0x100, Up = 8, Down = 4;
    // How far ahead of him they are seen, how fast the view can go, and his own steps: three pixels in two frames.
    private const int Ahead = 64, Fastest = 6, StepsOf = 3, Frames = 2;

    private ushort[] _bounds, _held;

    /// <summary>Before a game frame with Link in control.</summary>
    public void Before()
    {
        var m = Game.Memory;
        Quarter(m);
        int far = FarToStairs(m.link_direction & (Up | Down));
        if (far < 0)
            return;
        int top = m.link_y_coord + 12 & -RoomSize, left = m.link_x_coord + 8 & -RoomSize;
        int viewY = (short)m.BG2VOFS_copy2, viewX = (short)m.BG2HOFS_copy2;
        int frames = Math.Max(1, far * Frames / StepsOf);
        int toY = Toward(viewY, Math.Clamp(viewY, top, top + ViewLimit), frames), toX = Toward(viewX, Math.Clamp(viewX, left, left + ViewWide), frames);
        if (toY != viewY || toX != viewX)
            Exits.Move(m, toX, toY);
        _bounds = Enumerable.Range(0, BoundsCount * 2).Select(i => m.Word(Bounds + i * 2)).ToArray();
        // On its way the view is held; once inside, it follows him no further than the room goes.
        var (firstY, lastY) = toY < top || toY > top + ViewLimit || toY != viewY ? (toY, toY) : (top, top + ViewLimit);
        var (firstX, lastX) = toX < left || toX > left + ViewWide || toX != viewX ? (toX, toX) : (left, left + ViewWide);
        _held = new[] { firstY, firstY, lastY, lastY, firstX, firstX, lastX, lastX }.Select(v => (ushort)v).ToArray();
        for (int i = 0; i < BoundsCount * 2; i++)
            m.SetWord(Bounds + i * 2, _held[i]);
    }

    // The rest of the way spread over the frames he still needs.
    private static int Toward(int from, int to, int frames)
    {
        int step = Math.Min((Math.Abs(to - from) + frames - 1) / frames, Fastest);
        return from + Math.Clamp(to - from, -step, step);
    }

    /// <summary>After it. Bounds the game has set meanwhile are left as they are.</summary>
    public void After()
    {
        if (_bounds != null)
            for (int i = 0; i < BoundsCount * 2; i++)
                if (Game.Memory.Word(Bounds + i * 2) == _held[i])
                    Game.Memory.SetWord(Bounds + i * 2, _bounds[i]);
        _bounds = null;
    }

    // The quarter he is in: the game turns it over each time he goes from one to another, and loses count when he is moved.
    private static void Quarter(GameMemory m)
    {
        byte across = (byte)(m.link_x_coord >> 8 & 1), down = (byte)((m.link_y_coord >> 8 & 1) << 1);
        if (across != m.link_quadrant_x)
        {
            m.link_quadrant_x = across;
            m.SetWord(BoundsX, (ushort)(m.link_x_coord & 0xff00));
            m.SetWord(BoundsX + LastOfPart, (ushort)(m.link_x_coord & 0xff00));
        }
        if (down != m.link_quadrant_y)
        {
            m.link_quadrant_y = down;
            m.SetWord(Bounds, (ushort)(m.link_y_coord & 0xff00));
            m.SetWord(Bounds + LastOfPart, (ushort)(m.link_y_coord & 0xff00 | 0x10));
        }
    }

    // The game's own look for them, from where he is on: how far they are, or -1.
    private static int FarToStairs(int direction)
    {
        if (direction is not (Up or Down))
            return -1;
        var m = Game.Memory;
        for (int step = 0; step < Ahead; step++)
        {
            int y = m.link_y_coord + (direction == Up ? -step : 8 + step);
            if (((y ^ m.link_y_coord) & -RoomSize) != 0)
                return -1;
            int at = (y & 0x1f8) << 3 | (m.link_x_coord & 0x1f8) >> 3 | (m.link_is_on_lower_level != 0 ? 0x1000 : 0);
            if (m.dung_bg2_attr_table[(at + (direction == Down ? 0x80 : 0)) & 0x1fff] is 0x26 or 0x38 or 0x39 or 0x5e or 0x5f
                && (m.dung_bg2_attr_table[(at + 0x40) & 0x1fff] & 0xf8) == 0x30)
                return step;
        }
        return -1;
    }
}
