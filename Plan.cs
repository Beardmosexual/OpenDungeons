using Triforge.Api;

namespace OpenInteriors;

/// <summary>A room, or a walled-off part of one: what is revealed, lit and awake together.</summary>
public sealed class Zone
{
    public int Index, Room, Section;
    public int[] Quarters;
    public bool Dark, Boss;
    /// <summary>Its rectangle, in pixels from the floor's top left.</summary>
    public int X0, Y0, X1, Y1;
    /// <summary>Its number in the game file.</summary>
    public int Id => Room * 8 + Section;
}

/// <summary>A quarter of a room of a floor that has been left: its place, how far it was revealed and how dark it was.</summary>
public readonly record struct Quarter(int X, int Y, int Room, float Shown, float Dark);

/// <summary>A side of a doorway: the door as one room lists it, and its kind.</summary>
public readonly record struct Face(int Room, int Side, int Position, int Type)
{
    /// <summary>The kinds from 0x40 on are doors on the lower level.</summary>
    public bool Lower => Type >= 0x40;
}

/// <summary>A way between two zones.</summary>
public sealed class Doorway
{
    public int A, B;
    /// <summary>The middle of the opening, on the line between the zones (pixels from the floor's top left).</summary>
    public int X, Y;
    /// <summary>Link goes through it up and down (else left and right).</summary>
    public bool Vertical;
    /// <summary>Between two rooms (else inside one).</summary>
    public bool Outer;
    /// <summary>It starts closed and something opens it: a key, a bomb, a sword.</summary>
    public bool Lock;
    /// <summary>It is part of a wide opening in the middle of a room, where a lever or a switch blows the wall up.</summary>
    public bool Blast;
    public readonly List<Face> Faces = new();
    /// <summary>Doors in its place that the room marks as another kind of way, so they are no faces of it.</summary>
    public readonly List<Face> Marked = new();
    /// <summary>The zones a shutter on it faces, by the rooms' lists.</summary>
    public readonly HashSet<int> Shutters = new();

    /// <summary>Whether a point is in the doorway or right by it.</summary>
    public bool IsNear(int x, int y) => Near(X, Y, x, y);

    public static bool Near(int doorX, int doorY, int x, int y) => Math.Abs(doorX - x) < 64 && Math.Abs(doorY - y) < 64;

    public int Other(int zone) => zone == A ? B : zone == B ? A : -1;
}

/// <summary>A way off a joined floor that is not on its outer edge: its room and side, the middle of the opening.</summary>
public sealed record Leave(int Room, int Side, int X, int Y);

/// <summary>What a copied room does in place of the game's own tags.</summary>
public sealed class RoomRules
{
    public int Room;
    public byte Tag1, Tag2;
    public bool HasShutters;
    /// <summary>How the game shows its two levels.</summary>
    public RoomBackground Background;
    /// <summary>A wall of it moves once four torches are lit or a switch is worked: to the right or the left, and the bit its room keeps for it.</summary>
    public (bool Right, int Bit)? Wall;
    /// <summary>As its switch is worked, water comes in (else what is there goes); null when it has none.</summary>
    public bool? Fills;
    /// <summary>Its floor is only seen while a torch of it burns.</summary>
    public bool Unseen;
    /// <summary>The tiles of its doorways, from each door to the wall's end.</summary>
    public HashSet<int> DoorTiles;
    /// <summary>Its lower level goes along by itself.</summary>
    public bool Rolls;
    /// <summary>It is dark until torches are lit.</summary>
    public bool Dark;
    /// <summary>The quarters whose enemies must go for the shutters to open, null when something else opens them.</summary>
    public int[] KillToOpen;
    /// <summary>The quarters whose enemies must go for the chest to show, null for none, and which tag shows it.</summary>
    public int[] KillForChest;
    public int ChestTag = -1;
    /// <summary>The quarters of a zone whose enemies must go for its shutters to open, null when something else opens them.</summary>
    public int[] Fight(Zone zone) => KillToOpen?.Intersect(zone.Quarters).ToArray() is { Length: > 0 } fight ? fight : null;
    // Chests that show later, a wall already blown up: the game asks for these as it loads a room.
    public static bool IsForLoading(int tag) => tag is 0x27 or 0x28 or >= 0x29 and <= 0x32 or 0x3c or 0x3e;
}

/// <summary>A joined floor: its rectangle of rooms, zones and doorways, worked out from the rooms themselves.</summary>
public sealed class FloorMap
{
    private const int BurningTorch = 0x20;
    public readonly FloorPlan Plan;
    public readonly int Column, Row, Width, Height;
    public readonly List<Zone> Zones = new();
    public readonly List<Doorway> Doorways = new();
    public readonly List<Leave> Leaves = new();
    public readonly Dictionary<int, RoomRules> Rules = new();
    /// <summary>The one way all its rooms' two levels are shown.</summary>
    public readonly RoomBackground Background;
    public readonly Dictionary<int, RoomTorch[]> Torches = new();
    /// <summary>How many torches of a room burn from the start and never go out.</summary>
    public readonly Dictionary<int, int> Burning = new();
    /// <summary>The first tile of each flame that always burns in a room, those of the torches on its walls too: each is two by two.</summary>
    public readonly Dictionary<int, (int X, int Y)[]> Fires = new();

    /// <summary>The same for a room by itself.</summary>
    public static (int X, int Y)[] FiresOf(RoomDefinition room) => room.Objects.SelectMany(l => l).SelectMany(Flames).ToArray();

    private static IEnumerable<(int X, int Y)> Flames(RoomObject o)
    {
        const int Apart = 12;
        if ((int?)o.SingleId == BurningTorch)
            return new[] { (o.X, o.Y) };
        // Two flames each, and as many more as it is long.
        int count = o.SizeX * 4 + o.SizeY + 1;
        return (int?)o.StretchableId switch
        {
            0x55 or 0x56 => Enumerable.Range(0, count).SelectMany(i => new[] { (o.X + i * Apart, o.Y), (o.X + i * Apart + 2, o.Y) }),
            0x7f or 0x80 => Enumerable.Range(0, count).SelectMany(i => new[] { (o.X, o.Y + i * Apart), (o.X, o.Y + i * Apart + 2) }),
            _ => Array.Empty<(int, int)>(),
        };
    }
    public readonly Dictionary<int, RoomSprite[]> Sprites = new();
    /// <summary>Its rooms' enemies are not all of one set of pictures (enemies shuffled by another mod).</summary>
    public bool Mixed;
    // Zone of each quarter of a room, by columns and rows of 256 pixels; -1: nothing there.
    private readonly int[,] _zoneAt;

    private static readonly int[][][] LayoutSections =
    {
        new[] { new[] { 0 }, new[] { 1 }, new[] { 2 }, new[] { 3 } },
        new[] { new[] { 0, 2 }, new[] { 1, 3 } },
        new[] { new[] { 0 }, new[] { 2 }, new[] { 1, 3 } },
        new[] { new[] { 0, 2 }, new[] { 1 }, new[] { 3 } },
        new[] { new[] { 0, 1 }, new[] { 2, 3 } },
        new[] { new[] { 0 }, new[] { 1 }, new[] { 2, 3 } },
        new[] { new[] { 0, 1 }, new[] { 2 }, new[] { 3 } },
        new[] { new[] { 0, 1, 2, 3 } },
    };

    public FloorMap(FloorPlan plan, Func<int, RoomDefinition> room)
    {
        Plan = plan;
        (Column, Row, Width, Height) = (plan.Column, plan.Row, plan.Width, plan.Height);
        _zoneAt = new int[Width * 2, Height * 2];
        for (int x = 0; x < Width * 2; x++)
            for (int y = 0; y < Height * 2; y++)
                _zoneAt[x, y] = -1;
        var rooms = plan.Rooms.ToDictionary(r => r, room);
        Background = Floors.Shown(rooms.Values);
        foreach (int r in plan.Rooms)
        {
            AddZones(r, rooms[r]);
            Rules[r] = RulesOf(r, rooms[r]);
            Torches[r] = rooms[r].Torches.ToArray();
            Burning[r] = rooms[r].Objects.Sum(l => l.Count(o => (int?)o.SingleId == BurningTorch));
            Fires[r] = FiresOf(rooms[r]);
            Sprites[r] = rooms[r].Sprites.ToArray();
        }
        foreach (int r in plan.Rooms)
            AddDoorways(r, rooms[r]);
        // (What is only marked in one room may be a plain door in the next, which makes the way.)
        foreach (int r in plan.Rooms)
            AddMarked(r, rooms[r]);
        foreach (var gap in Floors.Gaps.Where(g => plan.Rooms.Contains(g.Room)))
            AddGap(gap);
        foreach (int r in plan.Rooms)
            AddLeaves(r, rooms[r]);
    }

    /// <summary>A room by itself, to look at its parts.</summary>
    public FloorMap(RoomDefinition room) : this(new FloorPlan("", 0, new[] { 0 }, 0, 0, 1, 1), _ => room) { }

    private readonly Dictionary<int, int[]> _ways = new();

    /// <summary>The doorways of a zone, by their index.</summary>
    public int[] WaysOf(int zone) => _ways.TryGetValue(zone, out var known) ? known
        : _ways[zone] = Enumerable.Range(0, Doorways.Count).Where(i => Doorways[i].Other(zone) >= 0).ToArray();

    public int RoomX(int room) => ((room & 15) - Column) * 512;
    public int RoomY(int room) => ((room >> 4 & 15) - Row) * 512;
    /// <summary>The copy of one of its rooms.</summary>
    public int Copy(int room) => Plan.Bank << 8 | room & 0xff;
    /// <summary>The top left room of the rectangle, among the copies.</summary>
    public int Head => Plan.Bank << 8 | Row << 4 | Column;
    /// <summary>The game's room a copy stands for, -1 when it is none of this floor's.</summary>
    public int Original(int copy)
    {
        if (copy >> 8 != Plan.Bank) return -1;
        foreach (int r in Plan.Rooms)
            if ((r & 0xff) == (copy & 0xff)) return r;
        return -1;
    }

    /// <summary>The zone at a point (pixels from the floor's top left), -1 for none.</summary>
    public int ZoneAt(int x, int y) =>
        x < 0 || y < 0 || x >= Width * 512 || y >= Height * 512 ? -1 : _zoneAt[x >> 8, y >> 8];

    private void AddZones(int room, RoomDefinition d)
    {
        var parts = LayoutSections[(int)d.Layout & 7];
        for (int s = 0; s < parts.Length; s++)
        {
            int x = RoomX(room), y = RoomY(room);
            var z = new Zone
            {
                Index = Zones.Count, Room = room, Section = s, Quarters = parts[s], Dark = d.LightsOut,
                Boss = Floors.IsBoss(room, d),
                X0 = x + parts[s].Min(q => q & 1) * 256, Y0 = y + parts[s].Min(q => q >> 1) * 256,
                X1 = x + parts[s].Max(q => q & 1) * 256 + 256, Y1 = y + parts[s].Max(q => q >> 1) * 256 + 256,
            };
            Zones.Add(z);
            foreach (int q in parts[s])
                _zoneAt[(x >> 8) + (q & 1), (y >> 8) + (q >> 1)] = z.Index;
        }
    }

    // Where along its wall a door's opening is, by its place (0-11), in room pixels.
    private static readonly int[] AlongX = { 128, 256, 384 }, AlongY = { 136, 264, 392 };

    private (int X, int Y, bool Vertical, bool Outer) Spot(int room, int side, int place)
    {
        bool vertical = side < 2, far = place >= 6, outer = side is 0 or 2 ? !far : far;
        int line = outer ? (side is 0 or 2 ? 0 : 512) : 256;
        return (RoomX(room) + (vertical ? AlongX[place % 3] : line), RoomY(room) + (vertical ? line : AlongY[place % 3]), vertical, outer);
    }

    /// <summary>
    /// Where a door of a room is, by either of its faces: the way it is on (null when it leads off the joined floor) and the
    /// zone the face looks into.
    /// </summary>
    public (Doorway Way, int X, int Y, int Faces) DoorAt(int room, int side, int place)
    {
        var (x, y, vertical, _) = Spot(room, side, place);
        var way = Doorways.Find(w => w.X == x && w.Y == y && w.Vertical == vertical);
        int nudge = place % 3 == 1 ? -1 : 0, before = side is 0 or 2 ? 0 : -1;
        return (way, x, y, vertical ? ZoneAt(x + nudge, y + before) : ZoneAt(x + before, y + nudge));
    }

    private void AddDoorways(int room, RoomDefinition d)
    {
        var doors = d.Doors.SelectMany(l => l).ToList();
        var waysOut = doors.Where(x => IsWayOut(x.Type)).Select(x => x.Lo).ToHashSet();
        foreach (var door in doors)
        {
            if (waysOut.Contains(door.Lo) || IsMark(door.Type))
                continue;   // outdoors, a mark for the other layer, stairs behind a lock
            if (IsBlast(door.Type))
            {
                AddBlast(room, door.Position);
                continue;
            }
            int side = (int)door.Side & 3, place = Math.Min(door.Position, 11), third = place % 3;
            var (x, y, vertical, outer) = Spot(room, side, place);
            // Another way out of a joined room than its neighbour: a warp.
            if (door.Type == 0x46)
                continue;
            // Just before and just past the line; a middle door's two quarters are one zone in the game's layouts.
            int nudge = third == 1 ? -1 : 0;
            int a = vertical ? ZoneAt(x + nudge, y - 1) : ZoneAt(x - 1, y + nudge);
            int b = vertical ? ZoneAt(x + nudge, y) : ZoneAt(x, y + nudge);
            if (a < 0 || b < 0 || a == b)
                continue;
            var way = Doorways.Find(w => w.X == x && w.Y == y && w.Vertical == vertical);
            if (way == null)
                Doorways.Add(way = new Doorway { A = a, B = b, X = x, Y = y, Vertical = vertical, Outer = outer });
            way.Lock |= IsLock(door.Type);
            if (IsShutter(door.Type))
            {
                if (IsShutter(door.Type, side))
                    way.Shutters.Add(side is 0 or 2 ? b : a);
                if (!outer && IsShutter(door.Type, side ^ 1))
                    way.Shutters.Add(side is 0 or 2 ? a : b);   // an inner wall's has a face on each side
            }
            way.Faces.Add(new Face(room, side, place, door.Type));
        }
    }

    private void AddMarked(int room, RoomDefinition d)
    {
        foreach (var door in d.Doors.SelectMany(l => l))
        {
            int side = (int)door.Side & 3, place = Math.Min(door.Position, 11);
            var (x, y, vertical, outer) = Spot(room, side, place);
            var way = outer && !IsBlast(door.Type) ? Doorways.Find(w => w.X == x && w.Y == y && w.Vertical == vertical) : null;
            if (way != null && !way.Faces.Exists(f => f.Room == room))
                way.Marked.Add(new Face(room, side, place, door.Type));
        }
    }

    // A wall that is blown up is listed as a door at the top of its room, but the game draws it across the room's middle, 18 tiles
    // wide: without a way there the two parts would be as good as walled off from each other, and one always dark.
    private void AddBlast(int room, int place)
    {
        const int Middle = 120, Apart = 128, Parts = 3, Wide = 48;
        if (place > 2)
            return;
        for (int i = 0; i < Parts; i++)
        {
            int x = RoomX(room) + Middle + place * Apart + (i - Parts / 2) * Wide, y = RoomY(room) + 256;
            int a = ZoneAt(x, y - 1), b = ZoneAt(x, y);
            if (a >= 0 && b >= 0 && a != b)
                Doorways.Add(new Doorway { A = a, B = b, X = x, Y = y, Vertical = true, Lock = true, Blast = true });
        }
    }

    // As many doorways as it is wide.
    private void AddGap(Floors.Gap gap)
    {
        const int Wide = 6;
        bool vertical = gap.Side == 1;
        int tiles = gap.To - gap.From + 1, parts = Math.Max(1, tiles / Wide);
        for (int i = 0; i < parts; i++)
        {
            int along = gap.From * 8 + tiles * 8 * (2 * i + 1) / (2 * parts);
            int x = RoomX(gap.Room) + (vertical ? along : 512), y = RoomY(gap.Room) + (vertical ? 512 : along);
            int a = vertical ? ZoneAt(x, y - 1) : ZoneAt(x - 1, y), b = ZoneAt(x, y);
            if (a >= 0 && b >= 0)
                Doorways.Add(new Doorway { A = a, B = b, X = x, Y = y, Vertical = vertical, Outer = true });
        }
    }

    private void AddLeaves(int room, RoomDefinition d)
    {
        foreach (var door in d.Doors.SelectMany(l => l))
        {
            int side = (int)door.Side & 3;
            var (x, y, vertical, outer) = Spot(room, side, Math.Min(door.Position, 11));
            bool inside = vertical ? y > 0 && y < Height * 512 : x > 0 && x < Width * 512;
            if (outer && inside && !IsMark(door.Type) && !IsBlast(door.Type) && !Doorways.Exists(w => w.X == x && w.Y == y && w.Vertical == vertical))
                Leaves.Add(new Leave(room, side, x, y));
        }
    }

    // A mark for the other layer or dungeon, stairs behind a lock.
    public static bool IsMark(int type) => type is 0x14 or 0x16 or 0x20 or 0x22 or 0x24 or 0x26;
    public static bool IsWayOut(int type) => type is 0x04 or 0x06 or 0x08 or 0x0a or 0x0c or 0x0e or 0x10 or 0x12 or 0x2a;
    public static bool IsLock(int type) => type is 0x14 or 0x1c or 0x1e or 0x28 or 0x2e or 0x30 or 0x32;
    public static bool IsBlast(int type) => type == 0x30;
    public static bool IsCracked(int type) => type is 0x28 or 0x2e;
    public static bool IsShutter(int type) => type is 0x18 or 0x44 or 0x48 or 0x4a or 0x36 or 0x38;

    // Four kinds are a shutter on one face and a plain door on the other.
    private static bool IsShutter(int type, int side) => type switch
    {
        0x36 => side is 0 or 2, 0x38 => side is 1 or 3, 0x48 => side is 1 or 2, 0x4a => side is 0 or 3, _ => IsShutter(type),
    };

    private static RoomRules RulesOf(int room, RoomDefinition d)
    {
        var r = new RoomRules
        {
            Room = room, Tag1 = (byte)d.Tag1, Tag2 = (byte)d.Tag2,
            Dark = d.LightsOut, Background = d.Background, Wall = Floors.WallOf(d),
            Fills = d.Tag2 is RoomTag.TurnOnWater or RoomTag.TurnOffWater ? d.Tag2 == RoomTag.TurnOnWater : null,
            Unseen = d.Effect == RoomEffect.TorchesToSeeFloor, Rolls = d.Effect == RoomEffect.MovingFloor,
            HasShutters = d.Doors.Any(l => l.Any(x => IsShutter(x.Type))),
        };
        r.DoorTiles = d.Doors.SelectMany(l => l).SelectMany(x => Doors.Tiles((int)x.Side & 3, Math.Min(x.Position, 11))).ToHashSet();
        for (int k = 0; k < 2; k++)
        {
            int tag = k == 0 ? r.Tag1 : r.Tag2;
            if (tag is >= 1 and <= 10)
                r.KillToOpen = (r.KillToOpen ?? Array.Empty<int>()).Union(QuartersOf(tag)).ToArray();
            else if (tag is >= 41 and <= 50)
            {
                r.KillForChest = QuartersOf(tag - 40);
                r.ChestTag = k;
            }
        }
        return r;
    }

    // Which quarters a "beat them all" tag looks at: 1-4 one quarter, 5-8 a half, 9 and 10 the room.
    private static int[] QuartersOf(int kind) => kind switch
    {
        1 => new[] { 0 }, 2 => new[] { 1 }, 3 => new[] { 2 }, 4 => new[] { 3 },
        5 => new[] { 0, 2 }, 6 => new[] { 1, 3 }, 7 => new[] { 0, 1 }, 8 => new[] { 2, 3 },
        _ => new[] { 0, 1, 2, 3 },
    };
}
