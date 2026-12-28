using Triforge.Api;

namespace OpenInteriors;

/// <summary>Keeps the copies' chests, doors and visits the same as the game's rooms', both ways, and what was revealed.</summary>
public sealed class Progress
{
    private readonly ModContext _context;
    private readonly List<FloorMap> _maps;
    public readonly HashSet<int> Revealed = new();
    /// <summary>Locks seen open, by the place of their doorway (floor, x, y).</summary>
    public readonly HashSet<string> Opened = new();

    public Progress(ModContext context, List<FloorMap> maps) => (_context, _maps) = (context, maps);

    public static string Key(FloorMap map, Doorway way) => $"{map.Head:x}:{way.X}:{way.Y}";

    public void Load()
    {
        Revealed.Clear();
        Opened.Clear();
        Revealed.UnionWith(_context.FileData.Get("Seen", Array.Empty<int>()));
        Opened.UnionWith(_context.FileData.Get("Opened", Array.Empty<string>()));
        foreach (var map in _maps)
            foreach (int room in map.Plan.Rooms)
            {
                ushort flags = Game.Memory.Get_save_dung_info(room);
                Add(map.Copy(room), flags);
                // Quarters seen before the mod: 8, 4, 2, 1 from the top left.
                foreach (var z in map.Zones)
                    if (z.Room == room && z.Quarters.Any(q => (flags & 8 >> q) != 0))
                        Revealed.Add(z.Id);
                _seen[room] = flags;
            }
    }

    // The game's rooms' as they were last seen.
    private readonly Dictionary<int, ushort> _seen = new();

    /// <summary>What another mod has changed in the game's rooms into the copies, then the copies' own into them.</summary>
    public void Match()
    {
        var m = Game.Memory;
        foreach (var map in _maps)
            foreach (int room in map.Plan.Rooms)
            {
                int copy = map.Copy(room);
                ushort now = m.Get_save_dung_info(room), its = m.Get_save_dung_info(copy);
                if (_seen.TryGetValue(room, out ushort was) && was != now)
                {
                    ushort put = (ushort)(its & ~(was & ~now) | now & ~was);
                    if (put != its)
                        m.Set_save_dung_info(copy, its = put);
                }
                if ((now | its) != now)
                    m.Set_save_dung_info(room, now |= its);
                _seen[room] = now;
            }
    }

    /// <summary>The copies' progress into the game's rooms: the dungeon map shows it, and it stays without the mod.</summary>
    public void Push()
    {
        foreach (var map in _maps)
            foreach (int room in map.Plan.Rooms)
                Add(room, Game.Memory.Get_save_dung_info(map.Copy(room)));
    }

    // (Room.Flags only reaches the game's own rooms: it throws for a mod's.)
    private static void Add(int room, ushort flags)
    {
        ushort had = Game.Memory.Get_save_dung_info(room);
        if ((flags & ~had) != 0)
            Game.Memory.Set_save_dung_info(room, (ushort)(had | flags));
    }

    public void Save(ModFileData data)
    {
        Push();
        data.Set("Seen", Revealed.Order().ToArray());
        data.Set("Opened", Opened.Order().ToArray());
    }
}
