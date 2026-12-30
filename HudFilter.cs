using System.Reflection;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// What the game's picture filters do to the HUD's outline: they round its pixels' corners with the picture behind it. Each pixel is
/// taken in 3 x 3 parts, as by the filter Scale3x (AdvMAME3x), and the parts that show what is behind have to be shaded like that,
/// or they stay as light dots around the HUD in the dark.
/// </summary>
public static class HudFilter
{
    /// <summary>The color of a pixel where the HUD has none.</summary>
    public const int None = -1;

    public const int Parts = 3;

    // These keep the pixels square.
    private static readonly string[] Square = { "", "sharp" };

    // The modding API does not tell the player's filter.
    private static readonly PropertyInfo General = AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name.StartsWith("Triforge")).Select(a => Types(a).FirstOrDefault(t => t?.Name == "SettingsStore")?.GetProperty("General")).FirstOrDefault(p => p != null);
    private static PropertyInfo _display, _filter;

    private static Type[] Types(Assembly of)
    {
        try { return of.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types; }
    }

    /// <summary>Whether the player's filter rounds corners. Where it cannot be found, it is taken to keep them.</summary>
    public static bool Rounds => Name is { } name && !Square.Contains(name);

    /// <summary>Whether it takes the very parts that <see cref="Behind"/> tells. The others come close: good enough for the dark
    /// over the HUD's black, not for light.</summary>
    public static bool IsExact => Name == "scale3x";

    private static string Name
    {
        get
        {
            if (General?.GetValue(null) is not { } settings)
                return null;
            _display ??= settings.GetType().GetProperty("Display");
            if (_display?.GetValue(settings) is not { } display)
                return null;
            _filter ??= display.GetType().GetProperty("Filter");
            return _filter?.GetValue(display) as string;
        }
    }

    /// <summary>The parts of one of the HUD's pixels that show what is behind it, a bit for each, row by row.</summary>
    public static int Behind(Func<int, int, int> color, int x, int y)
    {
        int b = color(x, y - 1), d = color(x - 1, y), f = color(x + 1, y), h = color(x, y + 1);
        if (b != None && d != None && f != None && h != None)
            return 0;
        int e = color(x, y), a = color(x - 1, y - 1), c = color(x + 1, y - 1), g = color(x - 1, y + 1), i = color(x + 1, y + 1);
        // The corner between two sides that are alike takes their color.
        bool db = d == b && b != f && d != h, bf = b == f && b != d && f != h, dh = d == h && d != b && h != f, hf = h == f && d != h && b != f;
        int parts = 0;
        void Set(int part, bool taken, int from)
        {
            if (taken && from == None)
                parts |= 1 << part;
        }
        Set(0, db, d);
        Set(1, db && e != c || bf && e != a, b);
        Set(2, bf, f);
        Set(3, db && e != g || dh && e != a, d);
        Set(5, bf && e != i || hf && e != c, f);
        Set(6, dh, d);
        Set(7, dh && e != i || hf && e != g, h);
        Set(8, hf, f);
        return parts;
    }
}
