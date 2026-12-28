using System.Reflection;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// With motion smoothing on, the game draws pictures part of the way from one frame to the next: how far the camera and Link
/// are in the picture now from their places in the frame. Not in the modding API: looked up by name, none when it is not there.
/// </summary>
public static class Between
{
    private static readonly Type Smoothing = typeof(UiPainter).Assembly.GetType("Triforge.Presentation.Hd.MotionSmoothing");
    private static readonly FieldInfo[] Fields = Find();

    public static (int X, int Y) Camera => (Read(0), Read(1));
    public static (int X, int Y) Link => (Read(2), Read(3));

    private static readonly FieldInfo[] Places = new[] { "ObjDX", "ObjDY" }.Select(n => Smoothing?.GetField(n, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)).ToArray();

    /// <summary>A sprite's, by its slot. Those past the console's 16 are not moved on their own.</summary>
    public static (int X, int Y) Sprite(int slot) => slot is >= 0 and < 16 ? Thing(slot + 1) : (0, 0);

    /// <summary>Any of the game's objects: 0 Link, from 1 the sprites, from 17 what he shoots.</summary>
    public static (int X, int Y) Thing(int index) =>
        index >= 0 && Places.All(f => f?.FieldType == typeof(int[])) && Places[0].GetValue(null) is int[] x && Places[1].GetValue(null) is int[] y && index < x.Length && index < y.Length
            ? (x[index], y[index]) : (0, 0);

    private static FieldInfo[] Find()
    {
        var fields = new[] { "CamDX", "CamDY", "LinkDX", "LinkDY" }.Select(n => Smoothing?.GetField(n, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)).ToArray();
        return fields.All(f => f?.FieldType == typeof(int)) ? fields : null;
    }

    private static int Read(int i) => Fields == null ? 0 : (int)Fields[i].GetValue(null);
}
