using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The game counts the keys of a room as they come up, from none each time it loads one, and keeps by that number which is taken: there are
/// flags for two. A joined floor is loaded once for all its rooms, so its third key would never come up, and the second would be kept as one its
/// room does not have. Here each is taken from the room it came up in, wherever Link is, and is that room's first. The game's own rooms on joined
/// floors have no more than one; those of a hack can have two: what lies there goes by its order, and what comes up is the next one not taken.
/// What lies on a torch, and pieces of heart, the game leaves out as it sets them up when Link's room has given its own:
/// those go by their own rooms too.
/// </summary>
public sealed class RoomKeys : Behavior
{
    private const int SmallKey = 0xe4, BigKey = 0xe5, TorchKey = 0x3b, HeartPiece = 0xeb, First = 0x4000, Second = 0x2000, SixChests = 6;
    // Frames after Link comes to a room in which what is missing is put there: the game may still be setting things up.
    private const int Settling = 4, Near = 16, SettingUp = 8;
    // Of what is kept of a room, the game's flags of now are four bits up.
    private const int Kept = 4, StateBits = 0x402;

    private readonly Enemies _enemies;
    private readonly BlocksBack _blocks;
    private readonly Dictionary<int, bool> _one = new();
    // What lies about from the start: where, from the floor's top left, and its flag.
    private readonly List<(int Room, int Type, int X, int Y, int Floor, int Flag)> _things = new();
    private readonly HashSet<int> _made = new();
    // Of rooms with two keys: where those that lie there are, in order; and which each one that is there now is.
    private readonly Dictionary<int, List<(int Type, int X, int Y)>> _two = new();
    private readonly Dictionary<int, (int Room, int Number)> _numbers = new();
    private int _settling, _lent;
    private FloorMap _map;
    private int _room = -1, _x, _y;

    private RoomKeys(Enemies enemies, BlocksBack blocks) => (_enemies, _blocks) = (enemies, blocks);

    public static RoomKeys Install(Enemies enemies, BlocksBack blocks)
    {
        var keys = new RoomKeys(enemies, blocks);
        foreach (int type in new[] { SmallKey, BigKey, TorchKey, HeartPiece })
            Game.Sprites[(SpriteId)type].Behavior = keys;
        return keys;
    }

    /// <summary>Before a game frame of play, on a joined floor whose rooms the game has all brought in. <paramref name="room"/>: the one it has loaded.</summary>
    public void Step(FloorMap map, int room, int originX, int originY)
    {
        var m = Game.Memory;
        if (_map != map)
            Read(map);
        (_x, _y) = (originX, originY);
        m.byte_7E0B9B = 0;
        var there = Game.Actors.Sprites.Where(s => (int)s.GameType is SmallKey or BigKey or TorchKey).ToList();
        if (_numbers.Count > 0)
            foreach (int slot in _numbers.Keys.Where(k => there.All(s => s.Slot != k)).ToList())
                _numbers.Remove(slot);
        foreach (var s in there)
            m.sprite_die_action[s.Slot] = (byte)NumberOf(s, room);
        if (room != _room)
        {
            _settling = Settling;
            _made.Clear();
        }
        if (room >= 0)
            Mind(room, originX, originY);
        if (room == _room)
            return;
        _room = room;
        // Taken as the second key of a floor, before this was so.
        if (room >= 0 && HasOne(room) && (m.dung_savegame_state_bits & (First | Second)) == Second)
            m.dung_savegame_state_bits |= First;
    }

    // Those taken from their own rooms are gone, the others there.
    private void Mind(int room, int originX, int originY)
    {
        var m = Game.Memory;
        bool settles = _settling > 0 && _settling-- > 0;
        for (int i = 0; i < _things.Count; i++)
        {
            var t = _things[i];
            int x = originX + t.X, y = originY + t.Y;
            var there = Game.Actors.Sprites.FirstOrDefault(s => (int)s.GameType == t.Type && (_enemies.HomeOf(s.Slot) is var home && home == t.Room || home < 0 && Math.Abs(s.X - x) < Near && Math.Abs(s.Y - y) < Near)
                && FlagOf(t.Type, s.X) == t.Flag);
            if ((Flags(t.Room, room) & t.Flag) != 0)
            {
                if (there != null && t.Room != room)
                    there.State = SpriteState.Inactive;
                continue;
            }
            if (there == null && settles && _made.Add(i) && _enemies.Bring(t.Type, x, y) is { } made)
            {
                made.Floor = t.Floor;
                there = made;
            }
            // The game is about to look at the flags of Link's room for it: they are not that for a frame.
            if (there != null && t.Room != room && (int)there.State == SettingUp)
                _lent |= m.dung_savegame_state_bits & t.Flag;
            // (It looks at the first one's flag for each on a torch.)
            else if (there != null && t.Type == TorchKey && t.Flag == Second && (int)there.State == SettingUp)
                _lent |= m.dung_savegame_state_bits & First;
        }
        m.dung_savegame_state_bits &= (ushort)~_lent;
    }

    /// <summary>After the game frame.</summary>
    public void After()
    {
        if (_lent == 0)
            return;
        var m = Game.Memory;
        // (The game may have put the room's flags away in that frame.)
        if (_room >= 0 && _map != null)
            Take(_room, _lent);
        _lent = 0;
    }

    /// <summary>Link left the floor.</summary>
    public void Forget()
    {
        After();
        (_map, _room, _settling) = (null, -1, 0);
        _things.Clear();
        _made.Clear();
        _two.Clear();
        _numbers.Clear();
    }

    private void Read(FloorMap map)
    {
        Forget();
        _map = map;
        foreach (var (room, list) in map.Sprites)
        {
            // (The game counts them from the last of its list.)
            var lying = list.Where(p => !p.IsKeyDrop && (p.Type is SmallKey or BigKey or TorchKey))
                .Select(p => ((int)p.Type, map.RoomX(room) + (p.B1 << 4 & 0x1ff), map.RoomY(room) + (p.B0 << 4 & 0x1ff))).Reverse().ToList();
            if (lying.Count + list.Count(p => p.IsKeyDrop) + Game.World.Rooms[(RoomId)room].Original.Secrets.Count(s => s.Kind == RoomSecretKind.SmallKey) > 1)
                _two[room] = lying;
            foreach (var p in list.Where(p => p.Type is TorchKey or HeartPiece))
            {
                int x = map.RoomX(room) + (p.B1 << 4 & 0x1ff), y = map.RoomY(room) + (p.B0 << 4 & 0x1ff);
                bool second = p.Type == TorchKey && _two.ContainsKey(room) && lying.IndexOf((TorchKey, x, y)) > 0;
                _things.Add((room, p.Type, x, y, p.B0 >> 7, second ? Second : FlagOf(p.Type, x)));
            }
        }
    }

    // Which of its room's keys it is, from 0. loaded: the room the game has loaded.
    private int NumberOf(Sprite key, int loaded)
    {
        int home = _enemies.HomeOf(key.Slot);
        if (home < 0)
            home = loaded;
        if (!_two.TryGetValue(home, out var lying))
            return 0;
        if (_numbers.TryGetValue(key.Slot, out var known) && known.Room == home)
            return known.Number;
        var others = _numbers.Where(p => p.Key != key.Slot && p.Value.Room == home).Select(p => p.Value.Number).ToList();
        int x = key.X - _x, y = key.Y - _y, type = (int)key.GameType;
        int number = lying.FindIndex(p => p.Type == type && Math.Abs(p.X - x) < Near && Math.Abs(p.Y - y) < Near);
        if (number < 0 || others.Contains(number))
        {
            int taken = Flags(home, loaded);
            number = Math.Min(lying.Count, 1);
            // (None left: the game takes it away for being taken.)
            if (number == 0 && ((taken & First) != 0 || others.Contains(0)) && (taken & Second) == 0 && !others.Contains(1))
                number = 1;
        }
        number = Math.Min(number, 1);
        _numbers[key.Slot] = (home, number);
        return number;
    }

    // A room can have two pieces of heart, one a side.
    private static int FlagOf(int type, int x) => type == HeartPiece && (x & 0x100) != 0 ? Second : First;

    // What is taken from a room.
    private int Flags(int room, int loaded)
    {
        var m = Game.Memory;
        if (room == loaded)
            return m.dung_savegame_state_bits;
        int copy = _map.Copy(room);
        return (m.Get_save_dung_info(copy) | m.Get_save_dung_info(room)) << Kept | (_blocks.Part(_map, room) is { } part ? BitConverter.ToUInt16(part, StateBits) : 0);
    }

    // It is in what is kept of the room, and in how the game has it at hand, which it goes back to: there or in Link's.
    private void Take(int room, int flags)
    {
        var m = Game.Memory;
        int copy = _map.Copy(room);
        m.Set_save_dung_info(copy, (ushort)(m.Get_save_dung_info(copy) | flags >> Kept));
        if (m.dungeon_room_index == copy)
            m.dung_savegame_state_bits |= (ushort)flags;
        else if (_blocks.Part(_map, room) is { } part)
            part[StateBits + 1] |= (byte)(flags >> 8);
    }

    public override void Update(Actor actor)
    {
        var m = Game.Memory;
        int home = _map == null ? -1 : _enemies.HomeOf(((Sprite)actor).Slot);
        if (_map != null && _two.Count > 0 && (int)((Sprite)actor).GameType != HeartPiece)
            m.sprite_die_action[((Sprite)actor).Slot] = (byte)NumberOf((Sprite)actor, _map.Original(m.dungeon_room_index));
        if (home < 0 || home == _map.Original(m.dungeon_room_index))
        {
            actor.RunOriginal();
            return;
        }
        const int Taken = First | Second;
        int copy = _map.Copy(home), kept = Flags(home, -1) & Taken;
        var was = (m.dungeon_room_index, m.dungeon_room_index2, m.dung_savegame_state_bits);
        m.dungeon_room_index = m.dungeon_room_index2 = (ushort)copy;
        m.dung_savegame_state_bits = (ushort)(was.dung_savegame_state_bits & ~Taken | kept);
        int now;
        try
        {
            actor.RunOriginal();
        }
        finally
        {
            now = m.dung_savegame_state_bits & Taken;
            (m.dungeon_room_index, m.dungeon_room_index2, m.dung_savegame_state_bits) = was;
        }
        if (now != kept)
            Take(home, now);
    }

    // One key that is not in a chest, and nothing else that the second flag is for.
    private bool HasOne(int room)
    {
        if (_one.TryGetValue(room, out bool known))
            return known;
        var d = Game.World.Rooms[(RoomId)room].Original;
        return _one[room] = d.Chests.Count < SixChests
            && d.Sprites.Count(s => s.Type is SmallKey or TorchKey) + d.Secrets.Count(s => s.Kind == RoomSecretKind.SmallKey) == 1;
    }
}
