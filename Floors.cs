using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Rooms to join: their name, the bank their copies live in, the rooms, and the rectangle of the game's 16 x 16 grid they are
/// in. A bank that is a multiple of 8 (and 1, for the game's rooms from 0x100 on) keeps every room at the world place the game
/// gives it, so stairs and entrances need no shifting.
/// </summary>
public sealed record FloorPlan(string Name, int Bank, int[] Rooms, int Column, int Row, int Width, int Height);

/// <summary>Finds what to join in the player's own game: all rooms and parts of rooms with a doorway between them.</summary>
public static class Floors
{
    private const int GameRooms = 0x128, FirstBank = 32, Banks = 8, LastBank = 0x7f;

    /// <summary>Boss rooms: with Link in one, nothing else shows. The game knows each by its number: they stay as they are.</summary>
    private static readonly HashSet<int> Bosses = new() { 200, 51, 7, 32, 6, 90, 41, 144, 222, 164, 172, 13, 0x1c, 0x6c, 0x4d };

    /// <summary>A room with a boss.</summary>
    public static bool IsBoss(int room, RoomDefinition d) => Hack.On ? Hack.HoldsBoss(d) : Bosses.Contains(room);

    private static bool StaysApart(int room, RoomDefinition d) => Hack.On ? Hack.StaysApart(room, d) : Bosses.Contains(room) || Known.Contains(room);

    // Other rooms the game's code knows by number, for a scene, a puzzle or their music: they stay as they are.
    private static readonly HashSet<int> Known = new()
    {
        0x00, 0x10, 0x17, 0x30, 0x40, 0x4f, 0x89, 0xa7, 0x104, 0x107,
    };

    /// <summary>A floor that goes on over the edge of a room with no door there: which side (1 down, 3 right), from and to which of its tiles.</summary>
    public readonly record struct Gap(int Room, int Side, int From, int To);

    /// <summary>Those of the game are known; a hack's are found in its own rooms.</summary>
    public static Gap[] Gaps => Hack.On ? s_found ??= Openings.Find() : GamesGaps;

    private static Gap[] s_found;

    /// <summary>The openings found between rooms that could not be joined, and what is not alike in them.</summary>
    public static IEnumerable<string> Apart(IReadOnlyCollection<FloorMap> maps, Func<int, RoomDefinition> room) =>
        from gap in Hack.On ? Gaps : Array.Empty<Gap>()
        let past = gap.Room + (gap.Side == 1 ? 16 : 1)
        where !maps.Any(m => m.Plan.Rooms.Contains(gap.Room) && m.Plan.Rooms.Contains(past))
        let a = room(gap.Room)
        let b = room(past)
        select $"opening {gap.Room:x} to {past:x}, tiles {gap.From} to {gap.To}, not joined: colors {a.Palette} {b.Palette}, tiles {a.TileSet} {b.TileSet}, "
            + $"enemies {a.SpriteGraphics} {b.SpriteGraphics}, levels {a.Background} {b.Background}, {a.Collision} {b.Collision}, {a.Effect} {b.Effect}, plain {IsPlain(a)} {IsPlain(b)}, "
            + $"apart {StaysApart(gap.Room, a)} {StaysApart(past, b)}";

    private static readonly Gap[] GamesGaps =
    {
        new(0xf9, 3, 7, 10), new(0x64, 3, 45, 52), new(0x72, 1, 19, 24), new(0x81, 3, 46, 54), new(0x73, 3, 39, 44), new(0x73, 1, 53, 58), new(0x74, 3, 39, 44),
        new(0x74, 1, 5, 10), new(0x74, 1, 21, 42), new(0x74, 1, 53, 58), new(0x75, 1, 13, 18), new(0x84, 3, 11, 32),
        // Ways under the floor, on the lower level.
        new(0xcb, 1, 30, 33), new(0xcb, 1, 46, 50), new(0xcc, 1, 13, 17), new(0xcc, 1, 30, 33), new(0xcb, 3, 15, 26), new(0xcb, 3, 39, 50), new(0xdb, 3, 39, 50),
    };

    // Two sets of enemies' pictures and one that has all that the rooms of both need.
    private static readonly (int A, int B, int Both)[] Pictures = { (25, 43, 25), (28, 41, 41), (7, 19, 20), (2, 3, Made), (8, 43, 25), (8, 25, 25) };

    // One of the sets the game leaves empty.
    private const int Made = 60, FirstRoomSet = 64;

    /// <summary>A set none of the game's is: the rats of the way under the throne room and the guards above it.</summary>
    public static void MakeSets()
    {
        // (A hack's sets are other ones.)
        if (Hack.On)
            return;
        var sets = Game.Graphics.SpriteSets;
        var a = sets.Original(FirstRoomSet + 3);
        // (Not there yet.)
        if (a[0] == null)
            return;
        sets.Set(FirstRoomSet + Made, a[0], a[1], sets.Original(FirstRoomSet + 2)[2], a[3]);
    }

    /// <summary>Another mod may have put other things in the game's rooms (<see cref="Randomized"/>).</summary>
    public static bool Live;

    /// <summary>One of the game's rooms: as the game has it, or as it is now when a mod changes what is in them.</summary>
    public static RoomDefinition Now(int room) => Live ? Game.World.Rooms[(RoomId)room].Definition : Game.World.Rooms[(RoomId)room].Original;

    private static bool IsGames(int set)
    {
        var sets = Game.Graphics.SpriteSets;
        return set == Made ? sets.Original(FirstRoomSet + 3) is var a && a[0] != null && sets.Get(FirstRoomSet + Made)[0] == a[0] && sets.Get(FirstRoomSet + Made)[1] == a[1]
            : sets.Get(FirstRoomSet + set).SequenceEqual(sets.Original(FirstRoomSet + set));
    }

    /// <summary>The set a floor's rooms share, -1: none.</summary>
    public static int Shared(IEnumerable<int> sets)
    {
        var all = sets.Distinct().ToList();
        while (all.Count > 1 && !Hack.On)
        {
            int i = Array.FindIndex(Pictures, p => all.Contains(p.A) && all.Contains(p.B) && (!Live || IsGames(p.A) && IsGames(p.B) && IsGames(p.Both)));
            if (i < 0)
                return -1;
            all = all.Where(s => s != Pictures[i].A && s != Pictures[i].B).Append(Pictures[i].Both).Distinct().ToList();
        }
        return all.Count == 1 ? all[0] : -1;
    }

    private static readonly int[] StepX = { 0, 0, -1, 1 }, StepY = { -1, 1, 0, 0 };

    public static List<FloorPlan> Find(Func<int, RoomDefinition> room)
    {
        var all = Enumerable.Range(0, GameRooms).ToDictionary(r => r, room);
        var free = all.Keys.Where(r => !StaysApart(r, all[r]) && IsPlain(all[r])).ToHashSet();
        // The sides of a room with a door on them; what is past one, when it can be joined.
        var sides = all.ToDictionary(p => p.Key, p => SidesOf(p.Key, p.Value));
        int Past(int r, int side)
        {
            int x = (r & 15) + StepX[side], y = (r >> 4 & 15) + StepY[side], to = r & 0x100 | y << 4 | x;
            return x is < 0 or > 15 || y is < 0 or > 15 || !free.Contains(to) || !sides[r].Ways[side] || !sides[to].Ways[side ^ 1]
                || !LooksLike(all[r], all[to]) || !ShowsLike(all[r], all[to]) ? -1 : to;
        }
        var links = free.ToDictionary(r => r, r => Enumerable.Range(0, 4).Select(s => sides[r].Any[s] ? Past(r, s) : -1).ToArray());

        var pieces = new List<HashSet<int>>();
        var seen = new HashSet<int>();
        foreach (int r in free.Order())
            if (!seen.Contains(r))
            {
                var group = Reach(r, free, links);
                seen.UnionWith(group);
                pieces.Add(group);
            }

        var plans = new List<FloorPlan>();
        var taken = new List<(int Bank, int X0, int Y0, int X1, int Y1)>();
        // A dark room Link walks through is made a floor too: the mod draws the dark, as in the rooms before and after it. (Last, so
        // the numbers of the other copies stay as they were: a saved state has them.)
        bool IsDark(HashSet<int> piece) => piece.Count == 1 && piece.Min() is var r && r < 0x100 && !sides[r].Inner && all[r].LightsOut && all[r].Sprites.Count > 0;
        foreach (var piece in pieces.OrderBy(IsDark).ThenBy(p => p.Min()))
        {
            var (x0, y0, x1, y1) = Around(piece);
            int first = piece.Min(), half = first >> 8;
            if (piece.Count == 1)
            {
                // Parts of one room: joined by giving it an empty neighbour, on a side nothing leads out by if there is one.
                if (!sides[first].Inner && !IsDark(piece))
                    continue;
                int side = new[] { 3, 1, 2, 0 }.Where(s => x0 + StepX[s] is >= 0 and < 16 && y0 + StepY[s] is >= 0 and < 16).OrderBy(s => sides[first].Any[s]).First();
                (x0, y0, x1, y1) = (Math.Min(x0, x0 + StepX[side]), Math.Min(y0, y0 + StepY[side]), Math.Max(x1, x1 + StepX[side]), Math.Max(y1, y1 + StepY[side]));
            }
            int bank = FirstBank + half;
            while (taken.Any(t => t.Bank == bank && t.X0 <= x1 && x0 <= t.X1 && t.Y0 <= y1 && y0 <= t.Y1))
                bank += Banks;
            if (bank > LastBank)
                continue;
            taken.Add((bank, x0, y0, x1, y1));
            plans.Add(new FloorPlan($"{((RoomId)first)}", bank, piece.Order().ToArray(), x0, y0, x1 - x0 + 1, y1 - y0 + 1));
        }
        return plans;
    }

    // Any: a door is on that side, leading to a room or out. Ways: one to a room. Inner: a doorway between two of its parts.
    private sealed record Sides(bool[] Any, bool[] Ways, bool Inner);

    private static Sides SidesOf(int room, RoomDefinition d)
    {
        var s = new Sides(new bool[4], new bool[4], new FloorMap(d).Doorways.Count > 0);
        foreach (var door in d.Doors.SelectMany(l => l))
        {
            int side = (int)door.Side & 3;
            if (FloorMap.IsMark(door.Type) || door.Position < 6 != side is 0 or 2)
                continue;
            s.Any[side] = true;
            bool elsewhere = FloorMap.IsWayOut(door.Type) || door.Type == WarpRoom;
            s.Ways[side] |= !elsewhere;
        }
        foreach (var gap in Gaps)
        {
            int past = gap.Room + (gap.Side == 1 ? 16 : 1), side = room == gap.Room ? gap.Side : room == past ? gap.Side ^ 1 : -1;
            if (side >= 0)
                s.Any[side] = s.Ways[side] = true;
        }
        return s;
    }

    private const int WarpRoom = 0x46;

    // Running water, and floodgates, are a room's own.
    private static bool IsPlain(RoomDefinition d) =>
        d.Collision switch
        {
            RoomCollision.One => d.Effect is RoomEffect.None or RoomEffect.TorchesToSeeFloor,
            RoomCollision.BothScrolling => WallOf(d) != null && d.Effect == RoomEffect.None,
            RoomCollision.MovingFloor => d.Effect == RoomEffect.MovingFloor,
            _ => false,
        } && d.Tag2 is not (RoomTag.WaterGate or RoomTag.WaterTwin);

    /// <summary>The wall of a room that moves: to the right or not, and the bit the room keeps for it.</summary>
    public static (bool Right, int Bit)? WallOf(RoomDefinition d)
    {
        const int First = 0x1000;
        for (int k = 0; k < 2; k++)
        {
            var tag = k == 0 ? d.Tag1 : d.Tag2;
            if (tag is RoomTag.SecretWallRight or RoomTag.SecretWallLeft)
                return (tag == RoomTag.SecretWallRight, First >> k);
        }
        return null;
    }

    // How a room's lower level is seen: not at all, through the holes of the upper one, through all of it, before it, as light on it.
    // (A wall that moves is made part of the upper one: see Fit.)
    private enum Seen { No, Under, Through, Before, Light }

    private static Seen SeenOf(RoomDefinition d) => WallOf(d) != null ? Seen.No : d.Background switch
    {
        RoomBackground.Off or RoomBackground.Dark => Seen.No,
        RoomBackground.Translucent => Seen.Through,
        RoomBackground.OnTop => Seen.Before,
        RoomBackground.Addition => Seen.Light,
        _ => Seen.Under,
    };

    /// <summary>The one way to show the two levels of some rooms.</summary>
    public static RoomBackground Shown(IEnumerable<RoomDefinition> rooms)
    {
        var seen = rooms.Select(SeenOf).ToHashSet();
        return seen.Contains(Seen.Through) ? RoomBackground.Translucent : seen.Contains(Seen.Before) ? RoomBackground.OnTop
            : seen.Contains(Seen.Light) ? RoomBackground.Addition : seen.Contains(Seen.Under) ? RoomBackground.Normal : RoomBackground.Off;
    }

    // Joined rooms are drawn with one set of colours, tiles and sprites.
    // (A hack's are joined whatever enemies they have: which of its sets can be one is not known, and Wardrobe gives each its pictures.)
    private static bool LooksLike(RoomDefinition a, RoomDefinition b) =>
        a.Palette == b.Palette && a.TileSet == b.TileSet && (Hack.On || Shared(new[] { a.SpriteGraphics, b.SpriteGraphics }.Select(g => (int)g)) >= 0);

    // Whether two rooms' levels can be shown one way. What is under a floor can be, where water is seen through one.
    private static bool ShowsLike(RoomDefinition a, RoomDefinition b)
    {
        var (x, y) = (SeenOf(a), SeenOf(b));
        return x == Seen.No || y == Seen.No || x == y || x is (Seen.Under or Seen.Through) && y is (Seen.Under or Seen.Through);
    }

    private static (int X0, int Y0, int X1, int Y1) Around(IReadOnlyCollection<int> rooms) =>
        (rooms.Min(r => r & 15), rooms.Min(r => r >> 4 & 15), rooms.Max(r => r & 15), rooms.Max(r => r >> 4 & 15));

    private static HashSet<int> Reach(int from, HashSet<int> within, Dictionary<int, int[]> links)
    {
        var got = new HashSet<int> { from };
        var next = new Queue<int>(got);
        while (next.TryDequeue(out int r))
            foreach (int to in links[r])
                if (to >= 0 && within.Contains(to) && got.Add(to))
                    next.Enqueue(to);
        return got;
    }
}
