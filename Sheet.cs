using System.Reflection;
using Microsoft.Xna.Framework.Graphics;
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// A picture the size of the game's, drawn over it at once with sharp pixels. The modding API's own (UiPainter.Veil) is soft from one
/// point to the next, so the painter's way to begin a sharp one is looked up by name; where it is not there, <see cref="Works"/> is false.
/// </summary>
public sealed class Sheet
{
    private const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo Batch = typeof(UiPainter).GetField("_sb", Own);
    private static readonly MethodInfo Begin = typeof(UiPainter).GetMethod("Begin", Own, null, new[] { typeof(BlendState), typeof(SamplerState) }, null);
    private static readonly object[] Sharp = { BlendState.AlphaBlend, SamplerState.PointClamp }, Soft = { BlendState.AlphaBlend, SamplerState.LinearClamp };

    public static bool Works { get; } = Batch?.FieldType == typeof(SpriteBatch) && Begin != null;

    // Some in turn: the graphics card may still be at the last one.
    private readonly Texture2D[] _textures = new Texture2D[3];
    private int _turn;
    private Color[] _colors = Array.Empty<Color>();
    private int _width, _height;
    private bool _new;

    public void Clear(int width, int height)
    {
        (_width, _height, _new) = (width, height, true);
        if (_colors.Length != width * height)
            _colors = new Color[width * height];
        else
            Array.Clear(_colors);
    }

    /// <summary>A color over what is there already, as the screen would mix them: one with no opacity is added.</summary>
    public void Lay(int left, int top, int right, int bottom, Color c)
    {
        int left255 = 255 - c.A;
        for (int y = top; y < bottom; y++)
            foreach (ref var at in _colors.AsSpan(y * _width + left, right - left))
                at = at.PackedValue == 0 ? c : new Color(Math.Min(255, c.R + Under(at.R)), Math.Min(255, c.G + Under(at.G)), Math.Min(255, c.B + Under(at.B)), Math.Min(255, c.A + Under(at.A)));

        int Under(int v) => (v * left255 + 127) / 255;
    }

    /// <param name="part">How much of it is seen, from 0 to 1.</param>
    public void Draw(UiPainter p, Rectangle to, float part = 1)
    {
        var batch = BatchOf(p);
        if (_new)
        {
            _new = false;
            _turn = (_turn + 1) % _textures.Length;
            ref var next = ref _textures[_turn];
            if (next == null || next.IsDisposed || next.Width != _width || next.Height != _height || next.GraphicsDevice != batch.GraphicsDevice)
            {
                next?.Dispose();
                next = new Texture2D(batch.GraphicsDevice, _width, _height);
            }
            next.SetData(_colors);
        }
        Put(p, _textures[_turn], to, Color.White * (p.Alpha * part));
    }

    /// <summary>What a painter draws with.</summary>
    public static SpriteBatch BatchOf(UiPainter p) => (SpriteBatch)Batch.GetValue(p);

    /// <summary>A picture with sharp pixels, among the painter's own things.</summary>
    public static void Put(UiPainter p, Texture2D picture, Rectangle to, Color by)
    {
        var batch = BatchOf(p);
        batch.End();
        Begin.Invoke(p, Sharp);
        batch.Draw(picture, to, by);
        batch.End();
        Begin.Invoke(p, Soft);
    }
}
