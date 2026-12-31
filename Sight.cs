using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// A room of the game as it is now, for one who is not in it: drawn by the game from the player's own copy with the chests, doors
/// and blocks as they are kept, and with the tops of its walls dark (<see cref="Tops"/>).
/// </summary>
public sealed class Sight
{
    public const int Side = 512;
    private const int Tiles = 64, Tile = 8, Pattern = 8, Progressed = 0xfff0, Chests = 0xff0, Doors = 0xf000, Beside = 0xf00;
    // The game's drawings of a block to push, a torch and a lit one, and the tiles the colored blocks go up and down by.
    private const int Block = 0xe52, Torch = 0xec2, LitTorch = 0xeca, FirstPeg = 0x1d0, LastPeg = 0x1d7, UpDown = 4;
    internal const string TileData = "kPredefinedTileData";

    private readonly Options _options;
    public Sight(Options options) => _options = options;

    /// <summary>What is kept of a room, whichever of its numbers it is kept by.</summary>
    public static int Kept(int room, int copy) => (Game.Memory.Get_save_dung_info(room) | Game.Memory.Get_save_dung_info(copy)) & Progressed;

    public static bool HasPegs(int room) => Game.World.Rooms[(RoomId)room].Original.Objects.SelectMany(l => l).Any(o => o.StretchableId.ToString().Contains("PegBlock"));

    private static int PatternAt(RoomDefinition d) => (d.Floor2 << 4 >> 1) * 2;

    /// <summary>The tiles of the pattern under a room.</summary>
    public static HashSet<ushort> PatternOf(int room) => PatternOf(Game.World.Rooms[(RoomId)room].Original, Game.Data.Assets.Get(TileData));

    private static HashSet<ushort> PatternOf(RoomDefinition d, byte[] data)
    {
        return Enumerable.Range(0, Pattern).Select(i => BitConverter.ToUInt16(data, PatternAt(d) + i * 2)).ToHashSet();
    }

    /// <summary>Its picture, a room a side. <paramref name="kept"/>: see <see cref="Kept"/>; <paramref name="turned"/>: the crystal
    /// switches are; <paramref name="floor"/>: tiles that are floor for sure, if known; the tops of its walls
    /// are dark if the player chose so.</summary>
    public uint[] Of(int room, int kept, bool turned, bool[] floor)
    {
        var d = Game.World.Rooms[(RoomId)room].Original;
        MadeOfPattern(room, d);   // (while the pattern is the game's own)
        var assets = Game.Data.Assets;
        var before = assets.Get(TileData);
        var data = Turned(before, turned);
        try
        {
            return AsKept(room, d, kept, () => Draw(room, d, data, floor, _options.DarkTops, _options.Darkness / 100f, null, With, () => RoomTiles.Drawn(d)));
            uint[] With(Func<int, ushort> pattern, int width, int height)
            {
                assets.Replace(TileData, Patterned(data, d, pattern));
                var picture = Game.Graphics.RoomPicture((RoomId)room, 0, 0, width, height).GetPixels();
                assets.Replace(TileData, data);
                return picture;
            }
        }
        finally
        {
            assets.Replace(TileData, before);
        }
    }

    // The game's tiles with the colored blocks up that are down, and the other way round.
    internal static byte[] Turned(byte[] tiles, bool turned)
    {
        var data = (byte[])tiles.Clone();
        if (turned)
            for (int i = 0; i + 1 < data.Length; i += 2)
                if ((BitConverter.ToUInt16(data, i) & 0x3ff) is >= FirstPeg and <= LastPeg)
                    data[i] ^= UpDown;
        return data;
    }

    // The same with another pattern under the room; null for its own.
    internal static byte[] Patterned(byte[] data, RoomDefinition d, Func<int, ushort> pattern)
    {
        if (pattern == null)
            return data;
        var changed = (byte[])data.Clone();
        for (int i = 0; i < Pattern; i++)
            BitConverter.GetBytes(pattern(i)).CopyTo(changed, PatternAt(d) + i * 2);
        return changed;
    }

    /// <summary>What a drawing of a room gives with the room as it is kept (see <see cref="Kept"/>), not as the one Link is in.</summary>
    internal static T AsKept<T>(int room, RoomDefinition d, int kept, Func<T> draw)
    {
        var m = Game.Memory;
        var was = (m.dungeon_room_index, m.dung_savegame_state_bits, m.dung_door_opened, m.dung_door_opened_incl_adjacent, m.dung_cur_door_idx,
            m.dung_num_chests_x2, m.dung_num_bigkey_locks_x2, m.dung_misc_objs_index, m.dung_num_star_shaped_switches, m.dung_exit_door_count);
        var tags = (m.Get_dung_hdr_tag(0), m.Get_dung_hdr_tag(1));
        try
        {
            m.dungeon_room_index = (ushort)room;
            m.dung_savegame_state_bits = (ushort)((kept & Chests) << 4);
            m.dung_door_opened = (ushort)(kept & Doors);
            m.dung_door_opened_incl_adjacent = (ushort)(kept & Doors | Beside);
            m.dung_cur_door_idx = m.dung_num_chests_x2 = m.dung_num_bigkey_locks_x2 = m.dung_misc_objs_index = m.dung_num_star_shaped_switches = m.dung_exit_door_count = 0;
            m.Set_dung_hdr_tag(0, (byte)d.Tag1);
            m.Set_dung_hdr_tag(1, (byte)d.Tag2);
            return draw();
        }
        finally
        {
            (m.dungeon_room_index, m.dung_savegame_state_bits, m.dung_door_opened, m.dung_door_opened_incl_adjacent, m.dung_cur_door_idx,
                m.dung_num_chests_x2, m.dung_num_bigkey_locks_x2, m.dung_misc_objs_index, m.dung_num_star_shaped_switches, m.dung_exit_door_count) = was;
            m.Set_dung_hdr_tag(0, tags.Item1);
            m.Set_dung_hdr_tag(1, tags.Item2);
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, Dictionary<int, uint[]>> s_made = new();

    internal static Dictionary<int, uint[]> MadeOfPattern(int room, RoomDefinition d) =>
        s_made.TryGetValue(room, out var known) ? known : s_made[room] = RoomTiles.Made(d, PatternOf(room));

    /// <summary>Whether a room's upper level is put over its lower one (see <see cref="RoomTiles.PutUpperOver"/>).</summary>
    internal static bool IsUpperOver(RoomDefinition d) =>
        d.Background is RoomBackground.Normal or RoomBackground.Parallax or RoomBackground.Off && d.Effect != RoomEffect.MovingFloor;

    private static bool HasNoPattern(int room, RoomDefinition d) =>
        d.Background is RoomBackground.Normal or RoomBackground.Parallax or RoomBackground.Off || Tops.IsTowerRoom(room);

    // Two drawings of the game's as a pattern. (A drawing goes down, then right; a pattern right, then down.)
    private static Func<int, ushort> PairOf(byte[] data, int a, int b) => i => BitConverter.ToUInt16(data, ((i % 4 < 2 ? a : b) >> 1) * 2 + (i % 2 * 2 + i / 4) * 2);

    private static readonly int[] CapColors = { 0x0800, 0x2800 };
    private static Func<int, ushort> CapsOf(int colors) => i => (ushort)(colors | (i & 3) << 14 | ((i & 4) == 0 ? Tops.Cap : Tops.SideCap));

    /// <summary>The game's tiles with each pattern that <see cref="Draw"/> wants the room drawn with.</summary>
    internal static List<byte[]> Asks(RoomDefinition d, int room, byte[] data, bool tops)
    {
        var asks = new List<Func<int, ushort>>();
        bool alone = HasNoPattern(room, d);
        if (alone)
            asks.Add(_ => Painter.Nothing);
        if (!alone || d.Background == RoomBackground.Normal || IsUpperOver(d))
            asks.Add(null);
        if (d.Blocks.Count + d.Torches.Count > 0)
            asks.Add(PairOf(data, Block, Torch));
        if (d.Torches.Any(t => t.IsLit))
            asks.Add(PairOf(data, LitTorch, LitTorch));
        if (tops)
            asks.AddRange(CapColors.Select(CapsOf));
        return asks.ConvertAll(a => Patterned(data, d, a));
    }

    // The game's own picture has its lower level over the upper one: it is put under it here, and a pattern that is a pit is left out.
    // (Nothing in here is to ask the game for anything but through <paramref name="draw"/> and <paramref name="levels"/>: see Sketch: it has it
    // done beside the game.)
    internal static uint[] Draw(int room, RoomDefinition d, byte[] data, bool[] floor, bool tops, float darkness, Dictionary<int, uint> other,
        Func<Func<int, ushort>, int, int, uint[]> draw, Func<RoomWords> levels)
    {
        uint[] With(Func<int, ushort> pattern, int width = Tiles, int height = Tiles) => draw(pattern, width, height);

        uint[] picture;
        // (Ganon's tower's highest room has nothing but black on its lower level.)
        if (HasNoPattern(room, d))
        {
            picture = With(_ => Painter.Nothing);
            if (d.Background == RoomBackground.Normal)
            {
                var whole = With(null);
                for (int i = 0; i < Tiles * Tiles; i++)
                    if (Same(picture, i, null, 0))
                        for (int y = 0; y < Tile; y++)
                            Array.Copy(whole, First(i) + y * Side, picture, First(i) + y * Side, Tile);
            }
            else
                // (Some have a floor made of the same tiles as the pattern, which is black now.)
                foreach (var (i, tile) in MadeOfPattern(room, d))
                    if (Same(picture, i, null, 0))
                        for (int y = 0; y < Tile; y++)
                            Array.Copy(tile, y * Tile, picture, First(i) + y * Side, Tile);
        }
        else
            picture = With(null);

        if (IsUpperOver(d))
            RoomTiles.PutUpperOver(picture, d, levels, PatternOf(d, data));

        if (other != null)
            foreach (var (i, color) in other)
                picture[i] = picture[i] & 0xff000000 | color & 0xffffff;

        // Blocks and torches are not among its objects. Theirs are drawn as its pattern is, two by two: a block at the left, a torch by it.
        if (d.Blocks.Count + d.Torches.Count > 0)
        {
            const int Wide = 32;
            void Put(IEnumerable<(int X, int Y)> places, uint[] from, int left)
            {
                foreach (var (x, y) in places)
                    for (int j = 0; j < Tile * 2; j++)
                        for (int i = 0; i < Tile * 2; i++)
                            if ((x * Tile + i) < Side && y % Tiles * Tile + j < Side)
                                picture[(y % Tiles * Tile + j) * Side + x * Tile + i] = from[j * Wide + left + i];
            }
            uint[] Pair(int a, int b) => With(PairOf(data, a, b), 4, 2);
            var some = Pair(Block, Torch);
            Put(d.Blocks.Select(b => (b.X, b.Y)), some, 0);
            Put(d.Torches.Where(t => !t.IsLit).Select(t => (t.X, t.Y)), some, Tile * 2);
            if (d.Torches.Any(t => t.IsLit))
                Put(d.Torches.Where(t => t.IsLit).Select(t => (t.X, t.Y)), Pair(LitTorch, LitTorch), 0);
        }
        if (tops)
            Darken(picture, floor, Caps, Tops.HasLine(d), darkness);
        if (tops && Tops.IsTowerRoom(room))
        {
            for (int y = Side / 2; y < Side; y++)
                for (int x = 0; x < Side / 2; x++)
                    if (Tops.OnTower(x, y) is > 0 and var dark)
                    {
                        ref uint c = ref picture[y * Side + x];
                        float left = 1 - dark * darkness;
                        c = 0xff000000 | (uint)((c & 0xff) * left) | (uint)((c >> 8 & 0xff) * left) << 8 | (uint)((c >> 16 & 0xff) * left) << 16;
                    }
            foreach (var (p, light) in Tops.Round(0))
                for (int y = p.Y; y < p.Y + p.H; y++)
                    for (int x = Math.Max(0, p.X); x < p.X + p.W; x++)
                        picture[y * Side + x] = 0xff000000 | (uint)(Tops.Red * light) | (uint)(Tops.Green * light) << 8 | (uint)(Tops.Blue * light) << 16;
        }
        return picture;

        // A pillar's top as this room has it, in every way round. (In one of two sets of colors.)
        IEnumerable<(uint[] Tiles, int First, int Dx, int Dy)> Caps()
        {
            foreach (int colors in CapColors)
            {
                var word = CapsOf(colors);
                var tiles = With(word, 4, 2);
                for (int i = 0; i < Pattern; i++)
                    if (Tops.IsCap(word(i), out int dx, out int dy))
                        yield return (tiles, i / 4 * Tile * Tile * 4 + i % 4 * Tile, dx, dy);
            }
        }
    }

    private static int First(int tile) => tile / Tiles * Tile * Side + tile % Tiles * Tile;

    // Whether a tile of a picture looks like another one, or is black.
    private static bool Same(uint[] picture, int tile, uint[] other, int with)
    {
        const uint Black = 0xff000000;
        for (int y = 0; y < Tile; y++)
            for (int x = 0; x < Tile; x++)
                if (picture[First(tile) + y * Side + x] != (other == null ? Black : other[First(with) + y * Side + x]))
                    return false;
        return true;
    }

    // The tops of its walls: the tile its corners have, unless it is a floor's.
    private static void Darken(uint[] picture, bool[] floor, Func<IEnumerable<(uint[] Tiles, int First, int Dx, int Dy)>> pillars, bool line, float darkness)
    {
        const int Last = Tiles * Tiles - 1;
        var corners = new[] { 0, Tiles - 1, Last - Tiles + 1, Last };
        // (Of two that are as many, not the black one: a room can be half a pit.)
        int top = corners.MaxBy(c => corners.Count(k => Same(picture, k, picture, c)) * 2 + (Same(picture, c, null, 0) ? 0 : 1));
        var all = Enumerable.Range(0, Last + 1).Select(i => Same(picture, i, picture, top)).ToArray();
        // (A floor's tiles take turns.)
        if (Enumerable.Range(0, Last + 1).Count(i => all[i] && (i % Tiles == Tiles - 1 || i + Tiles > Last || all[i + 1] && all[i + Tiles])) * 2 < all.Count(t => t))
            return;
        if (floor != null && Enumerable.Range(0, Last + 1).Count(i => all[i] && floor[i]) * 4 > floor.Count(f => f))
            return;
        var caps = new bool[Last + 1];
        foreach (var (tiles, first, dx, dy) in pillars())
            for (int i = 0; i <= Last; i++)
                if (Tops.IsAt(all, i % Tiles + dx, i / Tiles + dy) && !all[i])
                    caps[i] |= Enumerable.Range(0, Tile).All(y => picture.AsSpan(First(i) + y * Side, Tile).SequenceEqual(tiles.AsSpan(first + y * Tile * 4, Tile)));
        for (int tile = 0; tile <= Last; tile++)
        {
            int tx = tile % Tiles, ty = tile / Tiles;
            bool near = false;
            for (int y = Math.Max(0, ty - 1); y <= Math.Min(Tiles - 1, ty + 1); y++)
                for (int x = Math.Max(0, tx - 1); x <= Math.Min(Tiles - 1, tx + 1); x++)
                    near |= all[y * Tiles + x] || caps[y * Tiles + x];
            if (!near)
                continue;
            for (int i = 0; i < Tile * Tile; i++)
            {
                int x = tx * Tile + i % Tile, y = ty * Tile + i / Tile;
                float light = 1 - Tops.Shade(Tops.Alpha(all, caps, x, y), line ? Tops.Even(all, caps, x, y) : 1, darkness);
                ref uint c = ref picture[y * Side + x];
                c = 0xff000000 | (uint)((c & 0xff) * light) | (uint)((c >> 8 & 0xff) * light) << 8 | (uint)((c >> 16 & 0xff) * light) << 16;
            }
        }
    }
}
