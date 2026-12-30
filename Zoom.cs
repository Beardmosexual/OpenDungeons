using System.Reflection;
using Microsoft.Xna.Framework;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// A mod can bring the camera nearer or take it farther away: of the game's picture only a part shows then, as large as all of it
/// was. Not in the modding API the mod is built with: looked up by name, all of the picture when it is not there.
/// </summary>
public static class Zoom
{
    private static readonly PropertyInfo Part = typeof(UiPainter).Assembly.GetType("Triforge.Presentation.Hd.Lens")
        ?.GetProperty("View", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

    /// <summary>The part of the picture that shows (its left, its top, how wide, how high: 0 to 1), null for all of it.</summary>
    public static Vector4? Shown => Part?.GetValue(null) is Vector4 { Z: > 0, W: > 0 } part ? part : null;
}
