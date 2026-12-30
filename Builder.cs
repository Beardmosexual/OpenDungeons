using Triforge.Api;

namespace OpenInteriors;

/// <summary>Makes the floors' copies from the player's own game, joins them and leads the game's ways in and out to them.</summary>
public sealed class Builder
{
    private const int GameRooms = 0x128;

    // The copy of each of the game's rooms that is joined.
    private readonly Dictionary<int, int> _copies = new();

    /// <summary>The copy of a room of the game, the room itself when it is not joined.</summary>
    public int Now(int room) => _copies.TryGetValue(room, out int copy) ? copy : room;

    public Builder(List<FloorMap> maps)
    {
        foreach (var map in maps)
            foreach (int room in map.Plan.Rooms)
                _copies[room] = map.Copy(room);
        foreach (var map in maps)
            Join(map, map.Plan.Rooms.ToDictionary(r => r, r => Hack.Played(Game.World.Rooms[(RoomId)r].Original)));

        var rooms = Game.World.Rooms;
        foreach (var entrance in Game.World.Entrances)
            entrance.Room = (RoomId)Now((int)entrance.Room);
        // Stairs and holes of the game's other rooms.
        foreach (int r in Enumerable.Range(0, GameRooms).Where(r => !_copies.ContainsKey(r)))
        {
            var room = rooms[(RoomId)r];
            var d = room.Definition;
            bool changed = false;
            if (Into(r, (int)d.HoleDestination) is { } hole)
                (d.HoleDestination, changed) = (hole, true);
            for (int i = 0; i < 4; i++)
                if (Into(r, (int)d.StairDestination(i)) is { } to)
                {
                    d.SetStairDestination(i, to);
                    changed = true;
                }
            if (changed)
                room.Set(d);
        }
        Rename();
    }

    private void Join(FloorMap map, Dictionary<int, RoomDefinition> made)
    {
        var rooms = Game.World.Rooms;
        var plan = map.Plan;
        Fill(map, made);
        foreach (int room in plan.Rooms)
            if (Game.World.Exits.Find((RoomId)room) is { } exit)
                rooms[(RoomId)map.Copy(room)].Exit = exit;
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                int id = map.Head + x + y * 16;
                if (map.Original(id) >= 0)
                    continue;
                var blank = new RoomDefinition { Background = map.Background };
                blank.CopyLookFrom(made[plan.Rooms[0]]);
                rooms[(RoomId)id].Set(blank);
            }
        rooms.SetBigRoom((RoomId)map.Head, map.Width, map.Height);
    }

    // What other mods put in the game's room (tiles, looks, puzzles) shows in its copy too: a Triforge newer than the one this is built for.
    private static readonly System.Reflection.PropertyInfo Shows = typeof(Room).GetProperty("ShowsWhatIsPutIn");

    private static void Show(Room copy, int room) => Shows?.SetValue(copy, (RoomId?)room);

    /// <summary>Makes a floor's copies again from its rooms as they are now: another mod has put other things in them.</summary>
    public void Renew(FloorMap map)
    {
        var made = map.Plan.Rooms.ToDictionary(r => r, r => Hack.Played(Game.World.Rooms[(RoomId)r].Definition));
        foreach (var (room, d) in made)
            map.Sprites[room] = d.Sprites.ToArray();
        Fill(map, made);
    }

    private void Fill(FloorMap map, Dictionary<int, RoomDefinition> made)
    {
        var rooms = Game.World.Rooms;
        // One look for the floor.
        var background = map.Background;
        int pictures = Floors.Shared(made.Values.Select(d => (int)d.SpriteGraphics));
        map.Mixed = pictures < 0;
        if (map.Mixed)   // the one most of its rooms have: Wardrobe sees to the others' enemies
            pictures = made.Values.GroupBy(d => (int)d.SpriteGraphics).OrderByDescending(g => g.Count()).First().Key;
        foreach (var (room, d) in made)
        {
            d.SpriteGraphics = pictures;
            d.Background = background;
            if (map.Rules[room].Wall != null)
                d.Collision = RoomCollision.One;
            if (map.Rules[room].Unseen)
                d.Effect = RoomEffect.None;
            d.LightsOut = false;   // the mod draws the dark itself (Shade)
            // The mod gives a room its own tags once Link is in (Doors). Until then every sprite is marked as no enemy, so this one
            // opens its shutters, and has the game make each room the current one once as the floor comes in: its tiles are seen then.
            if (RoomRules.IsForLoading((int)d.Tag1))
                d.Tag2 = RoomTag.ClearRoomToOpen;
            else
            {
                d.Tag1 = RoomTag.ClearRoomToOpen;
                if (!RoomRules.IsForLoading((int)d.Tag2))
                    d.Tag2 = RoomTag.None;
            }
            d.HoleDestination = Lead(room, (int)d.HoleDestination);
            for (int i = 0; i < 4; i++)
                d.SetStairDestination(i, Lead(room, (int)d.StairDestination(i)));
            KeepLowerLayer(room, map.Copy(room), d);
            rooms[(RoomId)map.Copy(room)].Set(d);
            Show(rooms[(RoomId)map.Copy(room)], room);
        }
    }

    // The game's lists of rooms by their number: where who follows Link speaks, where a pit hurts and does not drop him.
    private void Rename()
    {
        var talk = Game.Data.Tables.Get<ushort>("kTagalong_IndoorRooms");
        for (int i = 0; i < talk.Length; i++)
            talk[i] = (ushort)Now(talk[i]);
        const string Pits = "kDungeonPitsHurtPlayer";
        var pits = Game.Data.Assets.Get(Pits);
        for (int i = 0; i + 1 < pits.Length; i += 2)
        {
            int copy = Now(pits[i] | pits[i + 1] << 8);
            (pits[i], pits[i + 1]) = ((byte)copy, (byte)(copy >> 8));
        }
        Game.Data.Assets.Replace(Pits, pits);
    }

    // The game keeps the low byte of a destination: it is in the half of the rooms the way starts from.
    private static int Full(int from, int destination) => destination > 0xff ? destination : from & 0x100 | destination;

    private RoomId? Into(int from, int destination)
    {
        int to = Full(from, destination);
        return (to & 0xff) != 0 && _copies.TryGetValue(to, out int copy) ? (RoomId)copy : null;
    }

    // Out of a copy. A room below 0x100 is written with a bit above the bank's byte: without a bank a destination would
    // be read as one of the copies'.
    private RoomId Lead(int from, int destination)
    {
        if (Into(from, destination) is { } copy)
            return copy;
        int to = Full(from, destination);
        return (RoomId)(to < 0x100 ? 0x10000 | to : to);
    }

    // A room made by a mod has its pushable blocks and torches on the upper layer only. One with some below keeps the game's
    // own lists of them, each a word for the room and one for the tile, led to the copy.
    private static void KeepLowerLayer(int room, int copy, RoomDefinition d)
    {
        const int Tiles = 64;
        var assets = Game.Data.Assets;
        if (d.Blocks.Any(b => b.Y >= Tiles))
        {
            var list = assets.Get("kMovableBlockDataInit");
            for (int i = 0; i + 3 < list.Length; i += 4)
                Point(list, i, room, copy);
            assets.Replace("kMovableBlockDataInit", list);
            d.Blocks.Clear();
        }
        if (d.Torches.Any(t => t.Y >= Tiles))
        {
            var list = assets.Get("kTorchDataInit");
            for (int i = 0; i + 1 < list.Length; i += 2)
            {
                Point(list, i, room, copy);
                while ((i += 2) + 1 < list.Length && (list[i] & list[i + 1]) != 0xff) { }
            }
            assets.Replace("kTorchDataInit", list);
            d.Torches.Clear();
        }
    }

    private static void Point(byte[] list, int at, int room, int copy)
    {
        if ((list[at] | list[at + 1] << 8) == room)
            (list[at], list[at + 1]) = ((byte)copy, (byte)(copy >> 8));
    }
}
