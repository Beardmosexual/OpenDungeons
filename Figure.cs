using Triforge.Api;

namespace OpenInteriors;

/// <summary>Something that stands or walks in the light: the middle of its body, how wide it is, its sprite's slot, its outline, the level it is on.</summary>
public readonly record struct Body(float X, float Y, float Radius, int Slot = -1, Figure Figure = null, bool Living = false, int Level = 0);

/// <summary>
/// The outline of a sprite as the game draws it, and what light does on it: the side toward the light is lit, the other is not.
/// With the light behind it, its edge glows all round.
/// </summary>
public sealed class Figure
{
    /// <summary>Its top left from the body's middle, its size.</summary>
    public int Left, Top, Width, Height;
    // How far each of its pixels is from the edge: 0 none of it, 1 at the edge, 2 next to it, 3 inside.
    private byte[] _depth;
    /// <summary>The lights on it now: the way to each (none: it is right on it, which lights all of it), how strong it is at each column, what it is.</summary>
    public readonly List<(float X, float Y, float[] Strength, Glow Of)> Lights = new();

    private const int Reach = 20, OnLink = 32, PieceTable = 0x800, SizeTable = 0xa20, Pieces = 128;

    /// <summary>A sprite's, null when nothing of it is drawn. <paramref name="others"/>: the middles of all those in sight, as high as
    /// they are drawn, its own too. <paramref name="link"/>: Link's own outline, asked for only when a piece is on him.</summary>
    public static Figure Of(Sprite s, List<(int X, int Y)> others, Lazy<Figure> link)
    {
        var m = Game.Memory;
        // Past the middle of a wide picture the game's 9 bits of a place go round: the sprite is looked for there.
        int x = s.X, sx = x - m.BG2HOFS_copy2, sy = s.Y - m.BG2VOFS_copy2 - s.Z;
        bool far = sx >= 256 - Reach && Near(sx - 512) > Near(sx);
        int Near(int at) => Enumerable.Range(0, Pieces).Count(e => m.Byte(PieceTable + e * 4 + 1) is < 0xf0 and var y && Math.Abs(y - sy) <= Reach
            && Math.Abs((m.Byte(PieceTable + e * 4) | (m.Byte(SizeTable + e) & 1) << 8) is var p && p >= 256 ? p - 512 - at : p - at) <= Reach);
        int left = int.MaxValue, top = int.MaxValue;
        // The picture has all that is drawn near it: what is Link's, or another sprite's, is left out.
        var not = new List<(int X, int Y, int Size)>();
        var own = new List<(int X, int Y, int Size)>();
        for (int e = 0; e < Pieces; e++)
        {
            int at = PieceTable + e * 4, px = m.Byte(at) | (m.Byte(SizeTable + e) & 1) << 8, py = m.Byte(at + 1), flags = m.Byte(at + 3), tile = m.Byte(at + 2) | (flags & 1) << 8;
            if (px >= 256)
                px -= 512;
            if (py >= 0xf0 || tile is >= 0x6c and <= 0x6f)
                continue;
            int dx = px - (far ? sx - 512 : sx), dy = py - sy;
            if (Math.Abs(dx) > Reach || Math.Abs(dy) > Reach)
                continue;
            (left, top) = (Math.Min(left, dx), Math.Min(top, dy));
            int size = (m.Byte(SizeTable + e) & 2) != 0 ? 16 : 8, mx = x + dx + size / 2, my = s.Y - s.Z + dy + size / 2;
            int Far((int X, int Y) p) => Math.Abs(p.X - mx) + Math.Abs(p.Y - my);
            int mine = Far((x + 8, s.Y - s.Z + 8));
            // Link's: in his own colors, or (his shield, his sword, a look of another make) all of it in his outline.
            int lx = x + dx - (Game.Link.X + 8), ly = s.Y - s.Z + dy - (Game.Link.Y + 12);
            bool his = (flags >> 1 & 7) == 7 || others.Exists(o => Far(o) < mine)
                || Math.Abs(lx + size / 2) < OnLink && Math.Abs(ly + size / 2) < OnLink && link.Value is { } him && him.Holds(tile, size, flags, lx - him.Left, ly - him.Top);
            (his ? not : own).Add((dx, dy, size));
        }
        if (own.Count == 0)
            return null;
        if (far)
            s.X = x - 512;
        var picture = s.Picture(Reach);
        if (far)
            s.X = x;
        if (picture == null)
            return null;
        int w = picture.Width, h = picture.Height;
        var pixels = picture.GetPixels();
        var there = new bool[w * h];
        int i = 0;
        bool Covers((int X, int Y, int Size) p) => i % w + left >= p.X && i % w + left < p.X + p.Size && i / w + top >= p.Y && i / w + top < p.Y + p.Size;
        for (; i < there.Length; i++)
            there[i] = pixels[i] >> 24 != 0 && own.Exists(Covers) && !not.Exists(Covers);
        // Cut to its own.
        int x0 = own.Min(p => p.X) - left, y0 = own.Min(p => p.Y) - top, x1 = own.Max(p => p.X + p.Size) - left, y1 = own.Max(p => p.Y + p.Size) - top;
        var cut = new bool[(x1 - x0) * (y1 - y0)];
        for (int row = y0; row < y1; row++)
            Array.Copy(there, row * w + x0, cut, (row - y0) * (x1 - x0), x1 - x0);
        return Shaped(cut, x1 - x0, y1 - y0, left + x0 - 8, top + y0 - 8 - s.Z);
    }

    /// <summary>Link's, from his middle; null when it is not to be had.</summary>
    public static Figure OfLink()
    {
        if (Game.Link.Picture() is not { } picture)
            return null;
        // (Past the middle of a wide picture the game's 9 bits of a place go round.)
        int left = picture.OffsetX < -256 ? picture.OffsetX + 512 : picture.OffsetX;
        return Shaped(Array.ConvertAll(picture.Image.GetPixels(), c => c >> 24 != 0), picture.Image.Width, picture.Image.Height, left - 8, picture.OffsetY - 12);
    }

    private static Figure Shaped(bool[] there, int w, int h, int left, int top)
    {
        bool Is(int px, int py) => px >= 0 && py >= 0 && px < w && py < h && there[py * w + px];
        var depth = new byte[w * h];
        for (int py = 0; py < h; py++)
            for (int px = 0; px < w; px++)
                if (Is(px, py))
                    depth[py * w + px] = !Is(px - 1, py) || !Is(px + 1, py) || !Is(px, py - 1) || !Is(px, py + 1) ? (byte)1
                        : !Is(px - 2, py) || !Is(px + 2, py) || !Is(px, py - 2) || !Is(px, py + 2) ? (byte)2 : (byte)3;
        return new Figure { Left = left, Top = top, Width = w, Height = h, _depth = depth };
    }

    /// <summary>Whether a pixel (from its top left) is of it.</summary>
    public bool Has(int px, int py) => px >= 0 && py >= 0 && px < Width && py < Height && _depth[py * Width + px] != 0;

    // Whether each pixel drawn of a piece is of it, the piece's top left from its own.
    private bool Holds(int tile, int size, int flags, int left, int top)
    {
        if (left < 0 || top < 0 || left + size > Width || top + size > Height)
            return false;
        var pixels = Game.Graphics.SpriteChars(tile, size, flags >> 1 & 7, (flags & 0x40) != 0).GetPixels();
        bool any = false;
        for (int i = 0; i < pixels.Length; i++)
            if (pixels[i] >> 24 != 0)
            {
                int row = i / size;
                if (!Has(left + i % size, top + ((flags & 0x80) != 0 ? size - 1 - row : row)))
                    return false;
                any = true;
            }
        return any;
    }

    /// <summary>The light on one of its pixels from some of them, by the side it is on.</summary>
    public float At(int px, int py, Glow of)
    {
        // Round, as seen from the front and above.
        float u = (px + 0.5f) * 2 / Width - 1, up = 1 - (py + 0.5f) * 2 / Height, r = u * u + up * up, light = 0;
        if (r > 1)
            (u, up, r) = (u / MathF.Sqrt(r), up / MathF.Sqrt(r), 1);
        float front = MathF.Sqrt(1 - r);
        int depth = _depth[py * Width + px];
        foreach (var (x, y, strength, kind) in Lights)
        {
            if ((kind & of) == 0)
                continue;
            if (x == 0 && y == 0)
            {
                light = Light.Add(light, strength[px]);
                continue;
            }
            float toward = x * u + 0.7f * y * (front - up) + 0.15f * (front + up);
            float edge = depth == 1 ? 1 : depth == 2 ? 0.45f : 0;
            light = Light.Add(light, strength[px] * Math.Clamp(Math.Max(toward * 1.3f + 0.05f, edge * Math.Max(0, -y)), 0, 1));
        }
        return light;
    }
}
