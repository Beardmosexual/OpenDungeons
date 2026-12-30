using System.Collections;
using System.Reflection;
using Triforge.Api;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>A picture drawn with the game's HUD, by a mod or of a part the player moved: its place there, and the part of its pixels that is drawn.</summary>
public readonly record struct HudPicture(ushort[] Pixels, int Across, int FromX, int FromY, int Width, int Height, int X, int Y, bool FlipX, bool FlipY);

/// <summary>
/// What other mods add to the screen. The modding API tells nobody of it, so it is looked up in the game's own lists: without them
/// the light and the dark go over it, as over anything else.
/// </summary>
public sealed class HudPictures
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private readonly PropertyInfo _console;
    private FieldInfo _list, _kept, _moved, _image, _pixels, _across;
    private FieldInfo[] _numbers;
    private FieldInfo _flipX, _flipY;
    private bool _none;

    public HudPictures() => _console = Game.Graphics.GetType().GetProperty("Ppu", Any);

    public List<HudPicture> Now()
    {
        var found = new List<HudPicture>();
        if (_none || _console == null)
            return found;
        try
        {
            object console = _console.GetValue(_console.GetMethod.IsStatic ? null : Game.Graphics);
            if (console == null)
                return found;
            _list ??= console.GetType().GetField("hudObjs", Any);
            // (Since Triforge 1.0.4: those that stay in their place, and what shows elsewhere, the game's own parts of the HUD too.)
            _kept ??= console.GetType().GetField("hudKept", Any);
            _moved ??= console.GetType().GetField("hudPieces", Any);
            var there = (IList)(_kept?.GetValue(console) ?? _list.GetValue(console));
            var elsewhere = (IList)_moved?.GetValue(console) ?? Array.Empty<object>();
            foreach (object o in there.Cast<object>().Concat(elsewhere.Cast<object>()))
            {
                _numbers ??= new[] { "SrcX", "SrcY", "Width", "Height", "X", "Y" }.Select(n => o.GetType().GetField(n, Any)).ToArray();
                _image ??= o.GetType().GetField("Image", Any);
                (_flipX, _flipY) = (_flipX ?? o.GetType().GetField("HFlip", Any), _flipY ?? o.GetType().GetField("VFlip", Any));
                if (_image.GetValue(o) is not { } image)
                    continue;
                _pixels ??= image.GetType().GetField("Pixels", Any);
                _across ??= image.GetType().GetField("Width", Any);
                int N(int i) => (int)_numbers[i].GetValue(o);
                found.Add(new((ushort[])_pixels.GetValue(image), (int)_across.GetValue(image), N(0), N(1), N(2), N(3), N(4), N(5),
                    (bool)_flipX.GetValue(o), (bool)_flipY.GetValue(o)));
            }
        }
        catch (Exception e) when (e is NullReferenceException or InvalidCastException or TargetInvocationException or ArgumentException)
        {
            // Another version of the game: it has them otherwise.
            _none = true;
            found.Clear();
        }
        return found;
    }

    /// <summary>Adds a drawing over the game's HUD that stays where it is, wherever the player puts the HUD.</summary>
    public static void AddFixed(Action<UiPainter> drawing)
    {
        // (Since Triforge 1.0.4 a drawing can be moved unless it is said to be fixed, and the list below has it in an object of its own.)
        if (Game.Ui.Hud.GetType().GetMethod("AddFixed", new[] { drawing.GetType() }) is { } fix)
            fix.Invoke(Game.Ui.Hud, new object[] { drawing });
        else
            Game.Ui.Hud.Add(drawing);
    }

    /// <summary>
    /// Adds a drawing over the game's picture, under all the others there (a card for an achievement, another mod's numbers), which
    /// are drawn in the order they were added. It is no part of the HUD that the player could move.
    /// </summary>
    public static void AddFirst(Action<UiPainter> drawing)
    {
        AddFixed(drawing);
        if (typeof(UiPainter).Assembly.GetType("Triforge.Presentation.Ui.UiScreens")?.GetField("s_hud", Any)?.GetValue(null) is not IList list)
            return;
        lock (list)
        {
            for (int i = 1; i < list.Count; i++)
                if (list[i] is { } o && drawing.Equals(o as Delegate ?? o.GetType().GetProperty("Draw", Any)?.GetValue(o)))
                {
                    list.RemoveAt(i);
                    list.Insert(0, o);
                    return;
                }
        }
    }
}
