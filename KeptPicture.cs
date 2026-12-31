using System.Diagnostics;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// A picture that stays on the graphics card for as long as it is the same: <see cref="UiPainter.Pixels"/> sends it anew each time it is
/// drawn, which a phone feels. The painter tells nobody how it draws: looked up by name, and without it, it is Pixels as before.
/// </summary>
public sealed class KeptPicture
{
    private const BindingFlags Inside = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private static readonly FieldInfo s_batch = typeof(UiPainter).GetField("_sb", Inside);
    // (A phone may lose what is on its graphics card while the game is away.)
    private const double Lasts = 3;

    // Two, by turns: the one drawn last may still be in use.
    private readonly Texture2D[] _textures = new Texture2D[2];
    private int _now;
    private Color[] _colors = Array.Empty<Color>();
    private object _of;
    private long _sent;

    /// <summary>Draws it. <paramref name="of"/>: another one as soon as the pixels are; <paramref name="by"/>: how much larger it is shown.</summary>
    public void Draw(UiPainter p, int wide, int high, int by, uint[] pixels, object of, Rectangle place)
    {
        // (The same as Pixels wherever each of its pixels is one of the screen's, or a whole number of them.)
        if (s_batch?.GetValue(p) is not SpriteBatch batch || place.Width != wide * by || place.Height != high * by || p.Alpha < 1)
        {
            p.Pixels(wide, high, pixels, place);
            return;
        }
        var texture = _textures[_now];
        if (texture == null || texture.IsDisposed || texture.GraphicsDevice != batch.GraphicsDevice || texture.Width != place.Width || texture.Height != place.Height
            || !ReferenceEquals(of, _of) || Stopwatch.GetElapsedTime(_sent).TotalSeconds > Lasts)
        {
            _now ^= 1;
            texture = _textures[_now];
            if (texture == null || texture.IsDisposed || texture.GraphicsDevice != batch.GraphicsDevice || texture.Width != place.Width || texture.Height != place.Height)
            {
                texture?.Dispose();
                texture = _textures[_now] = new Texture2D(batch.GraphicsDevice, place.Width, place.Height);
            }
            if (!ReferenceEquals(of, _of) || _colors.Length != place.Width * place.Height)
                Fill(wide, high, by, pixels);
            texture.SetData(_colors);
            (_of, _sent) = (of, Stopwatch.GetTimestamp());
        }
        batch.Draw(texture, place, Color.White);
    }

    private void Fill(int wide, int high, int by, uint[] pixels)
    {
        int across = wide * by;
        if (_colors.Length != across * high * by)
            _colors = new Color[across * high * by];
        for (int y = 0; y < high; y++)
        {
            int at = y * by * across, first = at;
            for (int x = 0; x < wide; x++)
            {
                uint c = pixels[y * wide + x];
                var color = c >> 24 < 128 ? Color.Transparent : new Color(c | 0xff000000);
                for (int i = 0; i < by; i++)
                    _colors[at++] = color;
            }
            for (int i = 1; i < by; i++)
                Array.Copy(_colors, first, _colors, first + i * across, across);
        }
    }
}
