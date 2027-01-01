using System.Numerics;
using Triforge.Api;
using Rect = Microsoft.Xna.Framework.Rectangle;

namespace OpenInteriors;

/// <summary>A picture in the game's own large pixels that the map's boards are drawn into: slate in metal frames, the game's letters, small solid things in hollows.</summary>
public sealed class Boards
{
    public static readonly Vector3 Gold = new(.906f, .678f, 0), Green = new(.10f, .62f, .16f);
    public const uint White = 0xfff0f8f8, Title = 0xffc8d8d8, Yellow = 0xff70d8ff, Pale = 0xffb8a8a0, Faint = 0xff70605c, Done = 0xff80e878;

    private const int Side = 256;
    private const float Gleam = 105;
    private static readonly float[] Clouds = Make(11), Heights = Make(47);

    public readonly int Wide, High;
    public readonly uint[] Pixels;
    // The frames' metal: where, its color, and what the light that runs over it adds.
    private List<(int At, uint Drawn, Vector3 Color, Vector3 Light, float Scratch)> _metal = new();
    // The slate for this size, made once.
    private sealed record Known(int Wide, int High, Vector3[] Of);
    private static Known s_known;
    private readonly Vector3[] _slate;

    public Boards(int wide, int high, uint[] into)
    {
        (Wide, High, Pixels) = (wide, high, into);
        var known = Volatile.Read(ref s_known);
        if (known != null && (known.Wide, known.High) == (wide, high))
        {
            _slate = known.Of;
            return;
        }
        _slate = new Vector3[wide * high];
        Parallel.For(0, high, y =>
        {
            for (int x = 0; x < wide; x++)
                _slate[y * wide + x] = MakeSlate(x, y);
        });
        Volatile.Write(ref s_known, new(wide, high, _slate));
    }

    /// <summary>Goes through the drawing beside the game a few times, for the first map to open as fast as the others: what is made once
    /// is there then, and the runtime has seen what is worth making fast.</summary>
    public static void Rehearse(int wide, int high)
    {
        const int Times = 4, Rows = 6;
        for (int i = 0; i < Times; i++)
        {
            var b = new Boards(wide, high, new uint[wide * high]);
            b.Ground(new Rect(0, 0, wide, high), .55f);
            foreach (var r in new[] { new Rect(5, 8, wide / 5, high - 14), new Rect(wide - wide / 5 - 5, 8, wide / 5, high - 14) })
            {
                b.Board(r, Gold);
                for (int row = 0; row < Rows; row++)
                {
                    b.Hollow(new Rect(r.X + 9, r.Y + 12 + row * 40, r.Width - 18, 36), .34f);
                    b.Cut(r.X + 9, r.Y + 50 + row * 40, r.Width - 18);
                    b.Thing(new uint[256], 16, 16, r.X + 12, r.Y + 12 + row * 40, .8f, 1);
                }
            }
            b.Finish();
            b.Shine(i);
        }
    }

    private static uint Pack(Vector3 c) => 0xff000000 | (uint)(Math.Clamp(c.Z, 0, 1) * 255) << 16 | (uint)(Math.Clamp(c.Y, 0, 1) * 255) << 8 | (uint)(Math.Clamp(c.X, 0, 1) * 255);
    private static Vector3 Unpack(uint c) => new((c & 255) / 255f, (c >> 8 & 255) / 255f, (c >> 16 & 255) / 255f);
    private static float Step(float v, float steps) => MathF.Floor(v * steps + .5f) / steps;
    private static float Checker(int x, int y) => ((x + y) & 1) != 0 ? .25f : -.25f;

    private Vector3 Slate(int x, int y) => _slate[y * Wide + x];

    private Vector3 MakeSlate(int x, int y)
    {
        float slate = Cloud(x / 120f, y / 44f) * .6f + Cloud(x / 37f, y / 19f + .4f) * .4f;
        return new Vector3(.052f, .060f, .098f) * (.55f + .9f * Step(slate, 5)) * (1.25f - .5f * Step(Math.Clamp((x / (float)Wide + y / (float)High) * .5f, 0, 1) + Checker(x, y) * .06f, 8));
    }

    private static float[] Make(int seed)
    {
        var random = new Random(seed);
        var sum = new float[Side * Side];
        float weight = 1;
        for (int cells = 4; cells <= 64; cells *= 2, weight *= .55f)
        {
            var knots = Enumerable.Range(0, cells * cells).Select(_ => (float)random.NextDouble()).ToArray();
            for (int i = 0; i < sum.Length; i++)
            {
                float x = i % Side * cells / (float)Side, y = i / Side * cells / (float)Side;
                int x0 = (int)x, y0 = (int)y, x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
                float u = Soft(x - x0), v = Soft(y - y0);
                sum[i] += weight * ((knots[y0 * cells + x0] * (1 - u) + knots[y0 * cells + x1] * u) * (1 - v) + (knots[y1 * cells + x0] * (1 - u) + knots[y1 * cells + x1] * u) * v);
            }
        }
        float low = sum.Min(), high = sum.Max();
        return sum.Select(s => (s - low) / (high - low)).ToArray();
    }

    private static float Soft(float t) => t * t * (3 - 2 * t);
    private static float Frac(float v) => v - MathF.Floor(v);
    private static float Read(float[] from, float x, float y)
    {
        x = Frac(x) * Side;
        y = Frac(y) * Side;
        int x0 = (int)x & Side - 1, y0 = (int)y & Side - 1, x1 = x0 + 1 & Side - 1, y1 = y0 + 1 & Side - 1;
        float u = x - (int)x, v = y - (int)y;
        return (from[y0 * Side + x0] * (1 - u) + from[y0 * Side + x1] * u) * (1 - v) + (from[y1 * Side + x0] * (1 - u) + from[y1 * Side + x1] * u) * v;
    }
    private static float Cloud(float x, float y) => Read(Clouds, x, y);
    private static float Rough(float x, float y) => Read(Heights, x, y);

    // A light that runs over all metal now and then.
    private static float Runs(int x, int y, float time)
    {
        float off = (Frac((x + y * .6f) / 420 - time * .13f + .48f) - .5f) * 420;
        return Soft(Math.Clamp(1 - MathF.Abs(off) / Gleam, 0, 1));
    }

    /// <summary>The ground alone, without a frame.</summary>
    public void Ground(Rect area, float bright) => Parallel.For(Math.Max(0, area.Y), Math.Min(High, area.Bottom), y =>
    {
        for (int x = Math.Max(0, area.X); x < Math.Min(Wide, area.Right); x++)
        {
            float rx = (x - area.X) / (float)area.Width * 2 - 1, ry = (y - area.Y) / (float)area.Height * 2 - 1;
            Pixels[y * Wide + x] = Pack(Slate(x, y) * bright * (1 - .35f * Math.Clamp(rx * rx + ry * ry - .5f, 0, 1)));
        }
    });

    // The game's own frame, by how far a place is from its rims: 0 none, 1 black, 2 metal, 3 white.
    private static int FrameAt(int x, int y, int w, int h)
    {
        int dx = Math.Min(x, w - 1 - x), dy = Math.Min(y, h - 1 - y), a = Math.Min(dx, dy), b = Math.Max(dx, dy);
        if (a > 5) return 0;
        if (a == 0 || a == 1 && b == 4 || a == 3 && b == 5 || a == 5 && b == 5) return 1;
        if (a == 2 && b == 2 || a is 3 or 4 && b < 5) return 3;
        if (a < 3 || a == 3 && b < 7 || a == 4 && b == 5) return 2;
        return a < 4 ? 3 : a < 5 ? 1 : 0;
    }

    public void Board(Rect r, Vector3 metal)
    {
        // Its shade on what is under it.
        for (int y = Math.Max(0, r.Y + 2); y < Math.Min(High, r.Bottom + 5); y++)
            for (int x = Math.Max(0, r.X + 1); x < Math.Min(Wide, r.Right + 3); x++)
                if (Pixels[y * Wide + x] is var under and not 0)
                    Pixels[y * Wide + x] = Pack(Unpack(under) * .5f);
        float gray = metal.X * .35f + metal.Y * .5f + metal.Z * .15f;
        var body = Vector3.Lerp(new(gray), metal, .8f) * new Vector3(.94f, .86f, .80f);
        var lights = Enumerable.Range(0, r.Height).Select(_ => new List<(int, uint, Vector3, Vector3, float)>()).ToArray();
        Parallel.For(Math.Max(0, r.Y), Math.Min(High, r.Bottom), y =>
        {
            for (int x = Math.Max(0, r.X); x < Math.Min(Wide, r.Right); x++)
            {
                int px = x - r.X, py = y - r.Y, within = Math.Min(Math.Min(px, py), Math.Min(r.Width - 1 - px, r.Height - 1 - py)), frame = FrameAt(px, py, r.Width, r.Height);
                Vector3 c;
                if (frame > 1)
                {
                    float isTopLeft = Math.Min(px, py) <= Math.Min(r.Width - 1 - px, r.Height - 1 - py) ? 1 : 0, scratch = Rough(px / 9f + .2f, py / 61f + .2f) * .5f + Rough(px / 61f, py / 9f) * .5f;
                    bool isMetal = frame == 2;
                    c = isMetal ? body * (.50f + .42f * isTopLeft) * (.78f + .44f * Step(scratch, 4)) : Vector3.Lerp(new(.42f, .41f, .46f), new(.93f, .90f, .80f), isTopLeft * .8f + .1f) * (.86f + .2f * scratch);
lights[y - r.Y].Add((y * Wide + x, Pack(c), c, ((isMetal ? metal : Vector3.One) * .60f + new Vector3(.40f, .36f, .27f)) * (isMetal ? .95f : .6f), scratch));
                }
                else
                    c = Slate(x, y) * (.45f + .55f * Step(Math.Clamp((within - 2) / 5f, 0, 1), 3)) * (frame == 1 ? .12f : 1);
                Pixels[y * Wide + x] = Pack(c);
            }
        });
        foreach (var row in lights)
            _metal.AddRange(row);
    }

    private sealed record Empty((int, int, Rect, Rect) Of, uint[] Pixels, List<(int, uint, Vector3, Vector3, float)> Metal);
    private static Empty s_empty;

    /// <summary>The ground all over and two boards with nothing on them: kept, as only what is written there changes from floor to floor.</summary>
    public void Blank(float bright, Rect one, Vector3 metal, Rect two, Vector3 other)
    {
        var of = (Wide, High, one, two);
        var known = Volatile.Read(ref s_empty);
        if (known == null || known.Of != of)
        {
            Ground(new Rect(0, 0, Wide, High), bright);
            Board(one, metal);
            Board(two, other);
            Volatile.Write(ref s_empty, new(of, Pixels.ToArray(), _metal.ToList()));
            return;
        }
        known.Pixels.CopyTo(Pixels, 0);
        _metal = known.Metal.ToList();
    }

    /// <summary>All is drawn: what lies over the metal stays as it is.</summary>
    public void Finish() => _metal = _metal.Where(m => Pixels[m.At] == m.Drawn).ToList();

    /// <summary>The light on the metal as it is at a time, in seconds. After <see cref="Finish"/>.</summary>
    public void Shine(float time)
    {
        foreach (var (at, _, color, light, scratch) in _metal)
        {
            int x = at % Wide, y = at / Wide;
            float runs = Runs(x, y, time);
            Pixels[at] = Pack(runs <= 0 ? color : color + light * Step(runs * .95f * (.82f + .30f * scratch) + Checker(x, y) * .04f, 22));
        }
    }

    /// <summary>A hollow in a board for a thing or a line; <paramref name="glow"/>: how much light falls on it because it is chosen.</summary>
    public void Hollow(Rect r, float glow = 0)
    {
        for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
            {
                int px = x - r.X, py = y - r.Y, dx = Math.Min(px, r.Width - 1 - px), dy = Math.Min(py, r.Height - 1 - py), edge = Math.Min(dx, dy);
                if (dx + dy < 3 || (uint)x >= Wide || (uint)y >= High)
                    continue;
                bool isUpper = px == edge || py == edge;
                var c = Unpack(Pixels[y * Wide + x]);
                c = edge == 0 ? isUpper ? c * .30f : c * 2.1f + new Vector3(.03f) : c * .60f;
                float far = MathF.Pow((px - r.Width / 2f) / r.Width * 1.7f, 2) + MathF.Pow((py - r.Height / 2f) / r.Height * 1.4f, 2);
                Pixels[y * Wide + x] = Pack(c + new Vector3(1, .74f, .42f) * glow * Step(1 / (1 + far * 2.5f) + Checker(x, y) * .02f, 14));
            }
    }

    /// <summary>A line cut into a board.</summary>
    public void Cut(int x, int y, int wide)
    {
        for (int i = x; i < x + wide; i++)
        {
            Pixels[y * Wide + i] = Pack(Unpack(Pixels[y * Wide + i]) * .35f);
            Pixels[(y + 1) * Wide + i] = Pack(Unpack(Pixels[(y + 1) * Wide + i]) * 1.7f + new Vector3(.03f));
        }
    }

    public void Fill(Rect r, uint color)
    {
        for (int y = Math.Max(0, r.Y); y < Math.Min(High, r.Bottom); y++)
            for (int x = Math.Max(0, r.X); x < Math.Min(Wide, r.Right); x++)
                Pixels[y * Wide + x] = color;
    }

    /// <summary>A small picture that throws a shadow on the board. <paramref name="seen"/>: below 1 it is hardly there.</summary>
    public void Thing(ModImage image, int x, int y, float seen = 1, int shadow = 1) => Thing(image.GetPixels(), image.Width, image.Height, x, y, seen, shadow);

    private void Thing(uint[] from, int w, int h, int x, int y, float seen, int shadow)
    {
        for (int pass = shadow > 0 ? 0 : 1; pass < 2; pass++)
            for (int i = 0; i < from.Length; i++)
            {
                int tx = x + i % w + (pass == 0 ? shadow : 0), ty = y + i / w + (pass == 0 ? shadow : 0);
                if (from[i] >> 24 < 128 || (uint)tx >= Wide || (uint)ty >= High)
                    continue;
                ref uint to = ref Pixels[ty * Wide + tx];
                to = pass == 0 ? Pack(Unpack(to) * (1 - .62f * seen)) : seen >= 1 ? from[i] | 0xff000000 : Pack(Vector3.Lerp(Unpack(to), Unpack(from[i]), seen));
            }
    }

    private static readonly Dictionary<(string, uint), (uint[] Pixels, int Wide)> Written = new();

    public static int WideOf(string text) => text.Length * 8;

    /// <summary>In the game's letters. <paramref name="align"/>: 0 its left is at x, 1 its right, .5 its middle.</summary>
    public void Write(string text, int x, int y, uint color, float align = 0)
    {
        text = text.ToUpperInvariant();
        if (Written.Count > 400)
            Written.Clear();
        if (!Written.TryGetValue((text, color), out var line))
        {
            var image = ModImage.Text(text, color);
            // Only the letters themselves: what is black round them is the board.
            Written[(text, color)] = line = (image.GetPixels().Select(c => (c & 0xffffff) != 0 ? c : 0).ToArray(), image.Width);
        }
        Thing(line.Pixels, line.Wide, 8, x - (int)(WideOf(text) * align), y, 1, 1);
    }

    /// <summary>A name on the upper bar of a frame: the bar is broken for its letters, as in the item menu.</summary>
    public void Name(string text, int x, int y, uint color)
    {
        int wide = WideOf(text) + 6;
        for (int j = y - 1; j < y + 9; j++)
            for (int i = x; i < x + wide; i++)
                if ((uint)i < Wide && (uint)j < High)
                    Pixels[j * Wide + i] = Pack(Slate(i, j) * .4f);
        Write(text, x + 3, y, color);
    }
}
