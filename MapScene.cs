using Triforge.Api;

namespace OpenInteriors;

/// <summary>A small picture on a floor of the map, around a place on it (pixels from its top left).</summary>
public readonly record struct MapMark(int X, int Y, ModImage Picture, float Size);

/// <summary>A floor to draw: its rooms' tiles by their place, what is marked on it, and what it takes (pixels from its top left).</summary>
public sealed class MapLevel
{
    public MapTile[,] Tiles;
    public readonly List<MapMark> Marks = new();
    public (int X0, int Y0, int X1, int Y1) Box;
    public bool IsEmpty => Box.X1 <= Box.X0;
    /// <summary>The color of its side, at its top and at its foot.</summary>
    public (int R, int G, int B) Edge = (90, 70, 70);
}

/// <summary>
/// The floors of a dungeon on top of each other, seen at a slant: the chosen one in front, the ones under it smaller, lower and darker,
/// and showing through its holes. The ones above it are not there.
/// </summary>
public sealed class MapScene
{
    private const float Smaller = .92f, Deep = 24, Shade = .42f, ShadeDrop = 30, MaxScale = 1.46f, Rise = 200, Grow = .32f, Ink = 1.2f;
    private const int Room = MapShape.Side, Coarse = 8;
    private const uint Two = 0x00ff00ff;

    private readonly int _width, _height;
    private float Strip => Levels.Count <= 3 ? 70 : Levels.Count <= 6 ? 62 : 44;

    /// <summary>From the top down.</summary>
    public readonly List<MapLevel> Levels = new();

    public MapScene(int columns, int rows, int floors)
    {
        (_width, _height) = (columns * Room, rows * Room);
        for (int i = 0; i < floors; i++)
            Levels.Add(new MapLevel { Tiles = new MapTile[columns, rows] });
    }

    // Where a floor goes, so many under the chosen one, which is as big as said: its scale and top left, from the middle of it all.
    private (float Scale, float X, float Y) Place(float under, float size)
    {
        if (under < 0)
        {
            float near = size * (1 - Grow * under);
            return (near, -_width / 2f * near, -_height / 2f * near + under * Rise);
        }
        float scale = size * MathF.Pow(Smaller, under);
        return (scale, -_width / 2f * scale, _height / 2f * size + Strip * (1 - MathF.Pow(.96f, under)) / .04f - _height * scale);
    }

    private (float X0, float Y0, float X1, float Y1) Taken(int chosen, float size)
    {
        var (x0, y0, x1, y1) = (float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        for (int i = chosen; i < Levels.Count; i++)
        {
            if (Levels[i].IsEmpty)
                continue;
            var (scale, x, y) = Place(i - chosen, size);
            var b = Levels[i].Box;
            (x0, y0) = (Math.Min(x0, x + b.X0 * scale), Math.Min(y0, y + b.Y0 * scale));
            (x1, y1) = (Math.Max(x1, x + b.X1 * scale), Math.Max(y1, y + b.Y1 * scale + Deep));
        }
        return x1 < x0 ? (-1, -1, 1, 1) : (x0, y0, x1, y1);
    }

    // The size at which a floor and all under it fit, and where their middle then goes.
    private (float Size, float X, float Y) Fit(int chosen, float width, float height)
    {
        float wide = width - 134, high = height - 70, low = .05f, up = MaxScale;
        for (int i = 0; i < 20; i++)
        {
            float middle = (low + up) / 2;
            var t = Taken(chosen, middle);
            if (t.X1 - t.X0 <= wide && t.Y1 - t.Y0 <= high)
                low = middle;
            else
                up = middle;
        }
        var b = Taken(chosen, low);
        return (low, width / 2 - (b.X0 + b.X1) / 2, 35 + (high - (b.Y1 - b.Y0)) / 2 * .6f - b.Y0);
    }

    /// <summary>What is looked at: the floor (between two while it changes), how much closer, and how far to the side.</summary>
    public readonly record struct View(float Floor, float Zoom, float X, float Y);

    private uint[] _colors = Array.Empty<uint>();
    private byte[] _outline, _hole;

    private (float Size, float X, float Y) Middle(float floor, float w, float h)
    {
        int first = Math.Clamp((int)floor, 0, Levels.Count - 1);
        float part = floor - first;
        var a = Fit(first, w, h);
        var b = Fit(Math.Min(first + 1, Levels.Count - 1), w, h);
        return (a.Size + (b.Size - a.Size) * part, a.X + (b.X - a.X) * part, a.Y + (b.Y - a.Y) * part);
    }

    // Where a floor goes on the picture (of the design's pixels).
    private (float Scale, float X, float Y) On(int level, View view, (float Size, float X, float Y) at, float w, float h)
    {
        var (scale, x, y) = Place(level - view.Floor, at.Size);
        return (scale * view.Zoom, (at.X + x - w / 2) * view.Zoom + w / 2 + view.X, (at.Y + y - h / 2) * view.Zoom + h / 2 + view.Y);
    }

    /// <summary>How large one of the game's pixels is on the chosen floor (in the design's).</summary>
    public float Size(int level, float zoom, float w, float h) => On(level, new(level, zoom, 0, 0), Middle(level, w, h), w, h).Scale;

    /// <summary>How far one has to look to the side to have a place of the chosen floor in the middle, at a zoom.</summary>
    public (float X, float Y) Toward(int level, int x, int y, float zoom, float w, float h)
    {
        var (scale, left, top) = On(level, new(level, zoom, 0, 0), Middle(level, w, h), w, h);
        return (w / 2 - left - x * scale, h / 2 - top - y * scale);
    }

    /// <summary>How far one can look to each side at a zoom, for the chosen floor to stay in the picture.</summary>
    public (float X0, float Y0, float X1, float Y1) Reach(int level, float zoom, float w, float h)
    {
        var b = Levels[level].Box;
        var (x1, y1) = Toward(level, b.X0, b.Y0, zoom, w, h);
        var (x0, y0) = Toward(level, b.X1, b.Y1, zoom, w, h);
        return (x0, y0, x1, y1);
    }

    /// <summary>Draws it. <paramref name="unit"/>: the picture's pixels for one of the design's.</summary>
    public void Draw(uint[] picture, int width, int height, float unit, View view)
    {
        Array.Clear(picture);
        if (_colors.Length != picture.Length)
            (_colors, _outline, _hole) = (new uint[picture.Length], new byte[picture.Length], new byte[picture.Length]);
        float w = width / unit, h = height / unit;
        var middle = Middle(view.Floor, w, h);
        for (int i = Levels.Count - 1; i >= 0; i--)
        {
            float under = i - view.Floor;
            if (under <= -1 || Levels[i].IsEmpty)
                continue;
            var (scale, x, y) = On(i, view, middle, w, h);
            (scale, x, y) = (scale * unit, x * unit, y * unit);
            float close = scale / (middle.Size * unit), deep = Deep * unit * close;
            var b = Levels[i].Box;
            int x0 = Math.Max(0, (int)(x + b.X0 * scale) - 2), x1 = Math.Min(width, (int)(x + b.X1 * scale) + 3);
            int y0 = Math.Max(0, (int)(y + b.Y0 * scale - deep) - 2), y1 = Math.Min(height, (int)(y + b.Y1 * scale + deep) + 3);
            if (x0 >= x1 || y0 >= y1)
                continue;
            Lay(Levels[i], width, x0, x1, y0, y1, scale, x, y);
            Edges(Levels[i], width, x0, x1, y0, y1, Math.Max(2, deep), Math.Max(1, (int)MathF.Round(Ink * unit)));
            foreach (var mark in Levels[i].Marks)
                Put(mark, width, x0, x1, y0, y1, x + mark.X * scale, y + mark.Y * scale, unit * MathF.Sqrt(view.Zoom) * close / view.Zoom);
            if (i < Levels.Count - 1 && under > -.5f)
                Shadow(picture, width, height, x0, x1, y0, y1, (int)(ShadeDrop * unit));
            float light = under > 0 ? Math.Max(.34f, .66f * MathF.Pow(.86f, under - 1)) : 1;
            if (under is > 0 and < 1)
                light = 1 - (1 - .66f) * under;
            Over(picture, width, x0, x1, y0, y1, light, under < 0 ? Math.Max(0, 1 + under * 1.3f) : 1);
        }
    }

    private void Lay(MapLevel level, int width, int x0, int x1, int y0, int y1, float scale, float left, float top)
    {
        int size = Math.Clamp((int)MathF.Floor(MathF.Log2(1 / scale) + .25f), 0, MapTile.Sizes - 1), side = Room >> size;
        float step = 1 / scale / (1 << size);
        int columns = level.Tiles.GetLength(0), rows = level.Tiles.GetLength(1);
        bool sharp = scale >= 1.5f;
        // Where each of the picture's columns is in the tiles: the same in every row.
        if (_across.Length < width)
            _across = new Across[width];
        for (int x = x0; x < x1; x++)
        {
            float u = (x + .5f - left) * step;
            int column = (int)MathF.Floor(u / side);
            u = u - column * side - (sharp ? 0 : .5f);
            int u0 = Math.Clamp((int)MathF.Floor(u), 0, side - 1);
            _across[x] = new(column, u0, Math.Min(side - 1, u0 + 1), u <= 0 || sharp ? 0 : (uint)((u - u0) * 256));
        }
        Parallel.For(y0, y1, y =>
        {
            int at = y * width;
            Array.Clear(_colors, at + x0, x1 - x0);
            Array.Clear(_outline, at + x0, x1 - x0);
            Array.Clear(_hole, at + x0, x1 - x0);
            float v = (y + .5f - top) * step;
            int row = (int)MathF.Floor(v / side);
            if (row < 0 || row >= rows)
                return;
            v = v - row * side - (sharp ? 0 : .5f);
            int v0 = Math.Clamp((int)MathF.Floor(v), 0, side - 1), v1 = Math.Min(side - 1, v0 + 1);
            uint pv = v <= 0 || sharp ? 0 : (uint)((v - v0) * 256);
            // Tile by tile.
            for (int x = x0, end; x < x1; x = end)
            {
                int column = _across[x].Column;
                for (end = x + 1; end < x1 && _across[end].Column == column;)
                    end++;
                if (column < 0 || column >= columns || level.Tiles[column, row] is not { } tile)
                    continue;
                var across = _across.AsSpan(x, end - x);
                var colors = tile.Colors[size];
                var to = _colors.AsSpan(at + x, across.Length);
                if (sharp)
                {
                    var line = colors.AsSpan(v0 * side, side);
                    for (int i = 0; i < to.Length; i++)
                        to[i] = line[across[i].From];
                }
                else
                {
                    ReadOnlySpan<uint> upper = colors.AsSpan(v0 * side, side), lower = colors.AsSpan(v1 * side, side);
                    for (int i = 0; i < to.Length; i++)
                    {
                        var (_, u0, u1, pu) = across[i];
                        uint a = upper[u0], b = upper[u1], c = lower[u0], d = lower[u1];
                        if ((a | b | c | d) != 0)
                            to[i] = Joined(Between(Between(Apart(a), Apart(b), pu), Between(Apart(c), Apart(d), pu), pv));
                    }
                }
                if (!MapTile.IsNone(tile.Outline[size], size))
                    Mix(tile.Outline[size], across, _outline.AsSpan(at + x, across.Length));
                if (!MapTile.IsNone(tile.Hole[size], size))
                    Mix(tile.Hole[size], across, _hole.AsSpan(at + x, across.Length));
            }

            void Mix(byte[] of, ReadOnlySpan<Across> across, Span<byte> to)
            {
                ReadOnlySpan<byte> upper = of.AsSpan(v0 * side, side), lower = of.AsSpan(v1 * side, side);
                for (int i = 0; i < to.Length; i++)
                {
                    var (_, u0, u1, pu) = across[i];
                    uint a = upper[u0], b = upper[u1], c = lower[u0], d = lower[u1];
                    if ((a | b | c | d) != 0)
                        to[i] = (byte)(((a * (256 - pu) + b * pu) * (256 - pv) + (c * (256 - pu) + d * pu) * pv) >> 16);
                }
            }
        });
    }

    // A column of the picture: the tiles' column it is in, the two of that one's own it lies between, and how near the second.
    private readonly record struct Across(int Column, int From, int To, uint Part);
    private Across[] _across = Array.Empty<Across>();

    // A color with room beside each of its four parts, to work on all of them at once.
    private const ulong Four = 0x00ff00ff00ff00ff;
    private static ulong Apart(uint c) => c & Two | (ulong)(c >> 8 & Two) << 32;
    private static uint Joined(ulong c) => (uint)c | (uint)(c >> 32) << 8;
    private static ulong Between(ulong a, ulong b, uint part) => a * (256 - part) + b * part >> 8 & Four;

    private static uint Times(uint color, uint part) => (color & Two) * part >> 8 & Two | (color >> 8 & Two) * part & ~Two;

    // The side of the floor under its edges, less of it in a hole; and the outlines of the rooms that are not known.
    private void Edges(MapLevel level, int width, int x0, int x1, int y0, int y1, float deep, int ink)
    {
        const int Lane = 64;
        const uint Inside = 120, Line = 240;
        uint inside = Premade(20, 26, 38, Inside), line = Premade(126, 150, 190, Line);
        Parallel.For(0, (x1 - x0 + Lane - 1) / Lane, lane =>
        {
            int from = x0 + lane * Lane, to = Math.Min(x1, from + Lane);
            var since = new int[Lane];
            Array.Fill(since, int.MaxValue / 2);
            for (int y = y0; y < y1; y++)
            {
                var colors = _colors.AsSpan(y * width + from, to - from);
                var outline = _outline.AsSpan(y * width + from, to - from);
                var far = since.AsSpan(0, to - from);
                for (int n = 0; n < colors.Length; n++)
                {
                    uint color = colors[n], alpha = color >> 24;
                    if (outline[n] >= 128)
                    {
                        int x = from + n, i = y * width + x;
                        bool edge = x - ink < x0 || x + ink >= x1 || y - ink < y0 || y + ink >= y1
                            || _outline[i - ink] < 128 || _outline[i + ink] < 128 || _outline[i - ink * width] < 128 || _outline[i + ink * width] < 128;
                        colors[n] = edge ? line : inside;
                        far[n] = alpha >= 128 ? 0 : far[n] + 1;
                        continue;
                    }
                    if (alpha >= 128)
                    {
                        far[n] = 0;
                        if (alpha == 255)
                            continue;
                    }
                    else if (++far[n] > deep)
                        continue;
                    if (far[n] > (_hole[y * width + from + n] >= 128 ? deep * 7 / 16 : deep))
                        continue;
                    float light = .62f - .28f * far[n] / deep;
                    uint side = Premade((int)(level.Edge.R * light), (int)(level.Edge.G * light), (int)(level.Edge.B * light), 255);
                    colors[n] = color + Times(side, 256 - alpha - (alpha >> 7));
                }
            }
        });
    }

    private static uint Premade(int r, int g, int b, uint alpha) =>
        alpha << 24 | (uint)(b * alpha / 255) << 16 | (uint)(g * alpha / 255) << 8 | (uint)(r * alpha / 255);

    private void Put(MapMark mark, int width, int x0, int x1, int y0, int y1, float x, float y, float close)
    {
        int w = Math.Max(4, (int)(mark.Size * close)), h = w * mark.Picture.Height / mark.Picture.Width, left = (int)(x - w / 2f), top = (int)(y - h / 2f);
        var pixels = mark.Picture.GetPixels();
        for (int j = Math.Max(y0, top); j < Math.Min(y1, top + h); j++)
            for (int i = Math.Max(x0, left); i < Math.Min(x1, left + w); i++)
            {
                uint c = pixels[(j - top) * mark.Picture.Height / h * mark.Picture.Width + (i - left) * mark.Picture.Width / w];
                if (c >> 24 >= 128)
                    _colors[j * width + i] = c | 0xff000000;
            }
    }

    private float[] _shadow = Array.Empty<float>(), _blurred = Array.Empty<float>();

    // A soft shadow of the floor on what is under it.
    private void Shadow(uint[] picture, int width, int height, int x0, int x1, int y0, int y1, int drop)
    {
        int w = width / Coarse + 2, h = height / Coarse + 2;
        if (_shadow.Length < w * h)
            (_shadow, _blurred) = (new float[w * h], new float[w * h]);
        var (from, next) = (_shadow, _blurred);
        Array.Clear(from);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int px = x * Coarse, py = y * Coarse - drop;
                if (px >= x0 && px < x1 && py >= y0 && py < y1)
                    from[y * w + x] = (_colors[py * width + px] >> 24) / 255f;
            }
        for (int pass = 0; pass < 2; pass++)
        {
            bool across = pass == 0;
            var (soft, sharp) = (next, from);
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    float sum = 0;
                    if (across && x >= 3 && x < w - 3)
                        foreach (float one in sharp.AsSpan(y * w + x - 3, 7))
                            sum += one;
                    else
                        for (int k = -3; k <= 3; k++)
                            sum += across ? sharp[y * w + Math.Clamp(x + k, 0, w - 1)] : sharp[Math.Clamp(y + k, 0, h - 1) * w + x];
                    soft[y * w + x] = sum / 7;
                }
            });
            (from, next) = (next, from);
        }
        Parallel.For(0, height, y =>
        {
            int j = y / Coarse;
            float v = y % Coarse / (float)Coarse;
            for (int x = 0; x < width; x++)
            {
                int i = j * w + x / Coarse;
                if (x % Coarse == 0 && from[i] + from[i + 1] + from[i + w] + from[i + w + 1] <= .004f)
                {
                    x += Coarse - 1;
                    continue;
                }
                float u = x % Coarse / (float)Coarse;
                float dark = (from[i] * (1 - u) + from[i + 1] * u) * (1 - v) + (from[i + w] * (1 - u) + from[i + w + 1] * u) * v;
                if (dark > .004f && picture[y * width + x] != 0)
                    picture[y * width + x] = Times(picture[y * width + x], (uint)(256 * (1 - dark * Shade))) | 0xff000000;
            }
        });
    }

    private void Over(uint[] picture, int width, int x0, int x1, int y0, int y1, float light, float seen)
    {
        uint part = (uint)(light * 256), all = (uint)(seen * 256);
        float mist = (1 - light) * .8f;
        uint haze = Premade((int)(16 * mist), (int)(20 * mist), (int)(34 * mist), 255);
        Parallel.For(y0, y1, y =>
        {
            for (int i = y * width + x0; i < y * width + x1; i++)
            {
                uint c = _colors[i], alpha = c >> 24;
                if (alpha == 0)
                    continue;
                if (part < 256)
                    c = Times(c & 0xffffff, part) + Times(haze & 0xffffff, alpha + (alpha >> 7)) | alpha << 24;
                if (all < 256)
                {
                    c = Times(c, all);
                    alpha = c >> 24;
                }
                picture[i] = (c & 0xffffff) + Times(picture[i] & 0xffffff, 256 - alpha - (alpha >> 7)) | 0xff000000;
            }
        });
    }

    /// <summary>A floor from straight above, in a square of so many pixels.</summary>
    public uint[] Small(int level, int side)
    {
        const int Size = MapTile.Sizes - 1, Tile = Room >> Size;
        var picture = new uint[side * side];
        var tiles = Levels[level].Tiles;
        var b = Levels[level].Box;
        float step = Math.Max(b.X1 - b.X0, b.Y1 - b.Y0) / (float)side / (1 << Size);
        float left = (b.X0 + b.X1) / 2f / (1 << Size) - step * side / 2, top = (b.Y0 + b.Y1) / 2f / (1 << Size) - step * side / 2;
        int points = Math.Clamp((int)MathF.Ceiling(step), 1, 6);
        Parallel.For(0, side, y =>
        {
            for (int x = 0; x < side; x++)
            {
                float r = 0, g = 0, blue = 0;
                for (int k = 0; k < points * points; k++)
                {
                    int px = (int)MathF.Floor(left + (x + (k % points + .5f) / points) * step), py = (int)MathF.Floor(top + (y + (k / points + .5f) / points) * step);
                    int column = Math.DivRem(px, Tile, out int u), row = Math.DivRem(py, Tile, out int v);
                    if (px < 0 || py < 0 || column >= tiles.GetLength(0) || row >= tiles.GetLength(1) || tiles[column, row] is not { } tile)
                        continue;
                    uint c = tile.Colors[Size][v * Tile + u];
                    float faint = tile.Outline[Size][v * Tile + u] / 255f;
                    (r, g, blue) = (r + (c & 0xff) + faint * 46, g + (c >> 8 & 0xff) + faint * 56, blue + (c >> 16 & 0xff) + faint * 74);
                }
                int all = points * points;
                // (Nothing there: it is seen through.)
                picture[y * side + x] = r + g + blue == 0 ? 0 : 0xff000000 | (uint)Math.Min(255, 16 + blue / all) << 16 | (uint)Math.Min(255, 11 + g / all) << 8 | (uint)Math.Min(255, 11 + r / all);
            }
        });
        return picture;
    }
}
