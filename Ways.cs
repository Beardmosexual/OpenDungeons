using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Between joined rooms and the game's others: the game goes from room to room by the low byte of their numbers and looks at
/// the next room's doors as it loads one. This puts the number right, and has a lock between the two open on both sides.
/// </summary>
public sealed class Ways
{
    // A lock with a joined room on one side at least and no joined doorway on it; doors by their place in the rooms' lists.
    private sealed record Border(int RoomA, int DoorA, int RoomB, int DoorB);

    private const int Play = 7, KeptDoors = 4, Falling = 7, FatStairs = 6, SpiralStairs = 14, StairsUp = 18, StairsDown = 19, WarpTile = 21, RoomSize = 512, Head = 32;

    private readonly Builder _rooms;
    private readonly List<Border> _borders = new();
    // The high byte of each way's room, -1: the current one's (stairs of a mod's room).
    private static readonly FieldInfo HighBytes = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.RoomStore"))
        .FirstOrDefault(t => t != null)?.GetField("CurTravelHi", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    private readonly HashSet<int> _banks;
    // The room he takes a way out of, until he plays again.
    private int _last = -1, _leaves = -1;
    private bool _drops, _plays;

    public Ways(Builder rooms, List<FloorMap> maps)
    {
        _rooms = rooms;
        _banks = maps.Select(m => m.Plan.Bank).ToHashSet();
        var doors = Enumerable.Range(0, 0x128).ToDictionary(r => r, r => Game.World.Rooms[(RoomId)r].Original.Doors.SelectMany(l => l).ToList());
        foreach (int a in maps.SelectMany(m => m.Plan.Rooms))
            for (int i = 0; i < Math.Min(KeptDoors, doors[a].Count); i++)
            {
                int side = (int)doors[a][i].Side & 3, place = doors[a][i].Position;
                if (!FloorMap.IsLock(doors[a][i].Type) || place < 6 != side is 0 or 2)
                    continue;
                int b = a + (side switch { 0 => -16, 1 => 16, 2 => -1, _ => 1 });
                if (!doors.TryGetValue(b, out var others))
                    continue;
                int j = others.FindIndex(x => ((int)x.Side & 3) == (side ^ 1) && x.Position % 3 == place % 3 && x.Position < 6 != place < 6 && FloorMap.IsLock(x.Type));
                if (j is >= 0 and < KeptDoors && !maps.Exists(m => m.Plan.Rooms.Contains(a) && m.Plan.Rooms.Contains(b)))
                    _borders.Add(new Border(a, i, b, j));
            }
    }

    /// <summary>The way he is on, for a state.</summary>
    public int[] Save() => new[] { _last, _leaves, _drops ? 1 : 0, _plays ? 1 : 0 };

    /// <summary>The game is at another moment: null, not known which way he was on.</summary>
    public void Restore(int[] saved) =>
        (_last, _leaves, _drops, _plays) = saved is { Length: 4 } ? (saved[0], saved[1], saved[2] != 0, saved[3] != 0) : (-1, -1, false, false);

    /// <summary>Before a game frame, first of all.</summary>
    public void Step(Progress progress)
    {
        var m = Game.Memory;
        if (m.player_is_indoors == 0 || m.main_module_index != Play)
        {
            (_last, _leaves, _plays) = (-1, -1, false);
            return;
        }
        if (m.submodule_index == 0)
            _leaves = -1;
        else if (_plays)
            _leaves = _last;
        if (_leaves >= 0 && m.dungeon_room_index == _leaves)
            HeadFor(m.submodule_index);
        _plays = m.submodule_index == 0;
        int room = m.dungeon_room_index;
        if (m.submodule_index == 0 || _last < 0)
            (_last, _drops) = (room, false);
        else if (room != _last)
        {
            // On his way to another room, not loaded yet.
            progress.Push();
            foreach (var x in _borders)
                Match(x);
            _last = _rooms.Now(Low(room));
            if (_last != room)
                m.dungeon_room_index = (ushort)_last;
            _drops = m.submodule_index == Falling;
            // The shutters he comes through are up for the room next to it, by the number the game would have.
            if (_last < 0x200)
                m.dungeon_room_index_prev = (ushort)Low(m.dungeon_room_index_prev);
        }
        // The number the game takes a room's enemies by has only its low byte set on the way.
        if ((m.dungeon_room_index ^ m.dungeon_room_index2) > 0xff)
            m.dungeon_room_index2 = (ushort)(m.dungeon_room_index & 0xff00 | m.dungeon_room_index2 & 0xff);
        if (_drops && (byte)m.dungeon_room_index2 == (byte)m.dungeon_room_index)
        {
            _drops = false;
            if (IsOurs(m.dungeon_room_index))
                Land();
            InPicture();
        }
    }

    // On the way from a joined room, also one the game has not got there: 0x2015 is its room 0x15. Another mod's rooms are its own.
    private bool IsOurs(int id) => _banks.Contains(id >> 8);

    private int Low(int id) => IsOurs(id) ? id & 0x1ff : id;

    // Triforge 1.0.6 puts the number of the room Link is in back as he takes stairs, a hole or a warp, each time an enemy of another room
    // of the floor has its turn, until the next room is loaded: he would come out in the room he left. The way he takes is still known.
    private static void HeadFor(int submodule)
    {
        var m = Game.Memory;
        int way = submodule switch
        {
            Falling or WarpTile => 0,
            FatStairs or SpiralStairs or StairsUp or StairsDown => (m.which_staircase_index & 3) + 1,
            _ => -1,
        };
        if (way < 0)
            return;
        int high = HighBytes?.GetValue(null) is int[] all && all[way] >= 0 ? all[way] : m.dungeon_room_index >> 8;
        m.dungeon_room_index = (ushort)(high << 8 | m.Get_dung_hdr_travel_destinations(way));
    }

    // He drops in from just above the room he falls into. The game takes the place he is at for the room above it, when it is not
    // one of its own, and puts all of it a room too low.
    private static void Land()
    {
        const int Bounds = 0x600, BoundsCount = 4;
        var m = Game.Memory;
        int row = (m.dungeon_room_index & 0x7ff) >> 4, off = (row - (m.link_y_coord + Head) / RoomSize) * RoomSize;
        if (off == 0)
            return;
        m.link_y_coord = (ushort)(m.link_y_coord + off);
        m.BG2VOFS_copy2 = (ushort)(m.BG2VOFS_copy2 + off);
        for (int i = 0; i < BoundsCount; i++)
            m.SetWord(Bounds + i * 2, (ushort)(m.Word(Bounds + i * 2) + off));
    }

    // He goes down a little above the hole. From one near the top of a room, on a joined floor, that is the room above it: the view and
    // its limits are taken for that one, so he lands a room below the picture. They are put on the room he falls into.
    private static void InPicture()
    {
        const int BoundsY = 0x600, BoundsCount = 4, First = 1, Last = 3, Line = 0x77, Apart = 2, Rows = 16;
        var m = Game.Memory;
        int Row(int i) => m.Word(BoundsY + i * 2) / RoomSize;
        if (Row(First) != Row(Last) || (Row(First) + 1) % Rows != (m.dungeon_room_index >> 4) % Rows)
            return;
        for (int i = 0; i < BoundsCount; i++)
            m.SetWord(BoundsY + i * 2, (ushort)(m.Word(BoundsY + i * 2) + RoomSize));
        int half = m.quadrant_fullsize_y >> 1;
        int top = (short)m.Word(BoundsY + half * 2), bottom = (short)m.Word(BoundsY + (half + 2) * 2);
        int y = Math.Clamp((int)(short)m.BG2VOFS_copy2, Math.Min(top, bottom), Math.Max(top, bottom));
        Exits.Move(m, (short)m.BG2HOFS_copy2, y);
        int down = (y - (short)m.Word(BoundsY + First * 2)) + Line;
        (m.camera_y_coord_scroll_low, m.camera_y_coord_scroll_hi) = ((ushort)down, (ushort)(down + Apart));
    }

    private void Match(Border x)
    {
        bool Is(int room, int door) => (Game.Memory.Get_save_dung_info(room) & 0x8000 >> door) != 0;
        void Open(int room, int door) => Game.Memory.Set_save_dung_info(room, (ushort)(Game.Memory.Get_save_dung_info(room) | 0x8000 >> door));
        int a = _rooms.Now(x.RoomA), b = _rooms.Now(x.RoomB);
        if (!Is(a, x.DoorA) && !Is(b, x.DoorB) && !Is(x.RoomA, x.DoorA) && !Is(x.RoomB, x.DoorB))
            return;
        Open(a, x.DoorA);
        Open(b, x.DoorB);
        Open(x.RoomA, x.DoorA);
        Open(x.RoomB, x.DoorB);
    }
}
