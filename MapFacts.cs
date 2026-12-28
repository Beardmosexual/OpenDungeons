using Triforge.Api;

namespace OpenInteriors;

/// <summary>So many of so many.</summary>
public readonly record struct Tally(int Got, int All)
{
    public bool IsDone => All > 0 && Got >= All;
    public static Tally operator +(Tally a, Tally b) => new(a.Got + b.Got, a.All + b.All);
}

/// <summary>What there is to find in a room of the game, and what of it is found, by what is kept of the room.</summary>
public sealed class MapFacts
{
    private const int KeyTaken = 0x400, FirstChest = 0x10, SmallChest = 0x19, BigChest = 0x31, SmallKey = 0x24, KeySprite = 0xe4, TorchKey = 0x3b, BigKeyMark = 0xfd, BigKeyDoor = 0x1e;

    public readonly record struct Chest(int X, int Y, bool Big, bool Key);
    public readonly List<Chest> Chests = new();
    // Its locked doors: their place in its list, the room behind, and whether it is counted there.
    private readonly List<(int Slot, int Side, int Position, bool Small)> _doors = new();
    private readonly int _room, _loose;

    public MapFacts(int room, RoomDefinition d)
    {
        _room = room;
        var objects = d.Objects.SelectMany(l => l).Where(o => (int?)o.SpecialId is SmallChest or BigChest).ToList();
        for (int i = 0; i < Math.Min(objects.Count, d.Chests.Count); i++)
            Chests.Add(new(objects[i].X * 8, objects[i].Y * 8, (int?)objects[i].SpecialId == BigChest, (int)d.Chests[i].Item == SmallKey));
        _loose = Math.Min(1, d.Sprites.Count(s => s.Type == TorchKey || s.Type == KeySprite && !(s.IsKeyDrop && s.B0 == BigKeyMark)) + d.Secrets.Count(s => s.Kind == RoomSecretKind.SmallKey));
        int slot = 0;
        foreach (var door in d.Doors.SelectMany(l => l))
        {
            if (IsLocked(door.Type))
                _doors.Add((slot, (int)door.Side & 3, door.Position, door.Type >> 1 != BigKeyDoor >> 1));
            slot++;
        }
    }

    private static bool IsLocked(int type) => (type & 0xfe) is 0x1c or 0x1e or 0x20 or 0x22 or 0x24 or 0x26;

    public Tally Opened(int kept) => new(Enumerable.Range(0, Chests.Count).Count(i => IsOpen(i, kept)), Chests.Count);
    public bool IsOpen(int chest, int kept) => (kept & FirstChest << chest) != 0;

    public Tally Keys(int kept) => new(Enumerable.Range(0, Chests.Count).Count(i => Chests[i].Key && IsOpen(i, kept)) + ((kept & KeyTaken) != 0 ? _loose : 0),
        Chests.Count(c => c.Key) + _loose);

    /// <summary>Its locked doors. One between two rooms is in both: it counts in one of them, and is open when either has it so.</summary>
    /// <param name="small">Only those that take a small key.</param>
    public Tally Doors(Func<int, MapFacts> of, Func<int, int> kept, bool small = false)
    {
        int got = 0, all = 0;
        foreach (var (slot, side, position, isSmall) in _doors)
        {
            if (small && !isSmall)
                continue;
            int next = _room + side switch { 0 => -16, 1 => 16, 2 => -1, _ => 1 };
            bool outer = side is 0 or 2 ? position < 6 : position >= 6;
            var there = outer ? of(next) : null;
            int face = there == null ? -1 : there._doors.FindIndex(d => d.Side == (side ^ 1) && d.Position % 3 == position % 3);
            if (face >= 0 && (side is 0 or 2))
                continue;
            all++;
            if ((kept(_room) & 0x8000 >> slot) != 0 || face >= 0 && (kept(next) & 0x8000 >> there._doors[face].Slot) != 0)
                got++;
        }
        return new(got, all);
    }
}
