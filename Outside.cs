using Triforge.Api;

namespace OpenInteriors;

/// <summary>Off the joined floors, outdoors and in the rooms left as the game has them: Link's lamp and the walls' tops there too.</summary>
public sealed class Outside
{
    private const int Play = 7, Overworld = 9, Special = 0x0b, Interface = 0x0e, ViewCloses = 0x0f, ViewOpens = 0x10;
    private const int Side = 64, Layer = Side * Side, Tile = 8, Rest = 8;

    private readonly Shade _shade;
    private readonly Tops _tops;
    private readonly InHand _hand;
    private readonly Sparks _sparks;
    private readonly Options _options;
    private readonly Func<int, int> _original;
    private readonly Loaded _loaded;

    // What is in the way: a room's two levels, or the tiles around Link outdoors, from its top left tile in the world.
    private readonly byte[] _kinds = new byte[Layer * 2];
    private bool _indoors;
    // Outdoors, the tiles drawn over Link: a roof, a treetop, an arch.
    private readonly bool[] _covers = new bool[Layer];
    private byte[] _squares;
    private int _left, _top, _changes, _frame, _room = -1, _before = -1;

    /// <summary><paramref name="original"/>: the game's room a number stands for.</summary>
    public Outside(Shade shade, Tops tops, InHand hand, Sparks sparks, Options options, Func<int, int> original, Loaded loaded) =>
        (_shade, _tops, _hand, _sparks, _options, _original, _loaded) = (shade, tops, hand, sparks, options, original, loaded);

    /// <summary>After a game frame, when Link is on no joined floor.</summary>
    public void After()
    {
        var m = Game.Memory;
        int module = m.main_module_index;
        bool inside = m.player_is_indoors != 0, shown = module is Play or Overworld or Special or Interface || inside && module is ViewCloses or ViewOpens;
        if (!shown || !Game.Graphics.IsHudShown)
        {
            _shade.Clear();
            _room = _before = -1;
            return;
        }
        _frame++;
        bool still = module == Interface || m.submodule_index == 0 && module is Play or Overworld or Special;
        var sparks = _sparks.Seen(0, 0, (_, _) => true);
        if (module != Interface)
            See(inside, still, sparks.Length > 0);
        // The dark rooms the game lights itself, by the lamp and by the torches.
        bool dark = inside && m.hdr_dungeon_dark_with_lantern != 0;
        int torches = dark ? Enumerable.Range(0, 16).Count(i => (m.Get_dung_object_tilemap_pos(i) & 0x8000) != 0) : 0;
        var lamp = _hand.At(0, 0);
        if (!still)
            lamp = lamp with { Flicker = 0 };
        bool lit = lamp.Flicker > 0 && (dark || lamp.InHand > 0);
        bool Near(float x, float y, float atX, float atY, int length) => Math.Abs(x - atX) < length + 24 && Math.Abs(y - atY) < length + 24;
        var bodies = lit || sparks.Length > 0
            ? Bodies.Seen(0, 0, s => s.NotAnEnemy && s.PlacementIndex < 0 && s.Kind == ActorKind.Enemy, (x, y) => lit && Near(x, y, lamp.X, lamp.Y, Light.LampLength) || sparks.Any(s => Near(x, y, s.X, s.Y, s.Reach)))
            : Array.Empty<Body>();
        _shade.Beside = Left(inside && !still && module == Play);
        _shade.DrawPlain(_tops, inside ? (_room, (_room & 15) * Side * Tile, (_room >> 4) * Side * Tile) : null, Rooms(_options.DarkTops && inside && !dark), dark ? Light.Dusk(torches) : 0,
                         At, _changes, _pegs, bodies, lamp, sparks, inside ? null : Over, dark ? Torches(m) : Array.Empty<(int, int)>());
    }

    // The flames of the room that always burn, and the torches lit now: their middles.
    private (int X, int Y)[] Torches(GameMemory m)
    {
        const int Middle = 8;
        if (_room < 0)
            return Array.Empty<(int, int)>();
        if (_burning.Room != _room)
            _burning = (_room, FloorMap.FiresOf(Game.World.Rooms[(RoomId)_room].Definition));
        return _burning.Fires.Concat(Enumerable.Range(0, 16).Select(i => (int)m.Get_dung_object_tilemap_pos(i)).Where(t => (t & 0x8000) != 0).Select(t => ((t >> 1) % Side, (t >> 1 & Layer - 1) / Side)))
            .Select(t => ((_room & 15) * Side * Tile + t.Item1 * Tile + Middle, (_room >> 4) * Side * Tile + t.Item2 * Tile + Middle)).ToArray();
    }

    private (int Room, (int X, int Y)[] Fires) _burning = (-1, Array.Empty<(int, int)>());

    /// <summary>The room he was in last, off the joined floors.</summary>
    public List<(int, int, int)> Last() => _lastTops ? Rooms(true) : new();

    /// <summary>He is on a joined floor, in a room of it.</summary>
    public void Pass(int room) => (_room, _before) = (room, -1);

    /// <summary>The floor he has just left.</summary>
    public Func<(int Room, List<Quarter> Quarters)> Beside { get; set; } = () => (-1, new());

    // What the view still sees of that floor while it slides off, but for where the room is that comes in.
    private List<Quarter> Left(bool sliding)
    {
        var (room, quarters) = Beside();
        if (!sliding || room < 0 || room != _before && room != _room)
            return new();
        var (left, top) = Place(room);
        int inLeft = (_room & 15) * Side * Tile, inTop = (_room >> 4) * Side * Tile;
        return quarters.Select(q => q with { X = q.X + left, Y = q.Y + top })
            .Where(q => q.X < inLeft || q.Y < inTop || q.X >= inLeft + Side * Tile || q.Y >= inTop + Side * Tile).ToList();
    }

    private bool _lastTops;

    // The room he is in, and the one he comes from while the view goes from one to the other.
    private List<(int, int, int)> Rooms(bool tops)
    {
        var rooms = new List<(int, int, int)>();
        _lastTops = tops;
        if (!tops)
            return rooms;
        foreach (int room in new[] { _room, _before })
            if (room >= 0)
                rooms.Add((room, Place(room).X, Place(room).Y));
        return rooms;
    }

    // Where a room's top left is seen. The one he comes from is beside the one he comes into, also where their numbers are not
    // side by side: some doors lead to a room of another row (behind the throne room).
    private (int X, int Y) Place(int room) => room == _before && _beforeAt is var (x, y) ? (x, y) : ((room & 15) * Side * Tile, (room >> 4) * Side * Tile);

    private (int X, int Y)? _beforeAt;

    // As the view starts to go over, Link stands in the room he leaves, in the place the game gives it.
    private static (int, int)? BesideOf(int room)
    {
        const int Full = Side * Tile;
        int x = Game.Link.X + 8 & ~(Full - 1), y = Game.Link.Y + 12 & ~(Full - 1);
        return Math.Abs(x / Full - (room & 15)) + Math.Abs(y / Full - (room >> 4)) == 1 ? (x, y) : null;
    }

    private void See(bool inside, bool still, bool sparks)
    {
        var m = Game.Memory;
        if (inside)
        {
            int room = _original(_loaded.Room);
            if (_loaded.Waits)
                return;
            if (room != _room)
                (_before, _room, _beforeAt) = (_room, room, BesideOf(room));
            else if (still)
                _before = -1;
            else if (_frame % 2 != 0)
                return;
            if (still && _indoors && _frame % Rest != 0 && _tops.Knows(room) && _left == (room & 15) * Side && _top == (room >> 4) * Side)
                return;
            _tops.Look(room);
            (_indoors, _left, _top) = (true, (room & 15) * Side, (room >> 4) * Side);
            Sort(i => m.dung_bg2_attr_table[i], 2);
            return;
        }
        (_room, _before) = (-1, -1);
        int left = (Game.Link.X >> 3) - Side / 2 & ~3, top = (Game.Link.Y >> 3) - Side / 2 & ~3;
        if (!still || !sparks && _hand.At(0, 0) is not { InHand: > 0 } || !_indoors && left == _left && top == _top && _frame % Rest != 0)
            return;
        (_indoors, _left, _top) = (false, left, top);
        var tiles = Game.World.Tiles;
        for (int i = 0; i < Layer; i++)
            _covers[i] = DrawnOver((left + i % Side) * Tile, (top + i / Side) * Tile);
        Sort(i => (byte)(tiles.BehaviorAt((left + i % Side) * Tile, (top + i / Side) * Tile) ?? 0), 1);
    }

    // The tile outdoors at a place in the world is drawn over the sprites.
    private bool DrawnOver(int x, int y)
    {
        const int Priority = 0x2000;
        _squares ??= Game.Data.Assets.Get("kMap16ToMap8");
        int at = (Game.World.Overworld.TileAt(x, y) * 4 + (y >> 3 & 1) * 2 + (x >> 3 & 1)) * 2;
        return at >= 0 && at + 1 < _squares.Length && (BitConverter.ToUInt16(_squares, at) & Priority) != 0;
    }

    /// <summary>What is drawn over Link outdoors: 0 nothing, 1 something, 2 something he can walk under.</summary>
    private int Over(int x, int y)
    {
        int tx = (x >> 3) - _left, ty = (y >> 3) - _top;
        return _indoors || tx < 0 || ty < 0 || tx >= Side || ty >= Side || !_covers[ty * Side + tx] || IsBare(x, y) ? 0 : IsUnder(tx, ty)
            || IsUnder(tx, ty - 1) || IsUnder(tx, ty + 1) || IsUnder(tx - 1, ty) || IsUnder(tx + 1, ty) ? 2 : 1;
    }

    // (Light that went under a treetop does not come out on it a tile further in.)
    private bool IsUnder(int tx, int ty) => tx >= 0 && ty >= 0 && tx < Side && ty < Side && _covers[ty * Side + tx] && _kinds[ty * Side + tx] == Solids.Under;

    private void Sort(Func<int, byte> tiles, int levels)
    {
        var now = new byte[Layer * levels];
        for (int i = 0; i < now.Length; i++)
            now[i] = tiles(i);
        var tiled = now.ToArray();
        for (int level = 0; level < levels; level++)
            Solids.Sort(now.AsSpan(level * Layer, Layer), Side);
        if (levels == 2)
        {
            Solids.SortLevels(tiled, now, Side);
            Solids.FindPits(tiled, now, i => Painter.Get(i));
            Solids.FindRaised(now, Side, i => Painter.Get(i));
        }
        for (int i = 0; !_indoors && i < Layer; i++)
            if (_covers[i] && now[i] == Solids.Free)
                now[i] = Solids.Under;
        if (now.AsSpan().SequenceEqual(_kinds.AsSpan(0, now.Length)) && _changes != 0 && _at == (_left, _top))
            return;
        now.CopyTo(_kinds, 0);
        if (!_indoors)
            Bare();
        _pegs = levels == 2 && Solids.HasPegs(now);
        _at = (_left, _top);
        _changes++;
    }

    // Outdoors, the pixels of what is in the way that show the ground: a treetop is round, its tiles are not.
    private const int Across = Side * Tile;
    private readonly bool[] _bare = new bool[Across * Across];
    private readonly Stack<int> _reached = new();
    private byte[] _heads;

    // From the open ground on, as far as nothing is drawn. (A hole in the middle of something is part of it.)
    private void Bare()
    {
        Array.Clear(_bare);
        _heads ??= Game.Data.Tables.Get<byte>("kOverworldAreaHeads").ToArray();
        bool IsFree(int x, int y) => _kinds[(y >> 3) * Side + (x >> 3)] == Solids.Free;
        void Reach(int x, int y)
        {
            if (x < 0 || y < 0 || x >= Across || y >= Across || _bare[y * Across + x] || IsFree(x, y) || !IsGround(x, y))
                return;
            _bare[y * Across + x] = true;
            _reached.Push(y * Across + x);
        }
        for (int i = 0; i < Layer; i++)
        {
            if (_kinds[i] == Solids.Free)
                continue;
            int x = i % Side * Tile, y = i / Side * Tile;
            for (int k = 0; k < Tile; k++)
            {
                if (y > 0 && IsFree(x, y - 1)) Reach(x + k, y);
                if (y + Tile < Across && IsFree(x, y + Tile)) Reach(x + k, y + Tile - 1);
                if (x > 0 && IsFree(x - 1, y)) Reach(x, y + k);
                if (x + Tile < Across && IsFree(x + Tile, y)) Reach(x + Tile - 1, y + k);
            }
        }
        while (_reached.TryPop(out int at))
        {
            int x = at % Across, y = at / Across;
            Reach(x - 1, y);
            Reach(x + 1, y);
            Reach(x, y - 1);
            Reach(x, y + 1);
        }
        _pictures.Clear();
    }

    // The 16 x 16 tiles around him, while the ground is looked for.
    private readonly Dictionary<int, uint[]> _pictures = new();

    private bool IsGround(int x, int y)
    {
        const int Big = 16, Area = 512;
        int wx = _left * Tile + x, wy = _top * Tile + y, key = (wy / Big) << 16 | wx / Big & 0xffff;
        if (!_pictures.TryGetValue(key, out var picture))
        {
            int tile = wx < 0 || wy < 0 ? -1 : Game.World.Overworld.TileAt(wx, wy), area = (wy / Area & 7) * 8 + (wx / Area & 7);
            _pictures[key] = picture = tile < 0 ? null
                : Game.Graphics.TilePixels((AreaId)(_heads[area] & 0x3f | (int)Game.World.OverworldArea & 0x40), tile);
        }
        return picture != null && picture[(wy % Big) * Big + wx % Big] >> 24 == 0;
    }

    private bool IsBare(int x, int y) =>
        !_indoors && x >= _left * Tile && y >= _top * Tile && x < (_left + Side) * Tile && y < (_top + Side) * Tile
        && _bare[(y - _top * Tile) * Across + x - _left * Tile];

    private (int, int) _at;
    private bool _pegs;

    private byte At(int level, float x, float y)
    {
        int tx = ((int)x >> 3) - _left, ty = ((int)y >> 3) - _top;
        return tx < 0 || ty < 0 || tx >= Side || ty >= Side || IsBare((int)x, (int)y) ? Solids.Free : Solids.Within(_kinds[(_indoors ? level * Layer : 0) + ty * Side + tx], (int)x, (int)y);
    }
}
