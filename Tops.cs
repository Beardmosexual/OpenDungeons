using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The tops of the walls: what fills a room round its walls, the same tile everywhere. Dark in every room, lit or not. Known
/// once the game has had the room as the current one.
/// </summary>
public sealed class Tops
{
    /// <summary>A piece of the shade, in pixels from a quarter's top left.</summary>
    public readonly record struct Piece(int X, int Y, int W, int H, float Alpha);

    private const int Side = 64, Quarter = 256, Soft = 6, Levels = 24;

    private readonly Dictionary<int, bool[]> _tops = new();
    private readonly Dictionary<int, List<Piece>[]> _pieces = new();
    // Where there is something of a room's upper level: a bridge, a ledge. The lower one is seen where there is not.
    private readonly Dictionary<int, bool[]> _upper = new();

    /// <summary>What is known of some rooms, for a state: a line for each, four tiles a letter.</summary>
    public string[] Save(IEnumerable<int> rooms) => Save(_tops, rooms);

    /// <summary>The same for their upper levels.</summary>
    public string[] SaveUpper(IEnumerable<int> rooms) => Save(_upper, rooms);

    private static string[] Save(Dictionary<int, bool[]> known, IEnumerable<int> rooms) => rooms.Where(known.ContainsKey).Select(r => r + ":" + string.Concat(Enumerable.Range(0, Side * Side / 4)
        .Select(i => "0123456789abcdef"[Enumerable.Range(0, 4).Sum(k => known[r][i * 4 + k] ? 1 << k : 0)]))).ToArray();

    public void Restore(string[] tops, string[] upper)
    {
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
            _pieces.Remove(room);
        }
    }

    public bool Knows(int room) => _tops.ContainsKey(room);

    /// <summary>The room the game has loaded. On the way into it only its tiles are there: what each is goes by the tile then.
    /// <paramref name="words"/>: its upper tiles as they look, when some are on their way.</summary>
    public void Look(int room, Func<int, ushort> words = null)
    {
        const int Tile = 0x3ff;
        var m = Game.Memory;
        Look(room, words ?? (i => m.Get_dung_bg2(i)), words != null ? i => Painter.Behavior(words(i)) : m.submodule_index == 0 ? i => m.dung_bg2_attr_table[i] : i => m.Get_attributes_for_tile(m.Get_dung_bg2(i) & Tile), m.dung_hdr_bg2_properties);
    }

    /// <summary>The same. <paramref name="words"/>: its lower tile map, <paramref name="kinds"/>: its tile behaviors,
    /// <paramref name="layers"/>: how its two levels show, the room's own setting.</summary>
    public void Look(int room, Func<int, ushort> words, Func<int, byte> kinds, int layers)
    {
        // (The tile with nothing on it.)
        const int Tile = 0x3ff, Nothing = 0x1ec;
        // One level only, the dark, or the other one in front of it: 0, 2, 3.
        bool both = layers is 1 or >= 4;
        if (!_upper.TryGetValue(room, out var upper))
            _upper[room] = upper = new bool[Side * Side];
        for (int i = 0; i < upper.Length; i++)
            upper[i] = both && (words(i) & Tile) is not (0 or Nothing);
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
        if (_tops.TryGetValue(room, out var before) && now.AsSpan().SequenceEqual(before))
            return;
        _tops[room] = now;
        _pieces.Remove(room);
    }

    /// <summary>The shade of a quarter of a room (0 to 3, left to right and down); none when it is not known.</summary>
    public List<Piece> Of(int room, int quarter)
    {
        if (!_tops.TryGetValue(room, out var tops))
            return null;
        if (!_pieces.TryGetValue(room, out var quarters))
            _pieces[room] = quarters = new List<Piece>[4];
        return quarters[quarter] ??= Make(tops, (quarter & 1) * Quarter, (quarter >> 1) * Quarter);
    }

    /// <summary>A room's upper level hides its lower one at a point.</summary>
    public bool Covers(int room, int x, int y) => _upper.TryGetValue(room, out var upper) && upper[(y >> 3) * Side + (x >> 3)];

    /// <summary>How dark a point of a room is for it, 0 to 1.</summary>
    public float At(int room, int x, int y) =>
        _tops.TryGetValue(room, out var tops) ? Alpha(tops, x, y) : 0;

    /// <summary>Full on them, and a soft edge on what is next to them.</summary>
    public static float Alpha(bool[] tops, int x, int y)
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
    private static List<Piece> Make(bool[] tops, int left, int top)
    {
        var level = new byte[Quarter * Quarter];
        for (int y = 0; y < Quarter; y++)
            for (int x = 0; x < Quarter; x++)
                level[y * Quarter + x] = (byte)MathF.Round(Alpha(tops, left + x, top + y) * Levels);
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
                pieces.Add(new Piece(x, y, right - x, bottom - y, a / (float)Levels));
            }
        return pieces;
    }
}
