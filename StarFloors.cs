using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// A star tile changes where a room's holes are. In the game they are at their first places again when Link comes back, as the room is
/// loaded anew. A joined room stays loaded: so what a star changes is kept here, tile by tile, and put back once Link is in another room.
/// </summary>
public sealed class StarFloors
{
    // Where the game keeps which set of holes a room has (none yet: the first), and the step in which it changes them.
    private const int Set = 0x4ba, Changing = 3, Tiles = 4096;

    private readonly BlocksBack _rooms;
    private readonly Action<string> _log;
    // What was at each tile, by the room and the tile, and what it did.
    private readonly Dictionary<(int Room, int At), (ushort Word, byte Kind)> _were = new();
    // The floor as it was just before a change.
    private readonly ushort[] _words = new ushort[Tiles];
    private readonly byte[] _kinds = new byte[Tiles];
    private int _changing = -1;

    public StarFloors(BlocksBack rooms, Action<string> log) => (_rooms, _log) = (rooms, log);

    public void Clear()
    {
        _were.Clear();
        _changing = -1;
    }

    /// <summary>For a state of the game: a room, a tile, then its picture and what it did.</summary>
    public int[][] Save() => _were.Select(w => new[] { w.Key.Room, w.Key.At, w.Value.Word, w.Value.Kind }).ToArray();

    public void Restore(int[][] saved)
    {
        Clear();
        foreach (var s in (saved ?? Array.Empty<int[]>()).Where(s => s?.Length == 4 && s[1] is >= 0 and < Tiles))
            _were[(s[0], s[1])] = ((ushort)s[2], (byte)s[3]);
    }

    /// <summary>Before any game frame. <paramref name="room"/>: the one the game has at hand.</summary>
    public void Before(FloorMap map, int room)
    {
        var m = Game.Memory;
        if (m.submodule_index == Changing)
        {
            if (_changing == room || !OwnSwitches.HasStars(map.Rules[room]))
                return;
            _changing = room;
            for (int i = 0; i < Tiles; i++)
                (_words[i], _kinds[i]) = (Painter.Get(i), m.dung_bg2_attr_table[i]);
        }
        else if (_changing >= 0)
        {
            // (The first change counts: what was there when he came.)
            for (int i = 0; i < Tiles && _changing == room; i++)
                if (Painter.Get(i) != _words[i] || m.dung_bg2_attr_table[i] != _kinds[i])
                    _were.TryAdd((room, i), (_words[i], _kinds[i]));
            _changing = -1;
        }
    }

    /// <summary>
    /// Before a game frame with Link in control. <paramref name="inside"/>: Link is in the room, if only in its half of a doorway.
    /// <paramref name="changed"/>: is told of a room whose tiles have changed, with what they do now.
    /// </summary>
    public void Step(FloorMap map, int room, bool inside, Action<int, Func<int, byte>> changed)
    {
        if (!inside || _were.Count == 0)
            return;
        foreach (int left in _were.Keys.Select(k => k.Room).Where(r => r != room).Distinct().ToList())
        {
            var part = _rooms.Part(map, left);
            foreach (var key in _were.Keys.Where(k => k.Room == left).ToList())
            {
                _were.Remove(key, out var was);
                if (part != null)
                    BlocksBack.Put(part, key.At, was.Word, was.Kind);
            }
            if (part == null)
                continue;
            part[Set] = 0;
            _log($"holes of {left:x} back");
            changed(left, i => BlocksBack.Kind(part, i));
        }
    }
}
