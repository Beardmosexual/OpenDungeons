using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The tops of the walls: what fills a room round its walls, the same tile everywhere, and the tops of the pillars standing in
/// them. Dark in every room, lit or not. Known once the game has had the room as the current one.
/// </summary>
public sealed class Tops
{
    /// <summary>A piece of the shade, in pixels from a quarter's top left.</summary>
    public readonly record struct Piece(int X, int Y, int W, int H, float Alpha, float Even);

    private const int Side = 64, Quarter = 256, Soft = 6, Levels = 24, Steps = 4;

    private readonly Dictionary<int, bool[]> _tops = new();
    // Where the tops of the pillars standing in them are: a pillar's is two tiles wide.
    private readonly Dictionary<int, bool[]> _caps = new();
    private readonly Dictionary<int, List<Piece>[]> _pieces = new();
    // Where there is something of a room's upper level: a bridge, a ledge. The lower one is seen where there is not.
    private readonly Dictionary<int, bool[]> _upper = new();

    /// <summary>What is known of some rooms, for a state: a line for each, four tiles a letter.</summary>
    public string[] Save(IEnumerable<int> rooms) => Save(_tops, rooms);

    /// <summary>The same for their upper levels.</summary>
    public string[] SaveUpper(IEnumerable<int> rooms) => Save(_upper, rooms);

    /// <summary>The same for their pillars.</summary>
    public string[] SaveCaps(IEnumerable<int> rooms) => Save(_caps, rooms);

    private static string[] Save(Dictionary<int, bool[]> known, IEnumerable<int> rooms) => rooms.Where(known.ContainsKey).Select(r => r + ":" + string.Concat(Enumerable.Range(0, Side * Side / 4)
        .Select(i => "0123456789abcdef"[Enumerable.Range(0, 4).Sum(k => known[r][i * 4 + k] ? 1 << k : 0)]))).ToArray();

    public void Restore(string[] tops, string[] upper, string[] caps)
    {
        Restore(_caps, caps);
        Restore(_tops, tops);
        Restore(_upper, upper);
    }

    private void Restore(Dictionary<int, bool[]> known, string[] saved)
    {
        foreach (string line in saved ?? Array.Empty<string>())
        {
            var parts = line.Split(':');
            if (parts.Length != 2 || parts[1].Length != Side * Side / 4 || !int.TryParse(parts[0], out int room))
                continue;
            known[room] = Enumerable.Range(0, Side * Side).Select(i => ("0123456789abcdef".IndexOf(parts[1][i / 4]) >> i % 4 & 1) != 0).ToArray();
            Forget(room);
        }
    }

    public bool Knows(int room) => _tops.ContainsKey(room);

    /// <summary>The room the game has loaded. On the way into it only its tiles are there: what each is goes by the tile then.
    /// <paramref name="words"/>: its upper tiles as they look, when some are on their way.</summary>
    public void Look(int room, Func<int, ushort> words = null)
    {
        const int Tile = 0x3ff;
        var m = Game.Memory;
        if (words == null && HasMovingWall())
        {
            Look(room, Seen, i => m.Get_attributes_for_tile(Seen(i) & Tile), m.dung_hdr_bg2_properties);
            return;
        }
        Look(room, words ?? (i => m.Get_dung_bg2(i)), words != null ? i => Painter.Behavior(words(i)) : m.submodule_index == 0 ? i => m.dung_bg2_attr_table[i] : i => m.Get_attributes_for_tile(m.Get_dung_bg2(i) & Tile), m.dung_hdr_bg2_properties);
    }

    // A wall that moves aside, until it has: it is on the other level, in front of the way it hides, and its own top with it.
    private static bool HasMovingWall()
    {
        const int First = 28, Last = 29;
        return Game.Memory.Get_dung_hdr_tag(0) is >= First and <= Last || Game.Memory.Get_dung_hdr_tag(1) is >= First and <= Last;
    }

    // The tile seen in such a room.
    private static ushort Seen(int i)
    {
        const int Tile = 0x3ff, Nothing = 0x1ec;
        var m = Game.Memory;
        int x = i % Side + ((short)m.dung_floor_x_offs + 4 >> 3);
        return (uint)x < Side && m.Get_dung_bg1(i / Side * Side + x) is var word && (word & Tile) is not (0 or Nothing) ? word : m.Get_dung_bg2(i);
    }

    /// <summary>The same. <paramref name="words"/>: its lower tile map, <paramref name="kinds"/>: its tile behaviors,
    /// <paramref name="layers"/>: how its two levels show, the room's own setting.</summary>
    public void Look(int room, Func<int, ushort> words, Func<int, byte> kinds, int layers)
    {
        // (The tile with nothing on it.)
        const int Tile = 0x3ff, Nothing = 0x1ec;
        // One level only, the dark, or the other one in front of it: 0, 2, 3.
        // (4 and 7: the lower one is seen through the upper.)
        bool both = layers is 1 or 5 or 6;
        if (!_upper.TryGetValue(room, out var upper))
            _upper[room] = upper = new bool[Side * Side];
        for (int i = 0; i < upper.Length; i++)
            upper[i] = both && (words(i) & Tile) is not (0 or Nothing) and var tile && !IsGrating(room, tile);
        // The tile and its colors, whichever way round and behind or before the sprites.
        const int Look = 0x1fff;
        var now = new bool[Side * Side];
        int last = Side * Side - 1;
        int top = new[] { words(0) & Look, words(Side - 1) & Look, words(last - Side + 1) & Look, words(last) & Look }.GroupBy(w => w).MaxBy(g => g.Count()).Key;
        int all = 0, solid = 0;
        for (int i = 0; i <= last; i++)
            if (now[i] = (words(i) & Look) == top)
            {
                all++;
                if (kinds(i) is 0x01 or >= 0x80 and <= 0x8f)
                    solid++;   // (a passage goes on under it)
            }
        // A room with something else in its corners has none.
        if (solid * 10 < all * 9)
            Array.Clear(now);
        var caps = new bool[Side * Side];
        for (int i = 0; i <= last; i++)
            caps[i] = IsCap(words(i), out int dx, out int dy) && IsAt(now, i % Side + dx, i / Side + dy);
        if (IsTowerRoom(room) && IsTower(words) != _towers.Contains(room))
        {
            if (!_towers.Remove(room))
                _towers.Add(room);
            Forget(room);
        }
        if (_tops.TryGetValue(room, out var before) && now.AsSpan().SequenceEqual(before) && _caps.TryGetValue(room, out before) && caps.AsSpan().SequenceEqual(before))
            return;
        _tops[room] = now;
        _caps[room] = caps;
        Forget(room);
    }

    /// <summary>The shade of a quarter of a room (0 to 3, left to right and down); none when it is not known.</summary>
    public List<Piece> Of(int room, int quarter)
    {
        if (!_tops.TryGetValue(room, out var tops))
            return null;
        if (!_pieces.TryGetValue(room, out var quarters))
            _pieces[room] = quarters = new List<Piece>[4];
        return quarters[quarter] ??= Make(tops, CapsOf(room), HasLine(room), HasRound(room), (quarter & 1) * Quarter, (quarter >> 1) * Quarter);
    }

    // ---- The rooms at the top of the castle's tower and of Ganon's ----

    /// <summary>The castle tower's highest room, and the one like it in Ganon's: their windows and what is round them show the plain sky.
    /// Round them it is dark instead, as if it were a wall's top, and the windows stay.</summary>
    public static bool IsTowerRoom(int room) => room is 0x20 or 0x0d;

    /// <summary>The color next to its walls.</summary>
    public const int Red = 19, Green = 17, Blue = 12;

    // The quarter it fills, and the darkness round it: so many steps of so many pixels, from its color to black.
    private const int Rings = 6, Ring = 4, Past = 256, Tile = 8, Strip = 352, StripEnd = 448;
    private static readonly List<(Piece Place, float Light)>[] _round = new List<(Piece, float)>[2];

    /// <summary>What is round the tower's room, in pixels from the room's top left: how much is left of the color in each piece.
    /// <paramref name="up"/>: how far up its tiles are shown.</summary>
    public static List<(Piece Place, float Light)> Round(int up = Up)
    {
        if (_round[up] != null)
            return _round[up];
        const int Down = Quarter, Bottom = 240;
        // (Next to it lies a strip of another room, never entered: that stays as it is.)
        var round = new List<(Piece, float)>();
        for (int y = 0; y < Bottom; y++)
            for (int x = -Past, end; x < Side * Tile; x = end)
            {
                float light = Outside(x, y + up);
                for (end = x + 1; end < Side * Tile && Outside(end, y + up) == light;)
                    end++;
                if (light < 0)
                    continue;
                int same = round.FindLastIndex(r => r.Item1.X == x && r.Item1.W == end - x && r.Item1.Y + r.Item1.H == Down + y && r.Item2 == light);
                if (same >= 0)
                    round[same] = (round[same].Item1 with { H = round[same].Item1.H + 1 }, light);
                else
                    round.Add((new Piece(x, Down + y, end - x, 1, 1, 1), light));
            }
        return _round[up] = round;
    }

    // The tops of the pillars between its windows, a tile of each: those above, and those at the left and the right.
    private const int TowerCap = 0x180, TowerSide = 0x181, SkyTile = 0x0c9;
    private static readonly bool[] _towerCaps = CapsOfTower(), _sky = Enumerable.Range(0, Side * Side)
        .Select(i => i % Side < Side / 2 && i / Side is >= Side / 2 and < Side - 2 && Outside(i % Side * Tile + 3, i / Side * Tile - Quarter + 3) >= 0 && Outside(i % Side * Tile + 4, i / Side * Tile - Quarter + 4) >= 0).ToArray();

    private static bool[] CapsOfTower()
    {
        const int Above = 36, Left = 2, Right = 29;
        var caps = new bool[Side * Side];
        foreach (int x in new[] { 9, 15, 21 })
            caps[Above * Side + x] = caps[Above * Side + x + 1] = true;
        foreach (int y in new[] { 43, 49, 55 })
            foreach (int x in new[] { Left, Right })
                caps[y * Side + x] = caps[(y + 1) * Side + x] = true;
        return caps;
    }

    // A hack can have another room there.
    private static bool IsTower(Func<int, ushort> words)
    {
        const int Number = 0x3ff;
        return Enumerable.Range(0, Side * Side).All(i => !_towerCaps[i] || (words(i) & Number) is TowerCap or TowerSide)
            && Enumerable.Range(Side / 2 + 4, Side / 2 - 6).All(y => (words(y * Side) & Number) == SkyTile);
    }

    private readonly HashSet<int> _towers = new();

    /// <summary>A room is one at the top of a tower, as the game has it.</summary>
    public bool HasRound(int room) => _towers.Contains(room);

    /// <summary>How dark the pillars between its windows are at a point.</summary>
    public static float OnTower(int x, int y) => OnPillar(_sky, _towerCaps, x, y);

    // How much of the color there is at a point of its quarter, -1 inside its walls.
    private static float Outside(int x, int y)
    {
        // Its walls: how far they are from its middle, above and at the sides, and where those go that run aslant.
        const float Middle = 128, Wide = 112, Top = 32, Slant = 24, Half = 0.7071f, Outline = 0.5f;
        float wide = Math.Abs(x + 0.5f - Middle), down = y + 0.5f, off = Math.Max(Math.Max(wide - Wide, (wide - down - Slant) * Half), Top - down);
        // (Aslant it takes the wall's own dark outline too: a filter mixes that with the sky behind it.)
        if (off <= 0 && (wide - down - Slant) * Half > -Outline && wide < Wide && down > Top)
            off = Outline / 2;
        return off <= 0 || x is >= Strip and < StripEnd ? -1 : Math.Max(0, 1 - MathF.Floor(off / Ring) / Rings);
    }

    private bool IsRound(int room, int x, int y) => HasRound(room) && y >= Quarter && y < Quarter + 240 && Outside(x, y - Quarter + Up) >= 0;

    private bool[] CapsOf(int room) => HasRound(room) ? _towerCaps : _caps.GetValueOrDefault(room);

    // What is under these is seen through them: the gratings in Misery Mire, and in Ganon's Tower.
    private static bool IsGrating(int room, int tile) => (room, tile) is (0xb3 or 0xc2, 0x0c6) or (0x9c or 0x9d, 0x013 or 0x040 or 0x041 or 0x042);

    /// <summary>A room's upper level hides its lower one at a point.</summary>
    public bool Covers(int room, int x, int y) => _upper.TryGetValue(room, out var upper) && upper[(y >> 3) * Side + (x >> 3)];

    /// <summary>How dark a point of a room is for it, 0 to 1.</summary>
    public float At(int room, int x, int y)
    {
        if ((uint)x >= Quarter * 2 || (uint)y >= Quarter * 2)
            return Work(room, x, y);
        if (room != _keptRoom)
        {
            if (!_kept.TryGetValue(room, out _keptAt))
            {
                if (_kept.Count >= MostKept)
                    _kept.Clear();
                _kept[room] = _keptAt = new float[4][];
            }
            _keptRoom = room;
        }
        ref var quarter = ref _keptAt[(int)((uint)y / Quarter * 2 + (uint)x / Quarter)];
        if (quarter == null)
            Array.Fill(quarter = new float[Quarter * Quarter], -1);
        ref float known = ref quarter[(int)((uint)y % Quarter * Quarter + (uint)x % Quarter)];
        return known >= 0 ? known : known = Work(room, x, y);
    }

    // Worked out once for each pixel, until some room's tops change.
    private const int MostKept = 8;
    private readonly Dictionary<int, float[][]> _kept = new();
    private int _keptRoom = -1;
    private float[][] _keptAt;

    private void Forget(int room)
    {
        _pieces.Remove(room);
        _kept.Remove(room);
        _keptRoom = -1;
    }

    private float Work(int room, int x, int y) =>
        IsRound(room, x, y) ? 1 : _tops.TryGetValue(room, out var tops) ? Alpha(tops, CapsOf(room), x, y, HasRound(room)) : 0;

    /// <summary>Half of a pillar's top, the same tiles in every dungeon, and on which side of it the wall's top is.</summary>
    public static bool IsCap(int word, out int dx, out int dy)
    {
        const int Tile = 0x3ff, FlipX = 0x4000, FlipY = 0x8000;
        (dx, dy) = (word & Tile) switch
        {
            Cap => (0, (word & FlipY) != 0 ? 1 : -1),
            SideCap => ((word & FlipX) != 0 ? 1 : -1, 0),
            _ => (0, 0),
        };
        return dx != 0 || dy != 0;
    }

    /// <summary>The tiles of the pillars' tops: in the walls above and below, and in those at the sides.</summary>
    public const int Cap = 0x150, SideCap = 0x151;

    public static bool IsAt(bool[] tops, int x, int y) => x >= 0 && y >= 0 && x < Side && y < Side && tops[y * Side + x];

    /// <summary>Full on them, and a soft edge on what is next to them. <paramref name="caps"/>: the tiles of the pillars' tops, if known.</summary>
    public static float Alpha(bool[] tops, bool[] caps, int x, int y, bool tower = false) =>
        caps == null ? Alpha(tops, x, y) : Math.Max(Alpha(tops, x, y), tower ? OnTower(x, y) : OnPillar(tops, caps, x, y));

    // The same on a pillar: its top is dark, and what is in front of it less and less. The wall beside it stays as it is.
    private static float OnPillar(bool[] tops, bool[] caps, int x, int y)
    {
        // How far in the dark is full: from its sides, and from the wall's top.
        const int Tile = 8, In = 4, Deep = 5, Fade = 8;
        int tx = x >> 3, ty = y >> 3;
        for (int side = 0; side < 4; side++)
        {
            // Where the wall's top is.
            var (dx, dy) = side switch { 0 => (0, -1), 1 => (0, 1), 2 => (-1, 0), _ => (1, 0) };
            for (int before = 0; before < 2; before++)
            {
                int cx = tx + dx * before, cy = ty + dy * before;
                if (!IsAt(caps, cx, cy) || !IsAt(tops, cx + dx, cy + dy))
                    continue;
                // (Its other half is next to it.)
                bool first = IsAt(caps, cx + Math.Abs(dy), cy + Math.Abs(dx));
                if (!first && !IsAt(caps, cx - Math.Abs(dy), cy - Math.Abs(dx)))
                    continue;
                float across = ((dy != 0 ? x : y) & 7) + 0.5f + (first ? 0 : Tile), to = dx + dy < 0 ? 0.5f + ((dy != 0 ? y : x) & 7) : 7.5f - ((dy != 0 ? y : x) & 7);
                float off = Math.Max(0, Math.Max(In - across, across - (2 * Tile - In))), past = Math.Max(0, to + before * Tile - Deep);
                return Light.Fade(MathF.Sqrt(off * off + past * past), Fade);
            }
        }
        return 0;
    }

    /// <summary>Where the edge of a wall's top runs across a pillar's, it is still seen in the dark: a bright line, and a dark one
    /// next to it. How much of the light left there makes them as the rest, 1 elsewhere. Only in rooms that have them, see <see cref="HasLine"/>.</summary>
    public static float Even(bool[] tops, bool[] caps, int x, int y) => Even(EvenStep(tops, caps, x, y));

    private const float Bright = 0.71f, Dark = 1.36f;
    // The game shows a room's tiles one pixel further up than where they are: a line has to be met exactly.
    private const int Up = 1;

    // Steps of the bright line, then those of the dark one.
    private static float Even(int step) =>
        step == 0 ? 1 : step <= Steps ? 1 + (Bright - 1) * step / Steps : 1 + (Dark - 1) * (step - Steps) / Steps;

    private static int EvenStep(bool[] tops, bool[] caps, int x, int y)
    {
        const int Tile = 8, In = 4;
        int tx = x >> 3, ty = y >> 3;
        if (!IsAt(caps, tx, ty))
            return 0;
        for (int side = 0; side < 4; side++)
        {
            var (dx, dy) = side switch { 0 => (0, -1), 1 => (0, 1), 2 => (-1, 0), _ => (1, 0) };
            int to = dx + dy < 0 ? (dy != 0 ? y : x) & 7 : 7 - ((dy != 0 ? y : x) & 7);
            if (to > 1 || !IsAt(tops, tx + dx, ty + dy))
                continue;
            bool first = IsAt(caps, tx + Math.Abs(dy), ty + Math.Abs(dx));
            if (!first && !IsAt(caps, tx - Math.Abs(dy), ty - Math.Abs(dx)))
                continue;
            float across = ((dy != 0 ? x : y) & 7) + 0.5f + (first ? 0 : Tile), off = Math.Max(0, Math.Max(In - across, across - (2 * Tile - In)));
            int step = (int)MathF.Round(Light.Fade(off, In) * Steps);
            return to == 0 || step == 0 ? step : Steps + step;
        }
        return 0;
    }

    /// <summary>The rooms where the walls' tops have such an edge on pillars, by the set of tiles they are built of.</summary>
    public static bool HasLine(int room) => HasLine(Game.World.Rooms[(RoomId)room].Original);
    internal static bool HasLine(RoomDefinition d) => d.TileSet is 0 or 2 or 8 or 10;

    /// <summary>What a shade is, made as strong as <paramref name="much"/>, with its <see cref="Even"/>.</summary>
    public static float Shade(float alpha, float even, float much) => Math.Clamp(1 - (1 - alpha * much) * (1 + (even - 1) * much), 0, 1);

    private static float Alpha(bool[] tops, int x, int y)
    {
        int tx = x >> 3, ty = y >> 3;
        if (tops[ty * Side + tx])
            return 1;
        float near = Soft;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = tx + dx, ny = ty + dy;
                if (nx < 0 || ny < 0 || nx >= Side || ny >= Side || !tops[ny * Side + nx])
                    continue;
                float ax = dx < 0 ? (x & 7) + 0.5f : dx > 0 ? 7.5f - (x & 7) : 0, ay = dy < 0 ? (y & 7) + 0.5f : dy > 0 ? 7.5f - (y & 7) : 0;
                near = Math.Min(near, MathF.Sqrt(ax * ax + ay * ay));
            }
        // A wall that goes aslant climbs a tile at a time: each step is half a tile of it.
        for (int corner = 0; corner < 4; corner++)
        {
            int sx = (corner & 1) == 0 ? -1 : 1, sy = corner < 2 ? -1 : 1;
            if (!Step(tops, tx, ty, sx, sy) || !Step(tops, tx - sx, ty + sy, sx, sy) && !Step(tops, tx + sx, ty - sy, sx, sy))
                continue;
            float ax = sx < 0 ? (x & 7) + 0.5f : 7.5f - (x & 7), ay = sy < 0 ? (y & 7) + 0.5f : 7.5f - (y & 7);
            near = Math.Min(near, Math.Max(0, (ax + ay - 8) * 0.7071f));
        }
        return Light.Fade(near, Soft);
    }

    // A tile in the corner of two of them.
    private static bool Step(bool[] tops, int x, int y, int sx, int sy)
    {
        bool Is(int tx, int ty) => tx >= 0 && ty >= 0 && tx < Side && ty < Side && tops[ty * Side + tx];
        return x >= 0 && y >= 0 && x < Side && y < Side && !Is(x, y) && Is(x + sx, y) && Is(x, y + sy);
    }

    // In as few rectangles as come easily: rows of one shade, those under one another together.
    private static List<Piece> Make(bool[] tops, bool[] caps, bool line, bool tower, int left, int top)
    {
        // (Only what is next to a pillar's top asks for it: a floor's shade is made while the game runs.)
        var near = new bool[Side * Side];
        for (int i = 0; caps != null && i < near.Length; i++)
            for (int k = 0; caps[i] && k < 9; k++)
                if (i % Side + k % 3 - 1 is >= 0 and < Side and var nx && i / Side + k / 3 - 1 is >= 0 and < Side and var ny)
                    near[ny * Side + nx] = true;
        var level = new byte[Quarter * Quarter];
        for (int y = 0; y < Quarter; y++)
            for (int x = 0; x < Quarter; x++)
            {
                bool by = near[(top + y >> 3) * Side + (left + x >> 3)];
                int a = (int)MathF.Round(Alpha(tops, by ? caps : null, left + x, top + y, tower) * Levels);
                level[y * Quarter + x] = (byte)(a > 0 && by && line ? a + (Levels + 1) * EvenStep(tops, caps, left + x, top + y + Up) : a);
            }
        var pieces = new List<Piece>();
        for (int y = 0; y < Quarter; y++)
            for (int x = 0; x < Quarter; x++)
            {
                byte a = level[y * Quarter + x];
                if (a == 0)
                    continue;
                int right = x + 1, bottom = y + 1;
                while (right < Quarter && level[y * Quarter + right] == a)
                    right++;
                // Along the longer way: a wall that goes down gives strips that go down.
                int down = y + 1;
                while (down < Quarter && level[down * Quarter + x] == a)
                    down++;
                if (down - y > right - x)
                {
                    bottom = down;
                    int wide = x + 1;
                    while (wide < right && Enumerable.Range(y, bottom - y).All(r => level[r * Quarter + wide] == a))
                        wide++;
                    right = wide;
                }
                else
                    while (bottom < Quarter && level.AsSpan(bottom * Quarter + x, right - x).IndexOfAnyExcept(a) < 0)
                        bottom++;
                for (int r = y; r < bottom; r++)
                    level.AsSpan(r * Quarter + x, right - x).Clear();
                pieces.Add(new Piece(x, y, right - x, bottom - y, a % (Levels + 1) / (float)Levels, Even(a / (Levels + 1))));
            }
        return pieces;
    }
}
