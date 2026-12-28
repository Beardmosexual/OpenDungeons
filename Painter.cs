using Triforge.Api;

namespace OpenInteriors;

/// <summary>Changes tiles of the room the game has loaded, and has them sent to the screen with what the game itself sends.</summary>
public sealed class Painter
{
    /// <summary>Tiles in a level of a room, and the tile with nothing on it.</summary>
    public const int Level = 4096;
    public const ushort Nothing = 0x1ec;

    private const int Side = 64, Half = 32, Head = 2, End = 0xffff;
    // Words the game's list has room for, its end included. Past them, from 0x1980 on, is the list of the room's doors.
    private const int ListWords = (0x1800 - 0x1002) / 2;
    private readonly HashSet<int> _tiles = new();
    private readonly List<(int At, ushort[] Words)> _pictures = new();
    // What was sent on the last frame: where it is in the game's list, its first words, and what to send again if they are not there.
    private (int Offset, ushort[] Start, int[] Tiles, List<(int, ushort[])> Pictures)? _sent;
    private int _room = -1;

    public void Clear()
    {
        _tiles.Clear();
        _pictures.Clear();
        _sent = null;
        _room = -1;
    }

    public static ushort Get(int at) => at < Level ? Game.Memory.Get_dung_bg2(at) : Game.Memory.Get_dung_bg1(at - Level);

    /// <summary>What a tile does, as the game works it out for a room.</summary>
    public static byte Behavior(ushort word)
    {
        byte kind = Game.Memory.Get_attributes_for_tile(word & 0x3ff);
        return kind is >= 0x10 and < 0x1c ? (byte)(kind | word >> 14) : kind;
    }

    /// <summary>A new tile: its place counts through the upper level, then the lower one.</summary>
    public void Set(int at, ushort word)
    {
        if (at < Level) Game.Memory.Set_dung_bg2(at, word); else Game.Memory.Set_dung_bg1(at - Level, word);
        _tiles.Add(at);
    }

    /// <summary>Pictures of sprites, from a word of the screen's memory on.</summary>
    public void Picture(int at, ushort[] words) => _pictures.Add((at, words));

    /// <summary>Before a game frame, last of all.</summary>
    public void Send()
    {
        var m = Game.Memory;
        // (A room that becomes the current one is sent whole by the game.)
        if (_room != m.dungeon_room_index)
        {
            _tiles.Clear();
            _room = m.dungeon_room_index;
        }
        if (_tiles.Count == 0 && _pictures.Count == 0 || m.nmi_load_bg_from_vram > 1)
            return;
        // (What the game has put in it already stays.)
        int offset = m.vram_upload_offset / 2, most = ListWords - 1 - offset;
        var list = new List<ushort>();
        var pictures = new List<(int, ushort[])>();
        while (_pictures.Count > 0 && list.Count + _pictures[0].Words.Length + Head <= most)
        {
            Add(list, _pictures[0].At, _pictures[0].Words);
            pictures.Add(_pictures[0]);
            _pictures.RemoveAt(0);
        }
        var sent = new List<int>();
        var tiles = _tiles.Order().ToList();
        for (int i = 0; i < tiles.Count && list.Count + Half + Head <= most;)
        {
            int n = 1;
            while (i + n < tiles.Count && tiles[i + n] == tiles[i] + n && (tiles[i] + n) % Half != 0)
                n++;
            int at = tiles[i];
            // Four screens of 32 by 32 to a level.
            Add(list, at / Level * 0x1000 + (at % Level / Side / Half * 2 + at % Side / Half) * 0x400 + at % Level / Side % Half * Half + at % Half,
                Enumerable.Range(at, n).Select(Get).ToArray());
            sent.AddRange(tiles.Skip(i).Take(n));
            i += n;
        }
        if (list.Count == 0)
            return;
        _tiles.ExceptWith(sent);
        for (int i = 0; i < list.Count; i++)
            m.Set_vram_upload_data(offset + i, list[i]);
        m.Set_vram_upload_data(offset + list.Count, End);
        m.vram_upload_offset += (ushort)(list.Count * 2);
        m.nmi_load_bg_from_vram = 1;
        _sent = (offset, list.Take(4).ToArray(), sent.ToArray(), pictures);
    }

    private static void Add(List<ushort> list, int at, ushort[] words)
    {
        static ushort Turned(int v) => (ushort)(v << 8 | v >> 8 & 0xff);
        list.Add(Turned(at));
        list.Add(Turned(words.Length * 2 - 1));
        list.AddRange(words);
    }

    /// <summary>After it: what the game wrote its own list over is sent again.</summary>
    public void Check()
    {
        if (_sent is not { } s)
            return;
        _sent = null;
        if (Enumerable.Range(0, s.Start.Length).All(i => Game.Memory.Get_vram_upload_data(s.Offset + i) == s.Start[i]))
            return;
        if (_room == Game.Memory.dungeon_room_index)
            _tiles.UnionWith(s.Tiles);
        _pictures.InsertRange(0, s.Pictures);
    }
}
