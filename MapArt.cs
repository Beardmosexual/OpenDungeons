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
        (Outline[0], Hole[0]) = (OrNone(Outline[0], 0), OrNone(Hole[0], 0));
        Edge = EdgeOf(shape);
        for (int s = 1; s < Sizes; s++)
        {
            int side = MapShape.Side >> s;
            (Outline[s], Hole[s]) = (Smaller(Outline[s - 1], side, s), Smaller(Hole[s - 1], side, s));
            Colors[s] = new uint[side * side];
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

    // Most rooms have no hole and no part that is not known: they share what says so.
    private static readonly byte[][] _none = Enumerable.Range(0, Sizes).Select(s => new byte[(MapShape.Side >> s) * (MapShape.Side >> s)]).ToArray();

    /// <summary>There is nothing at all in one of them.</summary>
    public static bool IsNone(byte[] of, int size) => of == _none[size];

    private static byte[] OrNone(byte[] of, int size) => of.AsSpan().IndexOfAnyExcept((byte)0) < 0 ? _none[size] : of;

    private static byte[] Smaller(byte[] from, int side, int size)
    {
        if (from == _none[size - 1])
            return _none[size];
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

/// <summary>What a room's tile on the map depends on, besides the room itself.</summary>
/// <param name="Kept">What is kept of the room (see <see cref="Sight.Kept"/>).</param>
/// <param name="Been">The quarters Link has been in.</param>
/// <param name="Lowest">There is no floor under it.</param>
/// <param name="Turned">The crystal switches are, if it has anything that shows it.</param>
/// <param name="Darkness">How dark the tops of its walls are, in hundredths.</param>
public readonly record struct MapKey(int Kept, int Been, bool HasMap, bool Lowest, bool Turned, int Darkness)
{
    /// <summary>Whether there is anything of it on the map.</summary>
    public bool Shows => Been != 0 || HasMap;
}

/// <summary>
/// Makes the rooms' tiles for the map and keeps them for as long as Link is in the dungeon, so the map is there at once however often it is
/// opened: only what has changed is made again. The game is asked for a room in small steps between its own frames; all that takes
/// long is done beside it.
/// </summary>
public sealed class MapArt
{
    private const int Everything = 0xfff0;

    private sealed class Room
    {
        public MapFacts Facts;
        public bool? Turns;
        public Sketch Outline, Sketch;
        public MapKey Drawn, Made;
        public Task<MapShape> Shape;
        public Task<MapTile> Making;
        public MapTile Tile;
        public bool HasTile;
    }

    private readonly Options _options;
    private readonly Action<string> _log;
    private readonly Dictionary<(int Room, int Quarters), Room> _rooms = new();
    private Sketch[] _parts;
    private Task<uint[][]> _partsMade;
    private int _busy;

    public MapArt(Options options, Action<string> log) => (_options, _log) = (options, log);

    private Room Of(MapRoom room) => _rooms.TryGetValue((room.Room, room.Quarters), out var known) ? known : _rooms[(room.Room, room.Quarters)] = new Room();

    /// <summary>Forgets the rooms that are not in a dungeon; all of them for none.</summary>
    public void Keep(MapPlan plan)
    {
        var those = plan == null ? new() : plan.Floors.SelectMany(f => f.Rooms).Select(r => (r.Room, r.Quarters)).ToHashSet();
        foreach (var other in _rooms.Keys.Where(k => !those.Contains(k)).ToList())
            _rooms.Remove(other);
    }

    public MapFacts Facts(MapRoom room) => Of(room).Facts ??= new MapFacts(room.Room, Game.World.Rooms[(RoomId)room.Room].Original);

    /// <summary>What a room's tile is to be like now.</summary>
    public MapKey Key(MapRoom room, int kept, int been, bool hasMap, bool lowest)
    {
        var known = Of(room);
        known.Turns ??= Sight.HasPegs(room.Room) || Dwellers.HasSwitches(room.Room);
        return new(been == 0 ? 0 : kept & Everything, been, hasMap, lowest, been != 0 && known.Turns.Value && Game.Memory.orange_blue_barrier_state != 0,
            been != 0 && _options.DarkTops ? _options.Darkness : 0);
    }

    /// <summary>A room's shape, null until it is worked out.</summary>
    public MapShape Shape(MapRoom room) => Of(room).Shape is { IsCompletedSuccessfully: true } shape ? shape.Result : null;

    /// <summary>The newest tile there is of a room, null for none; and whether it is as it is to be now.</summary>
    public MapTile Tile(MapRoom room, MapKey key, out bool isNew)
    {
        var known = Of(room);
        Finish(known);
        isNew = known.HasTile && known.Made == key;
        return known.Tile;
    }

    private static void Finish(Room known)
    {
        if (known.Making is not { IsCompleted: true } made)
            return;
        (known.Making, known.HasTile, known.Tile) = (null, true, made.Result);
    }

    /// <summary>Does the next small step of a room's tile. False when there is none to do now.</summary>
    /// <param name="atOnce">How many rooms may be worked on beside the game at the same time.</param>
    public bool Go(MapRoom room, MapKey key, int atOnce)
    {
        var known = Of(room);
        if (known.Facts == null)
        {
            Facts(room);
            return true;
        }
        Finish(known);
        if (known.Shape == null)
        {
            known.Outline ??= new Sketch(room.Room, Everything, false, 0);
            if (known.Outline.Next())
                return true;
            if (Volatile.Read(ref _busy) >= atOnce)
                return false;
            var (outline, doors) = (known.Outline, DoorsOf(room.Room));
            known.Outline = null;
            known.Shape = Aside(() => new MapShape(outline.Make(), room.Quarters, doors), () => new MapShape(new uint[MapShape.Side * MapShape.Side], room.Quarters, new()));
            return true;
        }
        if (!key.Shows || known.HasTile && known.Made == key || known.Making != null)
            return false;
        if (key.Been != 0)
        {
            if (known.Sketch == null || known.Drawn != key)
                (known.Sketch, known.Drawn) = (new Sketch(room.Room, key.Kept, key.Turned, key.Darkness, true), key);
            if (known.Sketch.Next())
                return true;
        }
        if (Volatile.Read(ref _busy) >= atOnce)
            return false;
        var (sketch, shape) = (known.Sketch, known.Shape);
        (known.Sketch, known.Made, known.HasTile) = (null, key, false);
        known.Making = Aside(() =>
        {
            var outlines = shape.Result;
            return new MapTile(outlines, key.Been == 0 ? null : sketch.Make(), i => (outlines.Quarters[i] & key.Been) != 0, key.HasMap, key.Lowest);
        }, () => null);
        return true;
    }

    // (What goes wrong costs a room of the map, not the game.)
    private Task<T> Aside<T>(Func<T> work, Func<T> none)
    {
        Interlocked.Increment(ref _busy);
        return Task.Run(() =>
        {
            try
            {
                return work();
            }
            catch (Exception e)
            {
                _log("a room of the HD map: " + e.Message);
                return none();
            }
            finally
            {
                Interlocked.Decrement(ref _busy);
            }
        });
    }

    private static HashSet<int> DoorsOf(int room)
    {
        const int Tiles = 64, Stairs = 4;
        var d = Game.World.Rooms[(RoomId)room].Original;
        return d.Doors.SelectMany(l => l).SelectMany(x => Doors.WithTwin((int)x.Side & 3, Math.Min(x.Position, 11)))
            // (and the ways up and down that are holes in a wall)
            .Concat(d.Objects.SelectMany(l => l).Where(o => (int?)o.SpecialId is >= 0x1e and <= 0x21)
                .SelectMany(o => Enumerable.Range(0, Stairs * Stairs).Select(i => (o.Y + i / Stairs) * Tiles + o.X + i % Stairs)))
            .ToHashSet();
    }

    /// <summary>The next small step of the rooms the map's small pictures are taken from. False when there is none.</summary>
    public bool GoParts()
    {
        _parts ??= MapPictures.From.Select(r => new Sketch(r, 0, false, 0)).ToArray();
        if (_partsMade != null)
            return false;
        if (_parts.Any(p => p.Next()))
            return true;
        _partsMade = Aside(() => _parts.Select(p => p.Make()).ToArray(), () => _parts.Select(_ => new uint[Sight.Side * Sight.Side]).ToArray());
        return true;
    }

    public bool HasParts => _partsMade is { IsCompleted: true };

    /// <summary>Does something beside the game that nothing waits for.</summary>
    public void Rehearse(Action play) => Task.Run(() =>
    {
        try
        {
            play();
        }
        catch (Exception e)
        {
            _log("the HD map's rehearsal: " + e.Message);
        }
    });

    /// <summary>Those rooms' pictures: if they aren't ready they are waited for.</summary>
    public uint[][] Parts()
    {
        while (GoParts()) { }
        return _partsMade.Result;
    }
}
