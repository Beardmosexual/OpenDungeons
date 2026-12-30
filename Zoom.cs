using System.Reflection;
using Microsoft.Xna.Framework;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// A mod can bring the camera nearer or take it farther away: of the game's picture only a part shows then, as large as all of it
/// was. The player can have the world shown as in a mirror (Triforge 1.11.0). Not in the modding API the mod is built with: looked up
/// by name, all of the picture and no mirror when it is not there.
/// </summary>
public static class Zoom
{
    private static readonly PropertyInfo Part = typeof(UiPainter).Assembly.GetType("Triforge.Presentation.Hd.Lens")
        ?.GetProperty("View", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

    private static readonly PropertyInfo Mirror = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.MirrorWorld"))
        .FirstOrDefault(t => t != null)?.GetProperty("Here", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

    /// <summary>The part of the picture that shows (its left, its top, how wide, how high: 0 to 1), null for all of it. As in a mirror:
    /// from its right, and less than nothing wide.</summary>
    public static Vector4? Shown => Part?.GetValue(null) is Vector4 { Z: not 0, W: > 0 } part ? part : null;

    /// <summary>The place Link is in is shown as in a mirror.</summary>
    public static bool IsMirrored => Mirror?.GetValue(null) is true;
}
