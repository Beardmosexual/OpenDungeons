using Microsoft.Xna.Framework.Graphics;
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// A picture the graphics card keeps for as long as nothing in it changes. The modding API's own way (UiPainter.Pixels) makes a copy of
/// it and sends that again for every picture of the screen; where the painter isn't as <see cref="Sheet"/> needs it, that is still done.
/// </summary>
public sealed class Kept
{
    // Some in turn: the graphics card may still be at the last one.
    private readonly Texture2D[] _textures = new Texture2D[3];
    private int _turn;

    /// <param name="pixels">RGBA (0xAABBGGRR), each either full or 0.</param>
    /// <param name="changed">They are not what they were the last time.</param>
    /// <param name="to">Where it goes, each of its pixels as large as the next.</param>
    public void Draw(UiPainter p, int width, int height, uint[] pixels, bool changed, Rectangle to)
    {
        if (!Sheet.Works)
        {
            p.Pixels(width, height, pixels, to);
            return;
        }
        var device = Sheet.BatchOf(p).GraphicsDevice;
        bool Fits(Texture2D t) => t is { IsDisposed: false } && t.Width == width && t.Height == height && t.GraphicsDevice == device;
        if (changed || !Fits(_textures[_turn]))
        {
            _turn = (_turn + 1) % _textures.Length;
            ref var next = ref _textures[_turn];
            if (!Fits(next))
            {
                next?.Dispose();
                next = new Texture2D(device, width, height);
            }
            next.SetData(pixels);
        }
        Sheet.Put(p, _textures[_turn], to, Color.White * p.Alpha);
    }

    /// <summary>Gives the graphics card's memory back.</summary>
    public void Drop()
    {
        for (int i = 0; i < _textures.Length; i++)
        {
            _textures[i]?.Dispose();
            _textures[i] = null;
        }
    }
}
