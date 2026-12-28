using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// In the game a block that Link has pushed is back at its place when he comes again, as the room is loaded anew. A joined room
/// stays loaded, and a block can be pushed only once: so it is put back here, once Link is in another room. One that has done its
/// work stays: a door or a chest that asks for a block pushed, a switch it stands on.
/// </summary>
public sealed class BlocksBack
{
    // Where the game keeps a room: its tiles, what they do, and for each of its things to move how it stands, its place in the
    // game's lists, its place in the room and the floor under it.
    private const int Tiles = 0x2000, Kinds = 0x12000, States = 0x500, Sources = 0x520, Places = 0x540, Floors = 0x560, FloorStep = 0x20;
    private const int Pushed = 0x641, GameBlocks = 0xf940, Slots = 16, Side = 64, Sliding = 2, Pots = 0x1000, OfMod = 0x8000;
    private const byte Block = 0x70, Rested = 0x27, FirstSwitch = 0x23, LastSwitch = 0x25;
    private const ushort Loose = 0x4000, Place = 0x3fff;
    private static readonly int[] Corners = { 0, Side, 1, Side + 1 };
    private static readonly ushort[] Picture = { 0x922, 0x932, 0x923, 0x933 };

    private readonly FieldInfo _parts, _blocks;
    private readonly MethodInfo _index;
    private readonly Action<string> _log;
    // What was at the place each block was pushed to, by the room and the place; the rooms with a block pushed.
    private readonly Dictionary<(int Room, int At), (ushort[] Words, byte[] Kinds)> _under = new();
    private readonly HashSet<int> _moved = new();

    public BlocksBack(Action<string> log)
    {
        _log = log;
        // (Not in the modding API, which has only the room Link is in. Without it blocks stay as they are.)
        var game = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetType("Triforge.ZeldaGame.RoomStore") != null);
        const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var big = game?.GetTypes().FirstOrDefault(t => t.Name == "DungBigRoom");
        (_parts, _index) = (big?.GetField("s_ram", Any), big?.GetMethod("PartIndex", Any));
        _blocks = game?.GetType("Triforge.ZeldaGame.RoomStore")?.GetField("Blocks", Any);
    }

    public void Clear()
    {
        _under.Clear();
        _moved.Clear();
    }

    /// <summary>
    /// Before a game frame with Link in control. <paramref name="room"/>: the one the game has at hand; <paramref name="inside"/>: Link is
    /// in it, if only in its half of a doorway. True: a room's tiles have changed, given with what they do now.
    /// </summary>
    public void Step(FloorMap map, int room, bool inside, Action<int, Func<int, byte>> changed)
    {
        var m = Game.Memory;
        for (int i = 0; i < Slots; i++)
        {
            int state = m.Word(States + i * 2);
            if (state == Sliding)
            {
                int to = (m.Word(Places + i * 2) & Place) >> 1;
                if (_moved.Add(room) | !_under.ContainsKey((room, to)))
                    _under[(room, to)] = (Corners.Select(c => Painter.Get(to + c)).ToArray(), Corners.Select(c => m.dung_bg2_attr_table[to + c]).ToArray());
            }
            else if (state < Pots && m.Word(Places + i * 2) is not 0 and var place && m.dung_bg2_attr_table[(place & Place) >> 1] == Rested)
                _moved.Add(room);
        }
        if (!inside || _moved.Count == 0 || _moved.Count == 1 && _moved.Contains(room))
            return;
        foreach (int left in _moved.Where(r => r != room).ToList())
        {
            _moved.Remove(left);
            if (Part(map, left) is { } part && PutBack(left, map.Rules[left], part))
                changed(left, i => Kind(part, i));
        }
    }

    /// <summary>The memory of a joined room that is not at hand; null without it.</summary>
    public byte[] Part(FloorMap map, int room) =>
        _index != null && _parts?.GetValue(null) is byte[][] parts && (int)_index.Invoke(null, new object[] { map.Copy(room) }) is var at && at >= 0 && at < parts.Length ? parts[at] : null;

    /// <summary>What a tile does, in such memory.</summary>
    public static byte Kind(byte[] part, int tile) => part[Kinds + tile];

    private bool PutBack(int room, RoomRules rules, byte[] part)
    {
        bool any = false;
        bool Asks(int tag) => (RoomTag)tag is >= RoomTag.MoveBlockToOpenNW and <= RoomTag.MoveBlockToOpen or RoomTag.MoveBlockForChest;
        bool solved = (Asks(rules.Tag1) || Asks(rules.Tag2)) && part[Pushed] != 0;
        for (int i = 0; i < Slots; i++)
        {
            int now = Word(part, Places + i * 2), here = (now & Place) >> 1;
            // (At rest where it was pushed to, it is no longer one that can be pushed.)
            if (now == 0 || Word(part, States + i * 2) >= Pots || part[Kinds + here] != Rested || solved && (now & Loose) == 0
                || First(room, part, i) is not { } first || first == now)
                continue;
            bool known = _under.Remove((room, here), out var under);
            if (known && under.Kinds.Any(k => k is >= FirstSwitch and <= LastSwitch))
                continue;
            int home = (first & Place) >> 1;
            for (int c = 0; c < Corners.Length; c++)
            {
                ushort floor = known ? under.Words[c] : Word(part, Floors + FloorStep * c + i * 2);
                Put(part, here + Corners[c], floor, known ? under.Kinds[c] : Painter.Behavior(floor));
            }
            for (int c = 0; c < Corners.Length; c++)
                Put(part, home + Corners[c], Picture[c], (byte)(Block + i));
            SetWord(part, States + i * 2, 0);
            SetWord(part, Places + i * 2, first);
            any = true;
        }
        if (any && !solved)
            part[Pushed] = 0;
        if (any)
            _log($"blocks of {room:x} back");
        return any;
    }

    // A block's own place, null when it is not this room's any more: it fell to the one below.
    private ushort? First(int room, byte[] part, int slot)
    {
        int source = Word(part, Sources + slot * 2), entry = (source & ~OfMod) >> 2;
        var (of, at) = (source & OfMod) == 0 ? (Game.Memory.Word(GameBlocks + entry * 4), Game.Memory.Word(GameBlocks + entry * 4 + 2))
            : _blocks?.GetValue(null) is List<(ushort, ushort)> list && entry < list.Count ? list[entry] : default;
        return at != 0 && (of & 0xff) == (room & 0xff) ? at : null;
    }

    private static ushort Word(byte[] part, int at) => (ushort)(part[at] | part[at + 1] << 8);
    private static void SetWord(byte[] part, int at, ushort word) => (part[at], part[at + 1]) = ((byte)word, (byte)(word >> 8));

    public static void Put(byte[] part, int tile, ushort word, byte kind)
    {
        SetWord(part, Tiles + tile * 2, word);
        part[Kinds + tile] = kind;
    }
}
