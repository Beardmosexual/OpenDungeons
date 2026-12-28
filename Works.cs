using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// What a room does once: a wall that moves out of the way, water let in or out. The game does it with a whole level of the
/// room, which joined rooms share. Link waits meanwhile, as in the game.
/// </summary>
public sealed class Works
{
    private const int Level = Painter.Level, Side = 64, AllLit = 4, Slow = 0x30;
    private const byte Rumble = 7, Quiet = 5, Done = 0x1b, Flows = 0x2f, Drains = 0x2e;
    // Frames the water takes, and tiles it goes at a time then.
    private const int WaterFrames = 150, FaceSteps = 5, FaceFrames = 4;
    // Its spout: as it comes out, nearly there, there. The hole it goes by.
    private const int Pouring = 0x1664, Nearly = 0x168c, Full = 0x16b4, Drain = 0x1438;

    private readonly Fit _fit;
    private readonly Painter _painter;
    // The work under way: its room, what it is, how far it has got (a wall: 256ths of a pixel; water: frames).
    private int _room = -1, _at;
    private bool _wall, _right;
    private List<int> _order;

    public Works(Fit fit, Painter painter) => (_fit, _painter) = (fit, painter);

    public bool IsBusy => _room >= 0;
    public bool IsWall => _wall;

    public void Clear() => (_room, _at, _order) = (-1, 0, null);

    public int[] Save() => _room < 0 ? Array.Empty<int>() : new[] { _room, _at, _wall ? 1 : 0 };

    public void Restore(int[] saved)
    {
        Clear();
        if (saved is { Length: 3 })
            (_room, _at, _wall) = (saved[0], saved[1], saved[2] != 0);
    }

    /// <summary>Before a game frame of play. <paramref name="room"/>: the one the game has loaded, Link's too.</summary>
    public void Step(FloorMap map, int room)
    {
        var m = Game.Memory;
        if (_room >= 0 && _room != room)
            Clear();
        if (room < 0)
            return;
        var rules = map.Rules[room];
        if (_room < 0)
        {
            bool worked = m.dung_flag_statechange_waterpuzzle != 0;
            if (rules.Wall is { } wall && (m.dung_savegame_state_bits & wall.Bit) == 0 && (worked || Lit() >= AllLit) && _fit.Under.TryGetValue(room, out var under) && under.Count > 0)
            {
                m.dung_savegame_state_bits |= (ushort)wall.Bit;
                (_room, _at, _wall) = (room, 0, true);
                m.sound_effect_ambient = Rumble;
                Loosen(under, wall.Right);
            }
            else if (rules.Fills is { } fills && worked && (m.dung_savegame_state_bits & Fit.Turned) == 0 && _fit.Water.ContainsKey(room))
            {
                m.dung_savegame_state_bits |= Fit.Turned;
                (_room, _at, _wall) = (room, 0, false);
                m.sound_effect_2 = Done;
                m.sound_effect_1 = fills ? Flows : Drains;
            }
            else
                return;
            m.dung_flag_statechange_waterpuzzle = 0;
        }
        if (_wall)
            Slide(_fit.Under[room], rules.Wall.Value.Right);
        else
            Flow(_fit.Water[room], rules.Fills.Value);
        m.flag_is_link_immobilized = (byte)(_room >= 0 ? 1 : 0);
    }

    private static int Lit() => Enumerable.Range(0, 16).Count(i => (Game.Memory.Get_dung_object_tilemap_pos(i) & 0x8000) != 0);

    // ---- The wall ----

    // Into the lower level, seen where there is no floor yet: a column of floor goes along behind it.
    private void Loosen(Dictionary<int, ushort> under, bool right)
    {
        int back = right ? under.Keys.Min(i => i % Side) : under.Keys.Max(i => i % Side), behind = back + (right ? -1 : 1);
        foreach (var (at, floor) in under)
        {
            _painter.Set(Level + at, Painter.Get(at));
            // (Its ends go in behind the walls it is between.)
            _painter.Set(at, Fit.IsWall(Painter.Behavior(Painter.Get(at / Side * Side + behind)))
                || under.TryGetValue(at / Side * Side + back, out ushort end) && Fit.IsWall(Painter.Behavior(end)) ? floor : Painter.Nothing);
            if (at % Side == back)
                _painter.Set(Level + at - back + behind, floor);
        }
    }

    private void Slide(Dictionary<int, ushort> under, bool right)
    {
        _right = right;
        var m = Game.Memory;
        int x0 = under.Keys.Min(i => i % Side), wide = under.Keys.Max(i => i % Side) - x0 + 1, before = _at >> 11;
        _at += Slow;
        int now = _at >> 11;
        for (int n = before; n < Math.Min(now, wide); n++)
            Floor(under, right ? x0 + n : x0 + wide - 1 - n);
        int off = _at >> 8, shake = (m.frame_counter & 1) != 0 ? -1 : 1;
        bool done = now >= wide;
        // The game puts the lower level this far from the upper one while this is on.
        m.dung_hdr_collision_2_mirror = (byte)(done ? 0 : 1);
        m.dung_floor_x_offs = (ushort)(done ? 0 : right ? -off : off);
        m.bg1_x_offset = (ushort)(done ? 0 : shake);
        m.bg1_y_offset = (ushort)(done ? 0 : -shake);
        m.flag_unk1 = (byte)(done ? 0 : 1);
        if (!done)
            return;
        for (int i = 0; i < Level; i++)
            if (Painter.Get(Level + i) != Painter.Nothing)
                _painter.Set(Level + i, Painter.Nothing);
        (m.sound_effect_2, m.sound_effect_ambient) = (Done, Quiet);
        Clear();
    }

    /// <summary>What a tile of the room looks like: a wall on its way is in the other level.</summary>
    public ushort Look(int at)
    {
        ushort word = Painter.Get(at);
        if (_room < 0 || !_wall || !_fit.Under.TryGetValue(_room, out var under) || !under.TryGetValue(at, out ushort floor))
            return word;
        int gone = _at + (4 << 8) >> 11, from = at + (_right ? -gone : gone);
        return from / Side == at / Side && _fit.Walls[_room].TryGetValue(from, out ushort wall) ? wall : floor;
    }

    private void Floor(Dictionary<int, ushort> under, int column)
    {
        var wall = _fit.Walls[_room];
        foreach (var (at, floor) in under)
            if (at % Side == column)
            {
                _painter.Set(at, floor);
                // (Stairs behind it are stairs already.)
                if (Game.Memory.dung_bg2_attr_table[at] == Painter.Behavior(wall[at]))
                    Game.Memory.dung_bg2_attr_table[at] = Painter.Behavior(floor);
            }
    }

    // ---- The water ----

    private void Flow(Dictionary<int, ushort> water, bool fills)
    {
        var m = Game.Memory;
        int from = fills ? (m.word_7E047C >> 1) + Side * 6 + 1 : MiddleOfPool();
        // It comes from its spout tile by tile, and goes last by the hole.
        if (_order == null)
        {
            // Only what is water, by the spout: the rest is not to be seen.
            var there = water.Where(t => Painter.Behavior(t.Value) is 8 or 9).Select(t => t.Key).ToList();
            foreach (int i in water.Keys.Except(there))
                Pour(i, fills ? water[i] : Painter.Nothing);
            _order = Spread(there, from, !fills);
        }
        if (!fills && _at == 0)
            Draw(from - Side * 2 - 2, Drain, 4, 4);
        int start = fills ? FaceSteps * FaceFrames : 0;
        if (fills && _at < start && _at % FaceFrames == 0)
            Draw((m.word_7E047C >> 1) + Side * 2, Pouring, 4, _at / FaceFrames + 1);
        int Part(int frame) => (int)Math.Min(_order.Count, (long)_order.Count * Math.Max(0, frame - start) / WaterFrames);
        for (int i = Part(_at); i < Part(_at + 1); i++)
            Pour(_order[i], fills ? water[_order[i]] : Painter.Nothing);
        _at++;
        if (fills && _at == start + WaterFrames - 8)
            Draw((m.word_7E047C >> 1) + Side * 2, Nearly, 4, 5);
        if (_at <= start + WaterFrames)
            return;
        if (fills)
        {
            Draw((m.word_7E047C >> 1) + Side * 2, Full, 4, 5);
            StairsIn();
        }
        else
            StairsOut();
        Clear();
    }

    private void Pour(int at, ushort word)
    {
        _painter.Set(Level + at, word);
        Game.Memory.Set_dung_bg1_attr_table(at, Painter.Behavior(word));
    }

    // The game has the middle of the water in the world.
    private static int MiddleOfPool()
    {
        var m = Game.Memory;
        return ((m.water_hdma_var1 & 0x1ff) >> 3) * Side + ((m.water_hdma_var0 & 0x1ff) >> 3);
    }

    private static List<int> Spread(IEnumerable<int> tiles, int from, bool last)
    {
        int x = from % Side, y = from / Side;
        var left = tiles.ToHashSet();
        var order = new List<int>();
        // As far as it has to go; what is not next to any of it, by how far away it is.
        while (left.Count > 0)
        {
            int Far(int i) => (i % Side - x) * (i % Side - x) + (i / Side - y) * (i / Side - y);
            var next = new Queue<int>();
            next.Enqueue(left.MinBy(Far));
            left.Remove(next.Peek());
            while (next.TryDequeue(out int i))
            {
                order.Add(i);
                foreach (int to in new[] { i % Side > 0 ? i - 1 : -1, i % Side < Side - 1 ? i + 1 : -1, i - Side, i + Side })
                    if (left.Remove(to))
                        next.Enqueue(to);
            }
        }
        if (last)
            order.Reverse();
        return order;
    }

    private void Draw(int at, int from, int wide, int high)
    {
        for (int i = 0; i < wide * high; i++)
            _painter.Set(at + i / wide * Side + i % wide, Fit.Drawing(from, i));
    }

    private static void Kinds(int at, params byte[] kinds)
    {
        for (int i = 0; i < kinds.Length; i++)
            Game.Memory.dung_bg2_attr_table[at + i] = kinds[i];
    }

    // The stairs by the water lead into it, and those by a dry pool down to its floor, as the game leaves them.
    private static void StairsIn()
    {
        var m = Game.Memory;
        for (int j = 0; j < m.dung_num_interpseudo_upnorth_stairs; j += 2)
        {
            int at = m.Get_dung_stairs_table_1(j >> 1);
            Kinds(at, 3, 0, 0, 3);
            Kinds(at + Side, 8, 8, 8, 8);
            Kinds(Level + at, 3, 10, 10, 3);
            for (int y = 1; y < 4; y++)
                Kinds(Level + at + y * Side, 8, 8, 8, 8);
        }
        for (int j = 0; j < m.dung_num_stairs_wet; j += 2)
        {
            int at = m.Get_dung_stairs_table_2(j >> 1);
            Kinds(at + 3 * Side, 3, 0, 0, 3);
            Kinds(Level + at + 3 * Side, 3, 10, 10, 3);
            Kinds(at + 2 * Side, 8, 8, 8, 8);
            for (int y = 0; y < 3; y++)
                Kinds(Level + at + y * Side, 8, 8, 8, 8);
        }
        // Steps broken off above a dry pool are reached by the water; the water's own picture has a wall there.
        int broken = new[] { m.dung_num_inroom_upnorth_stairs, m.dung_num_inroom_southdown_stairs, m.dung_num_interpseudo_upnorth_stairs }.FirstOrDefault(n => n != 0);
        for (int j = broken; j < m.dung_some_stairs_unk4; j += 2)
            Kinds(Level + m.Get_dung_stairs_table_1(j >> 1), 3, 10, 10, 3);
    }

    private static void StairsOut()
    {
        var m = Game.Memory;
        for (int j = 0; j < m.dung_num_inroom_upnorth_stairs_water; j += 2)
            Out(m.Get_dung_stairs_table_1(j >> 1));
        for (int j = 0; j < m.dung_num_inroom_upsouth_stairs_water; j += 2)
            Out(m.Get_dung_stairs_table_2(j >> 1));

        static void Out(int at)
        {
            Kinds(at + Side + 1, 0x1d, 0x1d);
            Kinds(at + Side * 2 + 1, 0x1d, 0x1d);
        }
    }
}
