using Triforge.Api;

namespace OpenInteriors;

/// <summary>Link's lamp: whether it burns, and whether he has it in hand (on a button), eased in and out.</summary>
public sealed class InHand
{
    private const int Lamp = 11, Frames = 10;
    // The items on the buttons: the console's one, and the three the port has more of.
    private const int ItemX = 0x656, ItemL = 0x657, ItemR = 0x658;
    private readonly Options _options;
    private float _much;
    private int _beat;

    public InHand(Options options) => _options = options;

    /// <summary>Once a frame. <paramref name="free"/>: he can walk about, or has a menu open over it.</summary>
    public void Step(bool free)
    {
        var m = Game.Memory;
        bool held = _options.Lantern && m.link_item_torch != 0 && (m.hud_cur_item == Lamp || m.Byte(ItemX) == Lamp || m.Byte(ItemL) == Lamp || m.Byte(ItemR) == Lamp);
        _much = Math.Clamp(_much + (held && free ? 1f : -1f) / Frames, 0, 1);
        _beat++;
    }

    /// <summary>It as it is now, places from an origin.</summary>
    public Lamp At(int originX, int originY)
    {
        var m = Game.Memory;
        int way = m.link_direction_facing >> 1 & 3;
        return new Lamp(Game.Link.X + 8 - originX, Game.Link.Y + 12 - originY, way == 2 ? -1 : way == 3 ? 1 : 0, way == 0 ? -1 : way == 1 ? 1 : 0,
                        m.link_item_torch != 0 ? Light.Flicker(_beat) : 0, m.link_is_on_lower_level != 0 ? 1 : 0, _much * _options.LanternLight / 100f);
    }
}
