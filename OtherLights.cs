using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>A light another mod put in the world: its middle on the floor, how far it reaches, how strong it is.</summary>
public readonly record struct OtherLight(float X, float Y, float Reach, float Much);

/// <summary>
/// The lights of other mods (Game.World.Lights) where Link is. The game shows them in the dark rooms it lights itself; on a joined
/// floor the dark is this mod's, so it has to make room for them.
/// </summary>
public static class OtherLights
{
    // (Which of them are where Link is, those for one frame too, only the game's own list tells.)
    private static readonly Func<int, int, int, int, bool, List<WorldLight>> Seen = typeof(LightRegistry)
        .GetMethod("InView", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, new[] { typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool) }) is { } m
        && m.ReturnType == typeof(List<WorldLight>)
        ? m.CreateDelegate<Func<int, int, int, int, bool, List<WorldLight>>>(Game.World.Lights) : null;

    // Further than this none is followed: it is more than the picture.
    private const float Most = 400;

    /// <summary>Those that reach the view, without the game's own fires. Asked as the picture is made, when every mod has added its own.</summary>
    public static OtherLight[] InView((int X, int Y, int Width, int Height) view, int ox, int oy, int frame, List<(int X, int Y, int Reach)> mine)
    {
        if (Seen?.Invoke(view.X, view.Y, view.Width, view.Height, false) is not { Count: > 0 } lights)
            return Array.Empty<OtherLight>();
        if (mine is { Count: > 0 })
            lights.RemoveAll(l => mine.Contains((l.X, l.Y, (int)l.Radius)));
        // (They flicker as they do in the game's own dark rooms.)
        return lights.Select((l, i) => new OtherLight(l.X - ox, l.Y - oy, Math.Min(l.Radius, Most) * (1 + Math.Clamp(l.Flicker, 0, 1) * 0.1f * MathF.Sin(frame * 0.18f + i * 1.7f)), Math.Clamp(l.Strength, 0, 1))).ToArray();
    }
}
