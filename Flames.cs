using Triforge.Api;

namespace OpenInteriors;

/// <summary>What the game drew at each light, pixel by pixel: a flame is never in the dark, nor in a shadow.</summary>
public sealed class Flames
{
    // A piece of the picture: its place from its light, which of its pixels are drawn.
    private readonly record struct Piece(int Spark, int X, int Y, int Size, bool[] There, float[] Fire);

    private const int Pieces = 128, PieceTable = 0x800, SizeTable = 0xa20,  LinkColors = 7;
    // The game's pictures of explosions, the same ones for all of them, of the pillars of fire of Bombos and of the Ether's lightning.
    private static readonly HashSet<int> Explosions = new() { 0x40, 0x42, 0x44, 0x46, 0x48, 0x4a, 0x4c, 0x4e, 0x60, 0x62, 0x64, 0x66, 0x68, 0x6a, 0x84, 0x86, 0x88, 0x8a, 0x8c, 0x9b };
    // The blade in Link's hand.
    private static readonly HashSet<int> Blade = new() { 0x05, 0x06, 0x15 };
    private readonly List<Piece> _pieces = new();
    private readonly Dictionary<int, (bool[] There, float[] Fire)> _shapes = new();
    private Spark[] _sparks = Array.Empty<Spark>();

    /// <summary>The middle of the blade as it is drawn, in the world; none when he has it put away.</summary>
    public static (int X, int Y)? Sword(GameMemory m)
    {
        const int Reach = 40;
        int x = Game.Link.X + 8, y = Game.Link.Y + 12, sumX = 0, sumY = 0, count = 0;
        for (int e = 0; e < Pieces; e++)
        {
            int at = PieceTable + e * 4, big = m.Byte(SizeTable + e), py = m.Byte(at + 1);
            if (py >= 0xf0 || (m.Byte(at + 3) & 1) != 0 || !Blade.Contains(m.Byte(at + 2)))
                continue;
            int half = (big & 2) != 0 ? 8 : 4, dx = ((m.Byte(at) | (big & 1) << 8) + m.BG2HOFS_copy2 - x + 256 & 511) - 256 + half, dy = py + m.BG2VOFS_copy2 - y + half;
            if (Math.Abs(dx) > Reach || Math.Abs(dy) > Reach)
                continue;
            (sumX, sumY, count) = (sumX + dx, sumY + dy, count + 1);
        }
        return count == 0 ? null : (x + sumX / count, y + sumY / count);
    }

    /// <summary>After a game frame. Places are from an origin. What is nearer to a body than to the light is the body's.</summary>
    public void Look(Spark[] sparks, Body[] bodies, int originX, int originY)
    {
        _pieces.Clear();
        _shapes.Clear();
        if (sparks.Length == 0)
            return;
        var m = Game.Memory;
        for (int e = 0; e < Pieces; e++)
        {
            int at = PieceTable + e * 4, big = m.Byte(SizeTable + e), y = m.Byte(at + 1), flags = m.Byte(at + 3), tile = m.Byte(at + 2) | (flags & 1) << 8;
            if (y >= 0xf0 || (flags >> 1 & 7) == LinkColors || tile is >= 0x6c and <= 0x6f)
                continue;
            int px = m.Byte(at) | (big & 1) << 8, size = (big & 2) != 0 ? 16 : 8, best = -1, near = int.MaxValue, dx = 0, dy = 0;
            bool explosion = false;
            const int Between = 28;   // (Ether's balls fly from one of their lights to the next.)
            for (int i = 0; i < sparks.Length; i++)
            {
                // The game's 9 bits of a place go round: the way to the light is the short one.
                int x = (px + m.BG2HOFS_copy2 - originX - sparks[i].X + 256 & 511) - 256, down = y + m.BG2VOFS_copy2 - originY - sparks[i].Y;
                int far = Math.Max(Math.Abs(x + size / 2), Math.Abs(down + size / 2));
                // An explosion is wide, and all of it is light: whoever is in it takes none of it.
                bool blade = Blade.Contains(tile);
                if (blade && sparks[i].Of != Glow.Blade)
                    continue;
                bool part = blade || (sparks[i].Of & (Glow.Blast | Glow.Fire | Glow.Bolt | Glow.Ether)) != 0 && Explosions.Contains(tile);
                if (sparks[i].Here && far < near && far < (part ? Math.Max(36, sparks[i].Reach * 2 / 3) : sparks[i].Of == Glow.Ether ? Between : Math.Max(18, sparks[i].Reach / 3)))
                    (best, near, dx, dy, explosion) = (i, far, x, down, part);
            }
            if (best < 0 || !explosion && bodies.Any(b => Math.Max(Math.Abs(b.X - sparks[best].X - dx - size / 2), Math.Abs(b.Y - sparks[best].Y - dy - size / 2)) < near))
                continue;
            int look = tile | size << 9 | (flags & 0xc0) << 8;
            if (!_shapes.TryGetValue(look, out var shape))
            {
                var pixels = Game.Graphics.SpriteChars(tile, size, flags >> 1 & 7, (flags & 0x40) != 0).GetPixels();
                if ((flags & 0x80) != 0)
                    pixels = Enumerable.Range(0, pixels.Length).Select(i => pixels[(size - 1 - i / size) * size + i % size]).ToArray();
                _shapes[look] = shape = (Array.ConvertAll(pixels, c => c >> 24 != 0), Array.ConvertAll(pixels, Pools.FireOf));
            }
            _pieces.Add(new Piece(best, dx, dy, size, shape.There, shape.Fire));
        }
    }

    /// <summary>The pixels of what burns, after <see cref="Look"/>: those the game lights the dark by itself.</summary>
    public IEnumerable<Pools.Pixel> Burning(Spark[] sparks)
    {
        foreach (var p in _pieces)
            if ((sparks[p.Spark].Of & (Glow.Fire | Glow.Blast)) != 0)
                for (int i = 0; i < p.Fire.Length; i++)
                    if (p.Fire[i] != 0)
                        yield return new Pools.Pixel(sparks[p.Spark].X + p.X + i % p.Size, sparks[p.Spark].Y + p.Y + i / p.Size, p.Fire[i]);
    }

    /// <summary>Where the lights are in the picture, what is in sight of the floor, and whether something hides a point of a level.</summary>
    public void Move(Spark[] sparks, int left, int top, int width, int height, Func<int, int, int, bool> covered)
    {
        _sparks = sparks;
        if (_pieces.Count == 0)
            return;
        (_left, _top, _width) = (left, top, width);
        if (_map.Length != width * height)
            _map = new bool[width * height];
        else
            Array.Clear(_map);
        foreach (var (l, t, r, level) in Rows())
            if (t >= top && t < top + height)
                for (int x = Math.Max(l, left); x < r && x < left + width; x++)
                    _map[(t - top) * width + x - left] = !covered(level, x, t);
    }

    // The pixels in sight that are a flame's.
    private bool[] _map = Array.Empty<bool>();
    private int _left, _top, _width;

    public bool At(int x, int y)
    {
        x -= _left;
        int at = (y - _top) * _width + x;
        return _pieces.Count > 0 && x >= 0 && x < _width && at >= 0 && at < _map.Length && _map[at];
    }

    /// <summary>The rectangles they are in.</summary>
    public IEnumerable<(int L, int T, int R, int B)> Places() =>
        _pieces.Select(p => (L: _sparks[p.Spark].X + p.X, T: _sparks[p.Spark].Y + p.Y, p.Size)).Select(p => (p.L, p.T, p.L + p.Size, p.T + p.Size));

    /// <summary>Their pixels in rows, one high, and the level each is on.</summary>
    public IEnumerable<(int L, int T, int R, int Level)> Rows()
    {
        foreach (var p in _pieces)
            for (int y = 0, left = _sparks[p.Spark].X + p.X, top = _sparks[p.Spark].Y + p.Y; y < p.Size; y++)
                for (int x = 0, start; x < p.Size; x++)
                {
                    for (start = x; x < p.Size && p.There[y * p.Size + x];)
                        x++;
                    if (x > start)
                        yield return (left + start, top + y, left + x, _sparks[p.Spark].Level);
                }
    }
}
