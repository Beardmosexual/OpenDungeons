using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The room that is on the screen. On stairs or in a fall the game has the next one's number and its tiles well before it shows
/// it: until the picture has gone dark, it is still the one he leaves. Through a door the next one comes in as soon as it is loaded.
/// </summary>
public sealed class Loaded
{
    private const int Play = 7, Tiles = 4096, FirstColor = 32, Colors = 128, Dark = 2;
    // The ways from one room to another. (In the others the game goes through the rooms of a joined floor, to work their doors.)
    private const int Door = 2, Stairs = 6, Fall = 7, Spiral = 14, StraightFirst = 18, StraightLast = 19, Warp = 21;
    private long _sum;
    // Its tiles; how bright the floor's colors were as he set off, and at their lowest.
    private int _start, _low;

    private int _room = -1;

    /// <summary>Its number.</summary>
    public int Room => Waits ? _room : Game.Memory.dungeon_room_index;

    /// <summary>The game has said another number already.</summary>
    public bool Waits => _room >= 0 && _room != Game.Memory.dungeon_room_index && Game.Memory.player_is_indoors != 0
        && Game.Memory.main_module_index == Play
        && Game.Memory.submodule_index is Door or Stairs or Fall or Spiral or StraightFirst or StraightLast or Warp;

    /// <summary>The game is at another moment.</summary>
    public void Clear() => _room = -1;

    /// <summary>For a state.</summary>
    public int[] Save() => new[] { _room, (int)(_sum >> 32), (int)_sum, _start, _low };

    /// <summary>As it was when the state was saved; null: not known.</summary>
    public void Restore(int[] saved)
    {
        _room = -1;
        if (saved is { Length: 5 })
            (_room, _sum, _start, _low) = (saved[0], (long)saved[1] << 32 | (uint)saved[2], saved[3], saved[4]);
    }

    /// <summary>After a game frame.</summary>
    public void Step()
    {
        var m = Game.Memory;
        if (m.player_is_indoors == 0)
        {
            _room = -1;
            return;
        }
        long sum = 17;
        for (int i = 0; i < Tiles; i++)
            sum = sum * 31 + m.Get_dung_bg2(i);
        int light = 0;
        for (int i = FirstColor; i < Colors; i++)
        {
            int c = m.Get_main_palette_buffer(i);
            light += (c & 31) + (c >> 5 & 31) + (c >> 10 & 31);
        }
        if (_room == m.dungeon_room_index)
            (_sum, _start, _low) = (sum, light, light);
        _low = Math.Min(_low, light);
        bool scrolls = m.submodule_index == Door;
        // (Black, or on its way up again.)
        bool turned = light <= (Colors - FirstColor) * Dark || _low < _start / 2 && light > _low + (Colors - FirstColor) * Dark;
        if (!Waits || (scrolls ? sum != _sum : turned))
            (_room, _sum, _start, _low) = (m.dungeon_room_index, sum, light, light);
    }
}
