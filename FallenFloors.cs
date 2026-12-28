using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// In the game a floor that has fallen away from under Link is whole again when he comes back, as the room is loaded anew. A joined room
/// stays loaded: so what falls is kept here, tile by tile, and put back once Link is in another room.
/// </summary>
public sealed class FallenFloors
{
    private const int Side = 64;
    private static readonly int[] Corners = { 0, Side, 1, Side + 1 };

    private readonly BlocksBack _rooms;
    private readonly Action<string> _log;
    // What was at each place, by the room and the place: its four tiles and what they did.
    private readonly Dictionary<(int Room, int At), (ushort[] Words, byte[] Kinds)> _were = new();

    public FallenFloors(BlocksBack rooms, Action<string> log) => (_rooms, _log) = (rooms, log);

    public void Clear() => _were.Clear();

    /// <summary>For a state of the game: a room, a place, then its tiles and what they did.</summary>
    public int[][] Save() => _were.Select(w => new[] { w.Key.Room, w.Key.At }.Concat(w.Value.Words.Select(t => (int)t)).Concat(w.Value.Kinds.Select(k => (int)k)).ToArray()).ToArray();

    public void Restore(int[][] saved)
    {
        Clear();
        int n = Corners.Length;
        foreach (var s in (saved ?? Array.Empty<int[]>()).Where(s => s?.Length == 2 + 2 * n))
            _were[(s[0], s[1])] = (s.Skip(2).Take(n).Select(t => (ushort)t).ToArray(), s.Skip(2 + n).Select(k => (byte)k).ToArray());
    }

    /// <summary>
    /// Before a game frame with Link in control. <paramref name="room"/>: the one the game has at hand; <paramref name="inside"/>: Link is
    /// in it, if only in its half of a doorway; <paramref name="falling"/>: the places where its floor falls in this frame.
    /// <paramref name="changed"/>: is told of a room whose tiles have changed, with what they do now.
    /// </summary>
    public void Step(FloorMap map, int room, bool inside, IEnumerable<int> falling, Action<int, Func<int, byte>> changed)
    {
        foreach (int at in falling)
            _were.TryAdd((room, at), (Corners.Select(c => Painter.Get(at + c)).ToArray(), Corners.Select(c => Game.Memory.dung_bg2_attr_table[at + c]).ToArray()));
        if (!inside || _were.Count == 0)
            return;
        foreach (int left in _were.Keys.Select(k => k.Room).Where(r => r != room).Distinct().ToList())
        {
            var part = _rooms.Part(map, left);
            foreach (var key in _were.Keys.Where(k => k.Room == left).ToList())
            {
                _were.Remove(key, out var was);
                for (int c = 0; c < Corners.Length && part != null; c++)
                    BlocksBack.Put(part, key.At + Corners[c], was.Words[c], was.Kinds[c]);
            }
            if (part == null)
                continue;
            _log($"floor of {left:x} back");
            changed(left, i => BlocksBack.Kind(part, i));
        }
    }
}
