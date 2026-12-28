using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>A room on a dungeon's map: its place there, and the quarters the game's own map shows (8, 4, 2, 1 from the top left).</summary>
public readonly record struct MapRoom(int Room, int X, int Y, int Quarters);

/// <summary>A floor of a dungeon's map.</summary>
public sealed record MapFloor(string Name, List<MapRoom> Rooms);

/// <summary>A dungeon's floors and rooms, from the game's own map of it.</summary>
public sealed class MapPlan
{
    private const int Dungeons = 14, Side = 5, FloorRooms = Side * Side, NoRoom = 0x0f, BlankTile = 0xb00;
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly string[] Names =
    {
        "Sewers", "Hyrule Castle", "Eastern Palace", "Desert Palace", "Castle Tower", "Swamp Palace", "Palace of Darkness",
        "Misery Mire", "Skull Woods", "Ice Palace", "Tower of Hera", "Thieves' Town", "Turtle Rock", "Ganon's Tower",
    };

    public readonly int Dungeon;
    public string Name => Names[Dungeon];
    /// <summary>From the top down.</summary>
    public readonly List<MapFloor> Floors = new();
    /// <summary>The boss's room, -1 for none, and where its mark goes there.</summary>
    public readonly int Boss = -1, BossX, BossY;
    /// <summary>What its rooms take, by rooms.</summary>
    public readonly int Column, Row, Width, Height;
    private readonly ushort[] _from, _to;

    private MapPlan(int dungeon)
    {
        Dungeon = dungeon;
        var messaging = Type("Triforge.ZeldaGame.Messaging");
        T Table<T>(string name) => (T)messaging.GetField(name, Any).GetValue(null);
        int floors = Table<ushort[]>("kDungMap_Tab5")[dungeon], below = floors & 15, count = below + (floors >> 4 & 15);
        var layout = Game.Data.Assets.DungeonFloorLayout((DungeonId)dungeon);
        var quarters = Table<ushort[]>("kDungMap_Tab23");
        var tiles = Bytes(Type("Triforge.ZeldaGame.Assets").GetMethod("kDungMap_Tiles", Any).Invoke(null, new object[] { dungeon }));
        int next = 0;
        for (int f = 0; f < count; f++)
        {
            var rooms = new List<MapRoom>();
            for (int i = 0; i < FloorRooms; i++)
            {
                int room = layout[f * FloorRooms + i];
                if (room == NoRoom)
                    continue;
                int tile = tiles[next++];
                rooms.Add(new(room, i % Side, i / Side, Enumerable.Range(0, 4).Where(q => quarters[tile * 4 + q] != BlankTile).Sum(q => 8 >> q)));
            }
            if (rooms.Count == 0)
                continue;
            int level = f - below;
            Floors.Insert(0, new(level >= 0 ? $"{level + 1}F" : $"B{-level}", rooms));
        }
        var all = Floors.SelectMany(f => f.Rooms).ToList();
        (Column, Row) = (all.Min(r => r.X), all.Min(r => r.Y));
        (Width, Height) = (all.Max(r => r.X) - Column + 1, all.Max(r => r.Y) - Row + 1);
        int mark = Table<short[]>("kDungMap_Tab37")[dungeon], boss = Table<ushort[]>("kDungMap_Tab25")[dungeon];
        if (mark >= 0 && all.Exists(r => r.Room == boss))
            (Boss, BossX, BossY) = (boss, (mark >> 8) * 32 + 128, (mark & 0xff) * 32 + 128);
        (_from, _to) = (Table<ushort[]>("kDungMap_Tab21"), Table<ushort[]>("kDungMap_Tab22"));
    }

    /// <summary>The room Link is shown in for one that is not on the map itself.</summary>
    public int Shown(int room) => Array.IndexOf(_from, (ushort)room) is var i and >= 0 ? _to[i] : room;

    public int FloorOf(int room) => Floors.FindIndex(f => f.Rooms.Exists(r => r.Room == room));

    private static readonly Dictionary<int, MapPlan> s_known = new();

    /// <summary>A dungeon's, null when it has none (a hack's: its data still holds the game's own, of other rooms) or this version of the game has it otherwise.</summary>
    public static MapPlan Of(int dungeon, Action<string> log)
    {
        if (dungeon < 0 || dungeon >= Dungeons || Hack.On)
            return null;
        if (s_known.TryGetValue(dungeon, out var known))
            return known;
        MapPlan plan = null;
        try
        {
            plan = new MapPlan(dungeon);
        }
        catch (Exception e) when (e is NullReferenceException or TargetInvocationException or InvalidCastException or IndexOutOfRangeException or InvalidOperationException)
        {
            log("no HD map: " + e.Message);
        }
        return s_known[dungeon] = plan;
    }

    // (Not in the modding API.)
    private static Type Type(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);

    private static byte[] Bytes(object block)
    {
        object Field(string name) => block.GetType().GetField(name).GetValue(block);
        return ((byte[])Field("ptr")).AsSpan((int)Field("offset"), (int)Field("size")).ToArray();
    }
}
