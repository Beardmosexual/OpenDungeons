using System.Diagnostics;
using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>A room's picture as the map shows it, in halves of halves of its size: smaller ones look better from far.</summary>
public sealed class MapTile
{
    public const int Sizes = 4;
    /// <summary>Colors with their alpha worked in (0xAABBGGRR), what is only an outline, and what one sees through.</summary>
    public readonly uint[][] Colors = new uint[Sizes][];
    public readonly byte[][] Outline = new byte[Sizes][], Hole = new byte[Sizes][];

    /// <summary>The colors of its walls' feet, added up, and how many there are.</summary>
    public readonly (long R, long G, long B, long Count) Edge;

    /// <param name="been">Whether Link has been in a part of it.</param>
    /// <param name="outlines">Whether the other parts are shown at all.</param>
    /// <param name="lowest">There is no floor under it.</param>
    public MapTile(MapShape shape, uint[] picture, Func<int, bool> been, bool outlines, bool lowest)
    {
        const uint Opaque = 0xff000000, Deep = 0xff080404;
        const int All = MapShape.Side * MapShape.Side;
        var known = shape.Quarters.Select((_, i) => been(i)).Prepend(false).ToArray();
        (Colors[0], Outline[0], Hole[0]) = (new uint[All], new byte[All], new byte[All]);
        for (int i = 0; i < All; i++)
        {
            int part = shape.Part[i];
            if (part == 0)
                continue;
            if (!known[part])
                Outline[0][i] = outlines ? (byte)255 : (byte)0;
            else if (!shape.Hole[i])
                Colors[0][i] = picture[i] | Opaque;
            else if (lowest)
                Colors[0][i] = Deep;
            else
                Hole[0][i] = 255;
        }
        Edge = EdgeOf(shape);
        for (int s = 1; s < Sizes; s++)
        {
            int side = MapShape.Side >> s;
            (Colors[s], Outline[s], Hole[s]) = (new uint[side * side], Smaller(Outline[s - 1], side), Smaller(Hole[s - 1], side));
            var from = Colors[s - 1];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    int i = y * 2 * side * 2 + x * 2;
                    uint a = from[i], b = from[i + 1], c = from[i + side * 2], d = from[i + side * 2 + 1];
                    const uint Two = 0x00ff00ff;
                    uint low = ((a & Two) + (b & Two) + (c & Two) + (d & Two) + 0x00020002) >> 2 & Two;
                    uint high = ((a >> 8 & Two) + (b >> 8 & Two) + (c >> 8 & Two) + (d >> 8 & Two) + 0x00020002) >> 2 & Two;
                    Colors[s][y * side + x] = low | high << 8;
                }
        }
    }

    private (long, long, long, long) EdgeOf(MapShape shape)
    {
        const int Near = 12, Side = MapShape.Side, Dark = 40;
        var sum = (R: 0L, G: 0L, B: 0L, Count: 0L);
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
            {
                int i = y * Side + x;
                uint c = Colors[0][i];
                bool Out(int px, int py) => px < 0 || py < 0 || px >= Side || py >= Side || shape.Part[py * Side + px] == 0;
                int r = (int)(c & 0xff), g = (int)(c >> 8 & 0xff), b = (int)(c >> 16 & 0xff);
                if (Math.Max(r, Math.Max(g, b)) > Dark && (Out(x - Near, y) || Out(x + Near, y) || Out(x, y - Near) || Out(x, y + Near)))
                    sum = (sum.R + r, sum.G + g, sum.B + b, sum.Count + 1);
            }
        return sum;
    }

    private static byte[] Smaller(byte[] from, int side)
    {
        var to = new byte[side * side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int i = y * 2 * side * 2 + x * 2;
                to[y * side + x] = (byte)((from[i] + from[i + 1] + from[i + side * 2] + from[i + side * 2 + 1] + 2) / 4);
            }
        return to;
    }
}

/// <summary>Makes the rooms' pictures and shapes, a few at a time: the game draws only between its own frames.</summary>
public sealed class MapArt
{
    private const int Everything = 0xfff0, MostObjects = 2;
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private readonly Sight _sight;
    private readonly Dictionary<(int, int), Task<MapShape>> _shapes = new();
    // What of a room is not to be seen as the game draws it, by what is kept of the room. Null for nothing.
    private readonly Dictionary<(int, int), Dictionary<int, uint>> _other = new();

    public MapArt(Options options) => _sight = new Sight(options);

    /// <summary>A room's shape, being worked out; asking for a new one draws the room.</summary>
    public Task<MapShape> Shape(MapRoom room)
    {
        if (_shapes.TryGetValue((room.Room, room.Quarters), out var known))
            return known;
        var picture = _sight.Of(room.Room, Everything, false, null, false, Other(room.Room, Everything));
        const int Tiles = 64, Stairs = 4;
        var d = Game.World.Rooms[(RoomId)room.Room].Original;
        var doors = d.Doors.SelectMany(l => l).SelectMany(x => Doors.WithTwin((int)x.Side & 3, Math.Min(x.Position, 11)))
            // (and the ways up and down that are holes in a wall)
            .Concat(d.Objects.SelectMany(l => l).Where(o => (int?)o.SpecialId is >= 0x1e and <= 0x21)
                .SelectMany(o => Enumerable.Range(0, Stairs * Stairs).Select(i => (o.Y + i / Stairs) * Tiles + o.X + i % Stairs)))
            .ToHashSet();
        return _shapes[(room.Room, room.Quarters)] = Task.Run(() => new MapShape(picture, room.Quarters, doors));
    }

    public bool Knows(MapRoom room) => _shapes.ContainsKey((room.Room, room.Quarters));

    /// <summary>A room's picture as it is now, with its crystal switches.</summary>
    public uint[] Now(int room, int kept)
    {
        var picture = _sight.Of(room, kept & Everything, Game.Memory.orange_blue_barrier_state != 0, null, null, Other(room, kept & Everything));
        Dwellers.AddSwitches(room, picture);
        return picture;
    }

    // In a dark room the light of the lantern is an object like the others, on a layer of its own: it is left out. A floor that moves
    // is drawn over the walls, and is put under them.
    private Dictionary<int, uint> Other(int room, int kept)
    {
        if (_other.TryGetValue((room, kept), out var known))
            return known;
        var d = Game.World.Rooms[(RoomId)room].Original;
        bool dark = d.LightsOut && d.Objects[1].Count is > 0 and <= MostObjects, moves = d.Effect == RoomEffect.MovingFloor;
        // (A room's walls can be on both levels: the platforms before them are on the upper one, as in Turtle Rock's room of pipes.)
        bool over = Sight.IsUpperOver(d);
        Dictionary<int, uint> other = null;
        if (dark || moves)
            try
            {
                var with = Sight.AsKept(room, d, kept, () => Plain(d, false));
                if (dark)
                    d.Objects[1].Clear();
                var without = Sight.AsKept(room, d, kept, () => Plain(d, over || moves));
                other = Enumerable.Range(0, with.Length).Where(i => with[i] != without[i]).ToDictionary(i => i, i => Rounded(without[i]));
            }
            catch (Exception e) when (e is NullReferenceException or TargetInvocationException or InvalidOperationException or InvalidCastException or ArgumentException)
            {
                // (Another version of the game: it stays as the game draws it.)
            }
        return _other[(room, kept)] = other;
    }

    // The console's colors have 5 bits a part, and the two drawings make 8 of them in two ways: here as the rooms' pictures do.
    private static uint Rounded(uint color)
    {
        uint Part(int at)
        {
            uint five = ((color >> at & 0xff) * 31 + 127) / 255;
            return (five << 3 | five >> 2) << at;
        }
        return 0xff000000 | Part(0) | Part(8) | Part(16);
    }

    /// <summary>The tiles of a room where its floor is made of <paramref name="pattern"/>, with their pictures.</summary>
    internal static Dictionary<int, uint[]> Made(RoomDefinition d, HashSet<ushort> pattern)
    {
        const int Tile = 8, Tiles = 64, Number = 0x3ff;
        var made = new Dictionary<int, uint[]>();
        try
        {
            var upper = Drawn(d, out var draw)[0];
            var kinds = pattern.Select(t => t & Number).ToHashSet();
            for (int i = 0; i < Tiles * Tiles; i++)
                if (kinds.Contains(upper[i] & Number))
                {
                    var tile = new uint[Tile * Tile];
                    Array.Fill(tile, 0xff000000u);
                    draw(upper[i], tile);
                    made[i] = Array.ConvertAll(tile, Rounded);
                }
        }
        catch (Exception e) when (e is NullReferenceException or TargetInvocationException or InvalidOperationException or InvalidCastException or ArgumentException)
        {
            // (Another version of the game: it stays black.)
        }
        return made;
    }

    /// <summary>Puts a room's upper level over its lower one, as Link sees them: bridges and pipes over the walls down there. Where the upper
    /// one is see-through, a lower floor made of <paramref name="pattern"/> shows (lava, for one), unless it is a pit. A way under the
    /// blank between rooms stays in sight.</summary>
    internal static void PutUpperOver(uint[] picture, RoomDefinition d, HashSet<ushort> pattern)
    {
        const int Tile = 8, Tiles = 64, Number = 0x3ff, Front = 0x2000, Blank = 0x15, Pit = 8;
        const uint Nothing = 0;
        try
        {
            var levels = Drawn(d, out var draw);
            var kinds = d.Floor2 == Pit ? null : pattern.Select(t => t & Number).ToHashSet();
            uint[] upper = new uint[Tile * Tile], lower = new uint[Tile * Tile];
            for (int i = 0; i < Tiles * Tiles; i++)
            {
                ushort over = levels[0][i], under = levels[1][i];
                bool floor = kinds?.Contains(under & Number) == true;
                if ((over & Number) == Blank && !floor)
                    continue;
                Array.Fill(upper, Nothing);
                Array.Fill(lower, Nothing);
                draw(over, upper);
                draw(under, lower);
                bool front = (under & Front) != 0 && (over & Front) == 0;
                int first = i / Tiles * Tile * MapShape.Side + i % Tiles * Tile;
                for (int k = 0; k < upper.Length; k++)
                {
                    uint color = upper[k] != Nothing && !(front && lower[k] != Nothing) ? upper[k] : floor ? lower[k] : Nothing;
                    if (color != Nothing)
                        picture[first + k / Tile * MapShape.Side + k % Tile] = Rounded(color);
                }
            }
        }
        catch (Exception e) when (e is NullReferenceException or TargetInvocationException or InvalidOperationException or InvalidCastException or ArgumentException)
        {
            // (Another version of the game: it stays as the game draws it.)
        }
    }

    // (The modding API draws a room only as it is.) Its two levels' tiles, and what draws one.
    private static ushort[][] Drawn(RoomDefinition d, out Action<ushort, uint[]> draw)
    {
        var methods = Game.Graphics.GetType().GetMethods(Any);
        object Call(MethodInfo m, params object[] with) => m.Invoke(m.IsStatic ? null : Game.Graphics, with);
        MethodInfo Of(string name) => methods.First(m => m.Name == name && m.GetParameters() is { Length: 1 } p && p[0].ParameterType == typeof(RoomDefinition));
        var drawn = (System.Runtime.CompilerServices.ITuple)Call(Of("Draw"), d);
        var look = (System.Runtime.CompilerServices.ITuple)Call(Of("Look"), d);
        var letter = methods.First(m => m.Name == "Char" && m.GetParameters().Length == 4);
        draw = (word, tile) => Call(letter, look[0], look[1], word, tile);
        return new[] { (ushort[])drawn[0], (ushort[])drawn[1] };
    }

    private static uint[] Plain(RoomDefinition d, bool under)
    {
        const int Tiles = 64, Tile = 8;
        var levels = Drawn(d, out var draw);
        var picture = new uint[MapShape.Side * MapShape.Side];
        var tile = new uint[Tile * Tile];
        for (int i = 0; i < Tiles * Tiles; i++)
        {
            Array.Fill(tile, 0xff000000u);
            draw(levels[under ? 1 : 0][i], tile);
            draw(levels[under ? 0 : 1][i], tile);
            for (int y = 0; y < Tile; y++)
                Array.Copy(tile, y * Tile, picture, (i / Tiles * Tile + y) * MapShape.Side + i % Tiles * Tile, Tile);
        }
        return picture;
    }
}
