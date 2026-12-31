using System.Reflection;
using Microsoft.Xna.Framework;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>What Triforge says of two fingers on a mod's screen. Not in the modding API this is built with: looked up by name.</summary>
public static class Fingers
{
    private static Func<UiInput, T> Get<T>(string name) =>
        typeof(UiInput).GetProperty(name) is { } it && it.PropertyType == typeof(T) ? it.GetMethod.CreateDelegate<Func<UiInput, T>>() : null;

    private static readonly Func<UiInput, bool> Two = Get<bool>("TwoFingers");
    private static readonly Func<UiInput, float> By = Get<float>("Pinch");
    private static readonly Func<UiInput, Vector2> From = Get<Vector2>("PinchFrom"), To = Get<Vector2>("PinchTo");
    private static readonly Func<UiInput, int> Floor = Get<int>("FloorSwipe");

    /// <summary>Triforge tells of them.</summary>
    public static bool AreTold { get; } = Two != null && By != null && From != null && To != null && Floor != null;

    /// <summary>Two are there: how much nearer, from where to where, and a floor up (1) or down (-1). Null: they are not.</summary>
    public static (float By, Vector2 From, Vector2 To, int Floor)? On(UiInput input) =>
        AreTold && Two(input) ? (By(input), From(input), To(input), Floor(input)) : null;
}
