using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// What the game shows of a room that is not on a joined floor. A wide picture is black beside it, and so is a dark room round the
/// lamp's light with the game's own lights off: a color put on that would be seen as a haze in the black.
/// </summary>
public static class Shown
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private delegate void Space(bool commit, out int left, out int right, out int bottom, out int shiftX, out int shiftY);

    private static readonly Space Sides = Find("Triforge.ZeldaGame.ZeldaRtl")?.GetMethod("ComputeSideSpace", Any) is { } how
        ? (Space)Delegate.CreateDelegate(typeof(Space), how, false) : null;
    private static readonly PropertyInfo General = Find("Triforge.Engine.Settings.SettingsStore")?.GetProperty("General", Any);

    private static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);

    /// <summary>From where to where of the world it goes across, all there is where it cannot be told.</summary>
    public static (int Left, int Right) Across()
    {
        const int Screen = 256;
        if (Sides == null)
            return (int.MinValue, int.MaxValue);
        Sides(false, out int left, out int right, out _, out int shift, out _);
        int x = Game.Memory.BG2HOFS_copy2 + shift;
        return (x - left, x + Screen + right);
    }

    /// <summary>A dark room shows in the lamp's light alone: the game's own lights are off, and no torch burns.</summary>
    public static bool OnlyByLamp()
    {
        if (Game.Memory.TS_copy == 0 || General?.GetValue(null) is not { } general)
            return false;
        object effects = Of(general, "Effects");
        return effects != null && Of(effects, "Lights") is false;
    }

    private static object Of(object from, string name) => from.GetType().GetProperty(name, Any)?.GetValue(from) ?? from.GetType().GetField(name, Any)?.GetValue(from);
}
