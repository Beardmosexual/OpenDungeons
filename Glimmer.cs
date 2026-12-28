using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The light down in a room that is seen from above. The game lights what is around a flame by the flames it finds in the finished
/// picture (its HD lights, HdPrep.fx and Screen.fx), whichever floor they are on: it is not to find those of the room below, whose
/// light is made here, the same way, and stays down there.
/// </summary>
public static class Glimmer
{
    private const int Side = Sight.Side, Cell = 4, Cells = Side / Cell, Blur = 3;
    private const float Around = 60, Ambient = 0.58f, Strongest = 70;

    private static bool IsFlame(int r, int g, int b) => r >= 166 && g * 10 >= r * 3 && g * 100 <= r * 92 && b * 10 <= r * 4;
    private static bool IsWarm(int r, int g, int b) => r >= 150 && g * 100 >= r * 45 && g * 100 <= r * 85 && b * 100 <= r * 55;
    private static (int R, int G, int B) Of(uint c) => ((int)(c & 0xff), (int)(c >> 8 & 0xff), (int)(c >> 16 & 0xff));

    /// <summary>The lamps' and torches' light in a room, 0 to 1 for each cell of its picture. Chests and pots, gold as they are, give none.</summary>
    public static float[] Lamps(int room, uint[] picture)
    {
        var quiet = new bool[Cells * Cells];
        foreach (var o in Game.World.Rooms[(RoomId)room].Original.Objects.SelectMany(l => l))
            if ((int?)o.SpecialId is 0x19 or 0x1a or 0x2f or 0x31 or 0x32)
                for (int y = o.Y * 2; y < Math.Min(Cells, o.Y * 2 + 6); y++)
                    for (int x = o.X * 2; x < Math.Min(Cells, o.X * 2 + 8); x++)
                        quiet[y * Cells + x] |= (int?)o.SpecialId is 0x31 or 0x32 || x < o.X * 2 + 4 && y < o.Y * 2 + 4;
        var cells = new float[Cells * Cells];
        for (int cy = 0; cy < Cells; cy++)
            for (int cx = 0; cx < Cells; cx++)
            {
                if (quiet[cy * Cells + cx])
                    continue;
                float flame = 0, warm = 0;
                for (int i = 0; i < Cell * Cell; i++)
                {
                    var (r, g, b) = Of(picture[(cy * Cell + i / Cell) * Side + cx * Cell + i % Cell]);
                    float much = (r * 0.6f + g * 0.4f) / 255;
                    if (IsFlame(r, g, b))
                        flame += much;
                    else if (IsWarm(r, g, b))
                        warm += much * 0.35f;
                }
                cells[cy * Cells + cx] = flame > 0 ? Math.Min((flame + warm) / (Cell * Cell) * 3, 1) : 0;
            }
        foreach (int step in new[] { 1, 1, 2, 3 })
            cells = Spread(Spread(cells, step, 0), 0, step);
        for (int i = 0; i < cells.Length; i++)
            cells[i] = Math.Min(cells[i] * Around, 1);
        return cells;
    }

    private static float[] Spread(float[] from, int dx, int dy)
    {
        var to = new float[from.Length];
        for (int y = 0; y < Cells; y++)
            for (int x = 0; x < Cells; x++)
            {
                float sum = 0;
                int n = 0;
                for (int d = -Blur; d <= Blur; d++)
                {
                    int px = x + d * dx, py = y + d * dy;
                    if (px < 0 || py < 0 || px >= Cells || py >= Cells)
                        continue;
                    sum += from[py * Cells + px];
                    n++;
                }
                to[y * Cells + x] = sum / n;
            }
        return to;
    }

    /// <summary>That light at a point of the room.</summary>
    public static float At(float[] lamps, float x, float y)
    {
        x = Math.Clamp(x / Cell - 0.5f, 0, Cells - 1.001f);
        y = Math.Clamp(y / Cell - 0.5f, 0, Cells - 1.001f);
        int left = (int)x, top = (int)y;
        float a = x - left, b = y - top;
        float Row(int r) => lamps[r * Cells + left] * (1 - a) + lamps[r * Cells + left + 1] * a;
        return Row(top) * (1 - b) + Row(top + 1) * b;
    }

    /// <summary>A pixel down there in some of that light, beside how it looks with none, and in a fire's or a spell's with it.</summary>
    public static uint Lit(uint pixel, float much, float lamp, float fire, (int Red, int Green, int Blue) color)
    {
        var (r, g, b) = Of(pixel);
        if (lamp > 0.004f)
        {
            // A flame's light, warm where it is strong.
            float light = Ambient + lamp * 0.7f, over = Math.Max(0, light - 1) * 2, cool = Math.Min(1, light * 1.3f), still = Ambient * 1.3f;
            float Tone(float dark, float lit, float flame, int c) =>
                c * light * (float.Lerp(float.Lerp(dark, lit, cool), flame, over)) / (Ambient * float.Lerp(dark, lit, still));
            (r, g, b) = ((int)Tone(0.50f, 1.06f, 1.12f, r), (int)Tone(0.56f, 0.98f, 0.96f, g), (int)Tone(0.85f, 0.88f, 0.78f, b));
        }
        int Near(int c, int tint) => (int)((c * (1 + fire * tint / Strongest) + tint * fire * 0.7f) * much);
        return Unseen(Near(r, color.Red), Near(g, color.Green), Near(b, color.Blue));
    }

    // One the game does not take for a flame: a yellow one paler, an orange one darker. (It has five bits of each color.)
    private static uint Unseen(int r, int g, int b)
    {
        static int Five(int c) => Math.Clamp(c, 0, 255) >> 3 << 3 | Math.Clamp(c, 0, 255) >> 5;
        (r, g, b) = (Five(r), Five(g), Five(b));
        if (IsFlame(r, g, b))
        {
            const int Dim = 165;
            if (g * 10 >= r * 6)
                b = Five(r * 4 / 10 + 8);
            else
                (r, g, b) = (Dim, g * Dim / r, b * Dim / r);
        }
        return 0xff000000u | (uint)b << 16 | (uint)g << 8 | (uint)r;
    }
}
