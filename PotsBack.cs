using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// In the game the pots that Link has lifted or broken stand at their places when he comes again, as the room is loaded anew. Some
/// are needed: his hookshot takes hold of one across a pit. A joined room stays loaded: so they are put back here, once Link is in
/// another room. What was under one and is taken stays taken, as the game keeps that itself.
/// </summary>
public sealed class PotsBack
{
    private const int States = 0x500, Places = 0x540, Slots = 16, Side = 64, SmallKey = 0xe4;
    private const ushort Pot = 0x1111, Place = 0x3fff;
    private const byte Kind = 0x70, Block = 0x27;
    private static readonly int[] Corners = { 0, Side, 1, Side + 1 };

    private readonly BlocksBack _rooms;
    private readonly Enemies _enemies;
    private readonly Action<string> _log;
    // The pictures of the pots that stood when Link came to a room, by the room and the place in the game's list.
    private readonly Dictionary<(int Room, int Slot), ushort[]> _pictures = new();
    private int _room = -1;

    public PotsBack(BlocksBack rooms, Enemies enemies, Action<string> log) => (_rooms, _enemies, _log) = (rooms, enemies, log);

    public void Clear()
    {
        _pictures.Clear();
        _room = -1;
    }

    /// <summary>For a state of the game: a room, a place in its list, then the four tiles; and by itself the room that Link is in, so
    /// that the others are not looked at again sooner than without the state.</summary>
    public int[][] Save() => _pictures.Select(p => new[] { p.Key.Room, p.Key.Slot }.Concat(p.Value.Select(w => (int)w)).ToArray()).Append(new[] { _room }).ToArray();

    public void Restore(int[][] saved)
    {
        Clear();
        foreach (var s in (saved ?? Array.Empty<int[]>()).Where(s => s?.Length == 6))
            _pictures[(s[0], s[1])] = s.Skip(2).Select(w => (ushort)w).ToArray();
        if (saved?.LastOrDefault() is { Length: 1 } last)
            _room = last[0];
    }

    /// <summary>
    /// Before a game frame with Link in control. <paramref name="room"/>: the one the game has at hand; <paramref name="inside"/>: Link is
    /// in it, if only in its half of a doorway. <paramref name="changed"/>: is told of a room whose tiles have changed, with what they do now.
    /// </summary>
    public void Step(FloorMap map, int room, bool inside, Action<int, Func<int, byte>> changed)
    {
        if (!inside || room == _room)
            return;
        _room = room;
        var m = Game.Memory;
        for (int i = 0; i < Slots; i++)
        {
            int at = (m.Word(Places + i * 2) & Place) >> 1;
            if (m.Word(States + i * 2) == Pot && m.dung_bg2_attr_table[at] == Kind + i)
                _pictures[(room, i)] = Corners.Select(c => Painter.Get(at + c)).ToArray();
        }
        foreach (int left in _pictures.Keys.Select(k => k.Room).Where(r => r != room).Distinct().ToList())
            if (_rooms.Part(map, left) is { } part && PutBack(left, part))
                changed(left, i => BlocksBack.Kind(part, i));
    }

    private bool PutBack(int room, byte[] part)
    {
        bool any = false;
        for (int i = 0; i < Slots; i++)
        {
            ushort place = BitConverter.ToUInt16(part, Places + i * 2);
            int at = (place & Place) >> 1;
            if (place == 0 || BitConverter.ToUInt16(part, States + i * 2) != Pot || BlocksBack.Kind(part, at) == Kind + i
                || !_pictures.TryGetValue((room, i), out var picture))
                continue;
            // (A block that stays where it was pushed to; and a key must not come out twice.)
            if (Corners.Any(c => BlocksBack.Kind(part, at + c) is Block or >= Kind and < Kind + Slots) || HidKey(room, place) && IsKeyLeft(room))
                continue;
            for (int c = 0; c < Corners.Length; c++)
                BlocksBack.Put(part, at + Corners[c], picture[c], (byte)(Kind + i));
            any = true;
        }
        if (any)
            _log($"pots of {room:x} back");
        return any;
    }

    private static bool HidKey(int room, ushort place) =>
        Game.World.Rooms[(RoomId)room].Original.Secrets.Any(s => s.Position == place && s.Kind == RoomSecretKind.SmallKey);

    private bool IsKeyLeft(int room) =>
        Game.Actors.Sprites.Any(s => s.State != SpriteState.Inactive && (int)s.GameType == SmallKey && _enemies.HomeOf(s.Slot) == room);
}
