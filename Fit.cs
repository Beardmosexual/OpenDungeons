using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Joined rooms show their two levels one way. Those that are made for another are changed as the game draws them: a wall that
/// moves is put in the upper level, water that is not there yet is kept out of the lower one.
/// </summary>
public sealed class Fit
{
    private const int Level = Painter.Level, Bombed = 0x65, BombedBit = 0x1000, Cracked = 0x62, Deep = 8, Moving = 9, Face = 0x162c, Hole = 0x5aa, HoleEdge = 0x63c, HoleSide = 0x648, Side = 64;
    /// <summary>The bit a room keeps for its water let in or out.</summary>
    public const int Turned = 0x800;

    /// <summary>The floor under a wall that moves, by its place.</summary>
    public readonly Dictionary<int, Dictionary<int, ushort>> Under = new();
    /// <summary>That wall.</summary>
    public readonly Dictionary<int, Dictionary<int, ushort>> Walls = new();
    /// <summary>The water a room can have, by its place in the lower level.</summary>
    public readonly Dictionary<int, Dictionary<int, ushort>> Water = new();

    // Where a room's lower level is seen by itself (its left, top, right and bottom tiles), and the quarters where it is seen through the upper one.
    private readonly Dictionary<int, (int X0, int Y0, int X1, int Y1)> _holes = new();
    private readonly Dictionary<int, int> _through = new();

    private readonly List<FloorMap> _maps;
    private readonly HashSet<int> _told = new();

    public Fit(List<FloorMap> maps)
    {
        _maps = maps;
        foreach (var (room, upper, x, y, high, kind) in Steps)
            if (maps.Find(m => m.Plan.Rooms.Contains(room)) is { } map)
                for (int i = 0; i < high * 2; i++)
                    Game.World.Tiles.SetInRoom((RoomId)map.Copy(room), x + i % 2, y + i / 2, (TileBehavior)kind, !upper);
        Game.Events.World.RoomDrawn.Subscribe(e => Drawn((int)e.Room.Id));
    }

    /// <summary>Tiles as the game file has them: what its objects are drawn from.</summary>
    public static ushort Drawing(int from, int index)
    {
        var data = Game.Data.Assets.Get("kPredefinedTileData");
        int at = (from >> 1) * 2 + index * 2;
        return (ushort)(data[at] | data[at + 1] << 8);
    }

    private static bool IsThere(ushort word) => (word & 0x3ff) is not (0 or Painter.Nothing);

    public static bool IsWall(byte kind) => kind is >= 1 and <= 4 or 0x43;

    private void Drawn(int copy)
    {
        var map = _maps.Find(x => x.Original(copy) >= 0);
        if (map == null)
            return;
        var m = Game.Memory;
        int room = map.Original(copy);
        var rules = map.Rules[room];
        m.dung_hdr_bg2_properties = (byte)map.Background;
        if (rules.Wall is { } wall)
        {
            var (under, tiles) = (Under[room] = new(), Walls[room] = new());
            bool moved = (m.dung_savegame_state_bits & wall.Bit) != 0;
            for (int i = 0; i < Level; i++)
            {
                ushort word = m.Get_dung_bg1(i);
                if (!IsThere(word))
                    continue;
                (under[i], tiles[i]) = (m.Get_dung_bg2(i), word);
                // (What is behind it shows by its corners.)
                if (!moved)
                    m.Set_dung_bg2(i, word);
                m.Set_dung_bg1(i, moved ? Painter.Nothing : under[i]);
            }
            m.dung_hdr_collision_2_mirror = 0;
        }
        if (rules.Fills is { } fills)
        {
            var water = Water[room] = new();
            bool turned = (m.dung_savegame_state_bits & Turned) != 0;
            for (int i = 0; i < Level; i++)
            {
                ushort word = m.Get_dung_bg1(i);
                if (IsThere(word))
                    water[i] = word;
                if (turned != fills)
                    m.Set_dung_bg1(i, Painter.Nothing);
            }
            if (turned && fills)
                for (int i = 0; i < 20; i++)
                    m.Set_dung_bg2((m.word_7E047C >> 1) + i / 4 * Side + i % 4, Drawing(Face, i));
        }
        else if (map.Background == RoomBackground.Translucent && rules.Background is not (RoomBackground.Translucent or RoomBackground.Off or RoomBackground.Dark))
        {
            // Its lower level is only seen where there is no upper one: here it would be seen through it.
            for (int i = 0; i < Level; i++)
            {
                ushort word = m.Get_dung_bg1(i);
                if (!IsThere(word) || !IsThere(m.Get_dung_bg2(i)))
                    continue;
                byte kind = Painter.Behavior(word);
                if (!_told.Contains(copy) && !IsWall(kind) && !rules.DoorTiles.Contains(i))
                    Game.World.Tiles.SetInRoom((RoomId)copy, i % Side, i / Side, (TileBehavior)kind, true);
                m.Set_dung_bg1(i, Painter.Nothing);
            }
            _told.Add(copy);
        }
        if (map.Background == RoomBackground.Translucent)
            Tell(room);
        if (room == Bombed && !Hack.On && (m.dung_savegame_state_bits & BombedBit) != 0)
            Open();
    }

    private void Tell(int room)
    {
        var m = Game.Memory;
        var (x0, y0, x1, y1, quarters) = (Side, Side, -1, -1, 0);
        for (int i = 0; i < Level; i++)
        {
            if (!IsThere(m.Get_dung_bg1(i)))
                continue;
            int x = i % Side, y = i / Side;
            if (IsThere(m.Get_dung_bg2(i)))
                quarters |= Painter.Behavior(m.Get_dung_bg1(i)) is Deep or Moving ? 1 << x / 32 + y / 32 * 2 : 0;
            else
                (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
        }
        _through[room] = quarters;
        _holes.Remove(room);
        if (x1 >= 0)
            _holes[room] = (x0, y0, x1, y1);
    }

    /// <summary>
    /// The screen shows water seen through itself one way, and what is under a floor another: that one goes first while some of it
    /// is in sight. <paramref name="seen"/>: whether any of a rectangle of the floor is, in pixels from its top left.
    /// </summary>
    public bool IsUnder(FloorMap map, int here, Func<int, int, int, int, bool> seen) =>
        map.Background == RoomBackground.Translucent && !(here >= 0 && IsThrough(map.Zones[here])) && map.Plan.Rooms.Any(r => _holes.TryGetValue(r, out var h)
            && seen(map.RoomX(r) + h.X0 * 8, map.RoomY(r) + h.Y0 * 8, map.RoomX(r) + h.X1 * 8 + 8, map.RoomY(r) + h.Y1 * 8 + 8));

    /// <summary>A part of a room with water seen through itself.</summary>
    public bool IsThrough(Zone zone) => _through.TryGetValue(zone.Room, out int quarters) && zone.Quarters.Any(q => (quarters >> q & 1) != 0);

    // The floor a bomb went through: the light falls on to the floor below.
    private static void Open()
    {
        var m = Game.Memory;
        var cracked = Enumerable.Range(0, Level).Where(i => Painter.Behavior(m.Get_dung_bg2(i)) == Cracked).ToList();
        if (cracked.Count == 0)
            return;
        // (The middle of it is what a bomb goes through.)
        int x0 = cracked.Min(i => i % Side) - 1, x1 = x0 + 3, y0 = cracked.Min(i => i / Side) - 1, y1 = y0 + 3;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                m.Set_dung_bg2(y * Side + x, y == y0 ? Drawing(HoleEdge, x == x0 ? 0 : x == x1 ? 2 : 1) : y == y1 ? Drawing(HoleEdge, x == x0 ? 3 : x == x1 ? 5 : 4)
                    : x == x0 ? Drawing(HoleSide, 0) : x == x1 ? Drawing(HoleSide, 1) : Drawing(Hole, 0));
    }

    // A doorway on the lower level of one room and the upper one of the next: some of it is on both, for Link to change in.
    private const byte UpAndDown = 0x84, LeftAndRight = 0x85;
    private static readonly (int Room, bool Upper, int X, int Y, int High, byte Kind)[] Steps =
    {
        (0x66, true, 15, 59, 5, UpAndDown), (0x76, false, 15, 0, 4, UpAndDown),
        (0x62, true, 0, 32, 2, LeftAndRight),   // from the castle's hall to the room east of it
    };

    /// <summary>The same for the room Link comes in by, which the game has made already.</summary>
    public static void Join(int room)
    {
        foreach (var s in Steps)
            if (s.Room == room)
                for (int i = 0; i < s.High * 2; i++)
                    Game.Memory.dung_bg2_attr_table[(s.Upper ? 0 : Level) + (s.Y + i / 2) * Side + s.X + i % 2] = s.Kind;
    }

    /// <summary>The room with a floor to bomb keeps it when it is done. (The game knows the room by its number.)</summary>
    public static void Keep(int room)
    {
        var m = Game.Memory;
        if (room != Bombed || Hack.On || (m.dung_savegame_state_bits & BombedBit) != 0)
            return;
        for (int i = 0; i < Level; i++)
            if (m.dung_bg2_attr_table[i] == Cracked)
                return;
        m.dung_savegame_state_bits |= BombedBit;
    }

    // ---- States ----

    public int[][] Save(IEnumerable<int> rooms) => rooms.SelectMany(r => new[] { (Under, 0), (Water, 1), (Walls, 4) }.Where(p => p.Item1.ContainsKey(r))
        .Select(p => new[] { p.Item2, r }.Concat(p.Item1[r].SelectMany(t => new[] { t.Key, (int)t.Value })).ToArray())
        .Append(_holes.TryGetValue(r, out var h) ? new[] { 2, r, h.X0, h.Y0, h.X1, h.Y1, _through[r] } : new[] { 3, r, _through.GetValueOrDefault(r) })).ToArray();

    public void Restore(int[][] saved)
    {
        foreach (var line in saved ?? Array.Empty<int[]>())
        {
            if (line[0] is 2 or 3)
            {
                _through[line[1]] = line[^1];
                if (line[0] == 2)
                    _holes[line[1]] = (line[2], line[3], line[4], line[5]);
                continue;
            }
            var tiles = (line[0] == 0 ? Under : line[0] == 1 ? Water : Walls)[line[1]] = new();
            for (int i = 2; i + 1 < line.Length; i += 2)
                tiles[line[i]] = (ushort)line[i + 1];
        }
    }
}
