using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The game lights the room around every pixel of a flame's color (HdPrep.fx), and leaves out the sprites, but only those of the last
/// four of their palettes: an orange enemy of the first four goes about like a torch. Its color is made one the game does not take for
/// a flame, the nearest there is.
/// </summary>
public sealed class Embers
{
    // The colors of the first four palettes of the sprites. One that would have to change more than this stays.
    private const int First = 128, Count = 64, Most = 2;
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    // The console's picture is not in the modding API.
    private static readonly FieldInfo Env = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.ZeldaRtl")).FirstOrDefault(t => t != null)?.GetField("Env", Any);

    private readonly Dictionary<ushort, ushort> _known = new();
    private object _picture;
    private ushort[] _colors;

    /// <summary>After a game frame.</summary>
    public void After()
    {
        var console = Env?.GetValue(null);
        var picture = console?.GetType().GetField("ppu", Any)?.GetValue(console);
        if (picture != _picture)
            (_picture, _colors) = (picture, picture?.GetType().GetField("cgram", Any)?.GetValue(picture) as ushort[]);
        if (_colors == null || _colors.Length < First + Count)
            return;
        for (int i = First; i < First + Count; i++)
            if ((i & 15) != 0)
                _colors[i] = Quiet(_colors[i]);
    }

    private ushort Quiet(ushort color)
    {
        if (_known.TryGetValue(color, out ushort quiet))
            return quiet;
        int r = color & 31, g = color >> 5 & 31, b = color >> 10 & 31;
        quiet = color;
        if (IsFlame(r, g, b))
        {
            int best = Most + 1;
            for (int less = 0; less <= Most; less++)
                for (int more = 0; less + more < best; more++)
                    if (r - less >= 0 && b + more < 32 && !IsFlame(r - less, g, b + more))
                        (best, quiet) = (less + more, (ushort)(color & 0x8000 | r - less | g << 5 | b + more << 10));
        }
        return _known[color] = quiet;
    }

    // As the game has it, of five bits a color.
    private static bool IsFlame(int r, int g, int b)
    {
        (r, g, b) = (r << 3 | r >> 2, g << 3 | g >> 2, b << 3 | b >> 2);
        return r >= 166 && g * 10 >= r * 3 && g * 100 <= r * 92 && b * 10 <= r * 4;
    }
}
