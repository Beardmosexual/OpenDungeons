using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The ways off a joined floor from the middle of it. The game leaves such a floor by its outer edges only: as Link goes out by
/// one of these, the room he is in is made an ordinary one again, and the floor is put back once he is gone or has turned round.
/// </summary>
public sealed class Exits
{
    private const int Play = 7, Glide = 4, Back = 12, HalfWide = 28, Page = 256, Low = 0x110, RoomSize = 512;
    // How far from the edge he is let go, by side: the game has him leave from 30, 16, 16 and 13.
    private static readonly int[] Near = { 46, 34, 34, 34 };
    // As the game has them: up, down, left, right.
    private static readonly int[] Going = { 8, 4, 2, 1 };

    private FloorMap _map;
    private Leave _by;
    private (int X, int Y, int ViewX, int ViewY)? _held;

    /// <summary>His room is by itself now.</summary>
    public bool IsOut => _map != null;

    private static void Set(FloorMap map, int width, int height) => Game.World.Rooms.SetBigRoom((RoomId)map.Head, width, height);

    /// <summary>Whether he has left, or come back in: the floor is there again.</summary>
    public bool Ends(int originX, int originY)
    {
        var m = Game.Memory;
        bool here = m.player_is_indoors != 0 && _map.Original(m.dungeon_room_index) == _by.Room;
        if (here && (m.main_module_index != Play || m.submodule_index != 0 || Far(_by, originX, originY) <= Near[_by.Side] + Back && Beside(_by, originX, originY) <= HalfWide + Back)
            || !here && m.player_is_indoors != 0 && m.main_module_index == Play && m.submodule_index != 0)
            return false;
        Set(_map, _map.Width, _map.Height);
        _map = null;
        return true;
    }

    // How far he is from the edge.
    private static int Far(Leave by, int originX, int originY)
    {
        int x = Game.Link.X + 8 - originX, y = Game.Link.Y + 12 - originY;
        return by.Side switch { 0 => y - by.Y, 1 => by.Y - y, 2 => x - by.X, _ => by.X - x };
    }

    // How far from its middle.
    private static int Beside(Leave by, int originX, int originY) =>
        by.Side < 2 ? Math.Abs(Game.Link.X + 8 - originX - by.X) : Math.Abs(Game.Link.Y + 12 - originY - by.Y);

    /// <summary>Before a game frame in which he can walk: true once he is let go.</summary>
    public bool Before(FloorMap map, int room, int originX, int originY)
    {
        _held = null;
        var m = Game.Memory;
        var by = map.Leaves.Find(l => l.Room == room && Beside(l, originX, originY) < HalfWide
                                      && Far(l, originX, originY) is > 0 and var far && far <= Near[l.Side] && (m.link_direction_last & Going[l.Side]) != 0);
        by ??= OpenEdge(map, room, originX, originY);
        if (by == null)
            return false;
        // The view goes into the room first, as it does at the outer edges.
        int left = originX + map.RoomX(room), top = originY + map.RoomY(room);
        int dx = Math.Clamp((int)m.BG2HOFS_copy2, left, left + Page) - m.BG2HOFS_copy2, dy = Math.Clamp((int)m.BG2VOFS_copy2, top, top + Low) - m.BG2VOFS_copy2;
        if (dx != 0 || dy != 0)
        {
            (dx, dy) = (Math.Clamp(dx, -Glide, Glide), Math.Clamp(dy, -Glide, Glide));
            Move(m, m.BG2HOFS_copy2 + dx, m.BG2VOFS_copy2 + dy);
            _held = (Game.Link.X, Game.Link.Y, m.BG2HOFS_copy2, m.BG2VOFS_copy2);
            return false;
        }
        (_map, _by) = (map, by);
        Set(map, 1, 1);
        return true;
    }

    // A hack's floors may go on over the edge of a room with no door there, which the rooms' lists do not tell (see Floors.Gaps): the way
    // the game takes there, when he walks to such an edge that is not the floor's own.
    private static Leave OpenEdge(FloorMap map, int room, int originX, int originY)
    {
        const int Tile = 8, Side = 64, Level = 0x1000, Door = 40;
        if (!Hack.On)
            return null;
        var m = Game.Memory;
        int left = map.RoomX(room), top = map.RoomY(room), x = Game.Link.X + 8 - originX, y = Game.Link.Y + 12 - originY;
        for (int side = 0; side < 4; side++)
        {
            bool vertical = side < 2, far = side is 1 or 3;
            int edge = (vertical ? top : left) + (far ? RoomSize : 0), size = (vertical ? map.Height : map.Width) * RoomSize;
            if ((m.link_direction_last & Going[side]) == 0 || edge <= 0 || edge >= size)
                continue;
            // (Into a room of the same floor he just walks.)
            if (map.Plan.Rooms.Contains(room + side switch { 0 => -16, 1 => 16, 2 => -1, _ => 1 }))
                continue;
            var by = new Leave(room, side, vertical ? x : edge, vertical ? edge : y);
            int away = Far(by, originX, originY);
            if (away <= 0 || away > Near[side] || map.Doorways.Exists(w => w.Vertical == vertical && Math.Abs(w.X - by.X) < Door && Math.Abs(w.Y - by.Y) < Door))
                continue;
            // Floor from him to the edge, as wide as he is.
            int across = ((vertical ? x - left : y - top) - Tile / 2) / Tile, from = (vertical ? y - top : x - left) / Tile, to = far ? Side - 1 : 0;
            bool open = across >= 0 && across + 1 < Side && from is >= 0 and < Side;
            for (int at = from; open; at += far ? 1 : -1)
            {
                for (int i = across; i <= across + 1; i++)
                    open &= IsFloor(m.dung_bg2_attr_table[(m.link_is_on_lower_level != 0 ? Level : 0) + (vertical ? at * Side + i : i * Side + at)]);
                if (at == to)
                    break;
            }
            if (open)
                return by;
        }
        return null;
    }

    // Plain floor, water, spikes, ice, grass and the like.
    internal static bool IsFloor(byte tile) => tile is 0x00 or 0x08 or 0x09 or 0x0d or 0x0e or 0x0f or 0x22 or >= 0x3a and <= 0x3c or 0x40 or 0x4b;

    // The view, both levels of it, and the places where it starts to follow him.
    public static void Move(GameMemory m, int toX, int toY)
    {
        int dx = toX - m.BG2HOFS_copy2, dy = toY - m.BG2VOFS_copy2;
        m.BG2HOFS_copy2 = (ushort)(m.BG2HOFS_copy2 + dx);
        m.BG1HOFS_copy2 = (ushort)(m.BG1HOFS_copy2 + dx);
        m.BG2VOFS_copy2 = (ushort)(m.BG2VOFS_copy2 + dy);
        m.BG1VOFS_copy2 = (ushort)(m.BG1VOFS_copy2 + dy);
        m.camera_x_coord_scroll_low = (ushort)(m.camera_x_coord_scroll_low + dx);
        m.camera_x_coord_scroll_hi = (ushort)(m.camera_x_coord_scroll_hi + dx);
        m.camera_y_coord_scroll_low = (ushort)(m.camera_y_coord_scroll_low + dy);
        m.camera_y_coord_scroll_hi = (ushort)(m.camera_y_coord_scroll_hi + dy);
    }

    /// <summary>After it: he waits for the view.</summary>
    public void After()
    {
        var m = Game.Memory;
        if (_held is var (x, y, viewX, viewY) && m.submodule_index == 0)
        {
            (m.link_x_coord, m.link_y_coord) = ((ushort)x, (ushort)y);
            Move(m, viewX, viewY);
        }
        _held = null;
    }

    /// <summary>The game is at another moment.</summary>
    public void Clear()
    {
        if (_map != null)
            Set(_map, _map.Width, _map.Height);
        (_map, _held) = (null, null);
    }
}
