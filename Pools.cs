using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The light Triforge itself spreads around flames in the dark rooms it lights (its HD lights: HdPrep.fx, FireCells to LightMap), worked
/// out as it does: how much fire is in each cell of the picture, slowly brought up, then blurred twice, near and wide.
/// What the shade takes away of a light behind a wall is less by this: that light is there too.
/// </summary>
public sealed class Pools
{
    /// <summary>A flame's pixel in the world. <paramref name="Fire"/>: how bright, below 0 for the warm ones around it.</summary>
    public readonly record struct Pixel(int X, int Y, float Fire);

    private const int Cell = 4, Margin = 22, Flame = 4, Jump = 16;
    private const float Smoothing = 0.06f, Gain = 60, Least = 0.00001f;
    // A torch's flame, two tiles by two, in cells: its middle and around it.
    private const float Middle = 0.62f, Rim = 0.16f;

    private float[] _now = Array.Empty<float>(), _warm = Array.Empty<float>(), _kept = Array.Empty<float>(), _near = Array.Empty<float>(), _wide = Array.Empty<float>(), _work = Array.Empty<float>();
    private int _left, _top, _width, _height, _place = -1;

    /// <summary>Some flame gives light.</summary>
    public bool Any { get; private set; }

    public void Clear() => (Any, _place) = (false, -1);

    /// <summary>Once a frame. <paramref name="torches"/>: the middles of those that burn.</summary>
    public void Step(int place, int viewX, int viewY, int viewWidth, int viewHeight, IEnumerable<(int X, int Y)> torches, IEnumerable<Pixel> flames)
    {
        int left = (viewX >> 2) - Margin, top = (viewY >> 2) - Margin, width = (viewWidth + Cell - 1) / Cell + 2 * Margin, height = (viewHeight + Cell - 1) / Cell + 2 * Margin;
        bool fresh = place != _place || width != _width || height != _height || Math.Abs(left - _left) > Jump || Math.Abs(top - _top) > Jump;
        if (_now.Length != width * height)
            (_now, _warm, _kept, _near, _wide, _work) = (new float[width * height], new float[width * height], new float[width * height], new float[width * height], new float[width * height], new float[width * height]);
        Array.Clear(_now);
        Array.Clear(_warm);
        foreach (var p in flames)
        {
            int x = (p.X >> 2) - left, y = (p.Y >> 2) - top;
            if (x < 0 || y < 0 || x >= width || y >= height)
                continue;
            if (p.Fire > 0)
                _now[y * width + x] += p.Fire;
            else
                _warm[y * width + x] -= p.Fire;
        }
        for (int i = 0; i < _now.Length; i++)
            if (_now[i] > 0)
                _now[i] = Math.Min((_now[i] + _warm[i]) / (Cell * Cell) * 3, 1);
        foreach (var (tx, ty) in torches)
            for (int i = 0; i < Flame * Flame; i++)
            {
                int cx = i % Flame, cy = i / Flame, x = (tx >> 2) - Flame / 2 + cx - left, y = (ty >> 2) - Flame / 2 + cy - top;
                if (x >= 0 && y >= 0 && x < width && y < height)
                    _now[y * width + x] = Math.Max(_now[y * width + x], cx is 1 or 2 && cy is 1 or 2 ? Middle : Rim);
            }
        float most = 0;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int bx = x + left - _left, by = y + top - _top;
                float now = _now[y * width + x], before = fresh || bx < 0 || by < 0 || bx >= width || by >= height ? now : _kept[by * width + bx];
                float light = before + (now - before) * (fresh ? 1 : Smoothing);
                _work[y * width + x] = light;
                most = Math.Max(most, light);
            }
        (_kept, _work) = (_work, _kept);
        (_left, _top, _width, _height, _place) = (left, top, width, height, place);
        Any = most > Least;
        if (!Any)
            return;
        _kept.CopyTo(_near, 0);
        for (int i = 0; i < 2; i++)
            Blur(_near, 1);
        _near.CopyTo(_wide, 0);
        Blur(_wide, 2);
        Blur(_wide, 3);
    }

    // The mean of seven cells, every so many, across and then down: of those there are.
    private void Blur(float[] cells, int apart)
    {
        Run(cells, _work, _height, _width, _width, 1, apart);
        Run(_work, cells, _width, _height, 1, _width, apart);
    }

    private static void Run(float[] from, float[] to, int lines, int length, int line, int step, int apart)
    {
        const int Around = 3;
        for (int l = 0; l < lines; l++)
            for (int first = 0; first < apart; first++)
            {
                float sum = 0;
                int count = 0;
                for (int i = first; i < length && i < first + Around * apart; i += apart)
                    (sum, count) = (sum + from[l * line + i * step], count + 1);
                for (int i = first; i < length; i += apart)
                {
                    int comes = i + Around * apart, goes = i - (Around + 1) * apart;
                    if (comes < length)
                        (sum, count) = (sum + from[l * line + comes * step], count + 1);
                    if (goes >= 0)
                        (sum, count) = (sum - from[l * line + goes * step], count - 1);
                    to[l * line + i * step] = Math.Max(0, sum / count);
                }
            }
    }

    /// <summary>At a point of the world: the glow right around a flame, and its wide light, 0 to 1.</summary>
    public (float Near, float Wide) At(float x, float y)
    {
        if (!Any)
            return (0, 0);
        float cx = Math.Clamp((x + 0.5f) / Cell - 0.5f - _left, 0, _width - 1.001f), cy = Math.Clamp((y + 0.5f) / Cell - 0.5f - _top, 0, _height - 1.001f);
        int ix = (int)cx, iy = (int)cy, at = iy * _width + ix;
        (cx, cy) = (cx - ix, cy - iy);
        float Of(float[] cells) => (cells[at] * (1 - cx) + cells[at + 1] * cx) * (1 - cy) + (cells[at + _width] * (1 - cx) + cells[at + _width + 1] * cx) * cy;
        return (Of(_near), Math.Min(1, Of(_wide) * Gain));
    }

    /// <summary>What a pixel counts as fire: the flame's own colors, and below 0 the warm ones that count beside those only.</summary>
    public static float FireOf(uint color)
    {
        int r = (int)(color & 0xff), g = (int)(color >> 8 & 0xff), b = (int)(color >> 16 & 0xff);
        float much = (r * 0.6f + g * 0.4f) / 255;
        if (color >> 24 == 0)
            return 0;
        if (r >= 166 && g * 10 >= r * 3 && g * 100 <= r * 92 && b * 10 <= r * 4)
            return much;
        return r >= 150 && g * 100 >= r * 45 && g * 100 <= r * 85 && b * 100 <= r * 55 ? much * -0.35f : 0;
    }
}
