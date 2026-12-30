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
    private const string TileData = "kPredefinedTileData";

    private readonly Options _options;
    public Sight(Options options) => _options = options;

    /// <summary>What is kept of a room, whichever of its numbers it is kept by.</summary>
    public static int Kept(int room, int copy) => (Game.Memory.Get_save_dung_info(room) | Game.Memory.Get_save_dung_info(copy)) & Progressed;

    public static bool HasPegs(int room) => Game.World.Rooms[(RoomId)room].Original.Objects.SelectMany(l => l).Any(o => o.StretchableId.ToString().Contains("PegBlock"));

    private static int PatternAt(int room) => (Game.World.Rooms[(RoomId)room].Original.Floor2 << 4 >> 1) * 2;

    /// <summary>The tiles of the pattern under a room.</summary>
    public static HashSet<ushort> PatternOf(int room)
    {
        var data = Game.Data.Assets.Get(TileData);
        return Enumerable.Range(0, Pattern).Select(i => BitConverter.ToUInt16(data, PatternAt(room) + i * 2)).ToHashSet();
    }

    /// <summary>Its picture, a room a side. <paramref name="kept"/>: see <see cref="Kept"/>; <paramref name="turned"/>: the crystal
    /// switches are; <paramref name="floor"/>: tiles that are floor for sure, if known; <paramref name="tops"/>: whether the tops of its
    /// walls are dark, null for what the player chose; <paramref name="other"/>: pixels that are not as the game draws them.</summary>
    public uint[] Of(int room, int kept, bool turned, bool[] floor, bool? tops = null, Dictionary<int, uint> other = null)
    {
        var d = Game.World.Rooms[(RoomId)room].Original;
        MadeOfPattern(room, d);   // (while the pattern is the game's own)
        var assets = Game.Data.Assets;
        var before = assets.Get(TileData);
        var data = (byte[])before.Clone();
        if (turned)
            for (int i = 0; i + 1 < data.Length; i += 2)
                if ((BitConverter.ToUInt16(data, i) & 0x3ff) is >= FirstPeg and <= LastPeg)
                    data[i] ^= UpDown;
        try
        {
            return AsKept(room, d, kept, () => Draw(room, d, data, floor, tops ?? _options.DarkTops, other));
        }
        finally
        {
            assets.Replace(TileData, before);
        }
    }

    /// <summary>What a drawing of a room gives with the room as it is kept (see <see cref="Kept"/>), not as the one Link is in.</summary>
    internal static uint[] AsKept(int room, RoomDefinition d, int kept, Func<uint[]> draw)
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

    private static readonly Dictionary<int, Dictionary<int, uint[]>> s_made = new();

    private static Dictionary<int, uint[]> MadeOfPattern(int room, RoomDefinition d) =>
        s_made.TryGetValue(room, out var known) ? known : s_made[room] = MapArt.Made(d, PatternOf(room));

    /// <summary>Whether a room's upper level is put over its lower one (see <see cref="MapArt.PutUpperOver"/>).</summary>
    internal static bool IsUpperOver(RoomDefinition d) =>
        d.Background is RoomBackground.Normal or RoomBackground.Parallax or RoomBackground.Off && d.Effect != RoomEffect.MovingFloor;

    // The game's own picture has its lower level over the upper one: it is put under it here, and a pattern that is a pit is left out.
    private uint[] Draw(int room, RoomDefinition d, byte[] data, bool[] floor, bool tops, Dictionary<int, uint> other)
    {
        uint[] With(Func<int, ushort> pattern, int width = Tiles, int height = Tiles)
        {
            var changed = data;
            if (pattern != null)
            {
                changed = (byte[])data.Clone();
                for (int i = 0; i < Pattern; i++)
                    BitConverter.GetBytes(pattern(i)).CopyTo(changed, PatternAt(room) + i * 2);
            }
            Game.Data.Assets.Replace(TileData, changed);
            return Game.Graphics.RoomPicture((RoomId)room, 0, 0, width, height).GetPixels();
        }
        ushort At(int drawing, int i) => BitConverter.ToUInt16(data, (drawing >> 1) * 2 + i * 2);

        uint[] picture;
        // (Ganon's tower's highest room has nothing but black on its lower level.)
        if (d.Background is RoomBackground.Normal or RoomBackground.Parallax or RoomBackground.Off || Tops.IsTowerRoom(room))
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
        {
            Game.Data.Assets.Replace(TileData, data);
            MapArt.PutUpperOver(picture, d, PatternOf(room));
        }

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
            // (A drawing goes down, then right; a pattern right, then down.)
            uint[] Pair(int a, int b) => With(i => At(i % 4 < 2 ? a : b, i % 2 * 2 + i / 4), 4, 2);
            var some = Pair(Block, Torch);
            Put(d.Blocks.Select(b => (b.X, b.Y)), some, 0);
            Put(d.Torches.Where(t => !t.IsLit).Select(t => (t.X, t.Y)), some, Tile * 2);
            if (d.Torches.Any(t => t.IsLit))
                Put(d.Torches.Where(t => t.IsLit).Select(t => (t.X, t.Y)), Pair(LitTorch, LitTorch), 0);
        }
        if (tops)
            Darken(picture, floor, Caps, Tops.HasLine(room));
        if (tops && Tops.IsTowerRoom(room))
        {
            for (int y = Side / 2; y < Side; y++)
                for (int x = 0; x < Side / 2; x++)
                    if (Tops.OnTower(x, y) is > 0 and var dark)
                    {
                        ref uint c = ref picture[y * Side + x];
                        float left = 1 - dark * _options.Darkness / 100f;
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
            foreach (int colors in new[] { 0x0800, 0x2800 })
            {
                ushort Word(int i) => (ushort)(colors | (i & 3) << 14 | ((i & 4) == 0 ? Tops.Cap : Tops.SideCap));
                var tiles = With(i => Word(i), 4, 2);
                for (int i = 0; i < Pattern; i++)
                    if (Tops.IsCap(Word(i), out int dx, out int dy))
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
    private void Darken(uint[] picture, bool[] floor, Func<IEnumerable<(uint[] Tiles, int First, int Dx, int Dy)>> pillars, bool line)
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
                float light = 1 - Tops.Shade(Tops.Alpha(all, caps, x, y), line ? Tops.Even(all, caps, x, y) : 1, _options.Darkness / 100f);
                ref uint c = ref picture[y * Side + x];
                c = 0xff000000 | (uint)((c & 0xff) * light) | (uint)((c >> 8 & 0xff) * light) << 8 | (uint)((c >> 16 & 0xff) * light) << 16;
            }
        }
    }
}
