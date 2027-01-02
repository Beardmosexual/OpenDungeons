using Triforge.Api;

namespace OpenInteriors;

/// <summary>A face of a shutter: its slot, its way (null when it leads off the joined floor), its place, the zone it faces.</summary>
public readonly record struct Shutter(int Slot, Doorway Way, int X, int Y, int Faces);

/// <summary>
/// Shutters and locks. The game shuts a room's shutters once Link is in and opens them for him to come in, between two
/// rooms; here there is no "between", so the mod does it: up while he stands in a doorway, down once he is out of it, up
/// for good once the room is won. A lock has a face in each of its rooms: the far one is opened as Link gets to it.
/// </summary>
public sealed class Doors
{
    private readonly Action<string> _log;
    private readonly HashSet<int> _won = new(), _chestShown = new();
    // Tags the game is done with (a chest shown, a wall blown up), by room: not to be given back.
    private readonly HashSet<(int Room, int Slot)> _spent = new();
    private readonly HashSet<int> _met = new();
    // (Zones, by their index.) The one whose shutters the mod has put in place, the one whose room's own tags are back, frames before a far face is tried again.
    private int _down = -1, _inside = -1, _wait;

    public Doors(Action<string> log) => _log = log;

    public void Clear()
    {
        _won.Clear();
        _chestShown.Clear();
        _spent.Clear();
        _met.Clear();
        _down = _inside = _given = -1;
        _wait = _stuck = 0;
        _quick = _quiet = _own = false;
        _hidden.Clear();
    }

    /// <summary>What is won, for a state.</summary>
    public int[] Save() => _won.Concat(_chestShown.Select(r => -1 - r)).Concat(_spent.Select(s => Spent + s.Room * 2 + s.Slot)).ToArray();

    private const int Spent = 1 << 20;

    /// <summary>What is under way, for a state too.</summary>
    public int[] SaveNow() => new[] { _down, _inside, _wait, _given, _stuck, (_quick ? 1 : 0) | (_quiet ? 2 : 0) | (_own ? 4 : 0), _hiddenRoom }
        .Concat(_hidden.SelectMany(h => new[] { h.Slot, h.Type })).ToArray();

    public void Restore(int[] saved, int[] now)
    {
        Clear();
        if (now is { Length: >= 7 })
        {
            (_down, _inside, _wait, _given, _stuck, _hiddenRoom) = (now[0], now[1], now[2], now[3], now[4], now[6]);
            (_quick, _quiet, _own) = ((now[5] & 1) != 0, (now[5] & 2) != 0, (now[5] & 4) != 0);
            for (int i = 7; i + 1 < now.Length; i += 2)
                _hidden.Add((now[i], (ushort)now[i + 1]));
        }
        foreach (int v in saved ?? Array.Empty<int>())
            if (v < 0) _chestShown.Add(-1 - v); else if (v >= Spent) _spent.Add((v - Spent >> 1, v & 1)); else _won.Add(v);
    }

    /// <summary>A way whose shutters go down behind Link once he is through it into a zone.</summary>
    public bool ShutsBehind(FloorMap map, Doorway way, Zone into, Enemies enemies)
    {
        var rules = map.Rules[into.Room];
        return way.Shutters.Contains(into.Index) && !_won.Contains(into.Index)
            && !(rules.Fight(into) is { } fight && enemies.Left(into, fight) == 0);
    }

    // The game's door places (byte offsets in the tile map), by side then place.
    private static readonly ushort[][] Places =
    {
        new ushort[] { 0x21c, 0x23c, 0x25c, 0x39c, 0x3bc, 0x3dc, 0x121c, 0x123c, 0x125c, 0x139c, 0x13bc, 0x13dc },
        new ushort[] { 0xd1c, 0xd3c, 0xd5c, 0xb9c, 0xbbc, 0xbdc, 0x1d1c, 0x1d3c, 0x1d5c, 0x1b9c, 0x1bbc, 0x1bdc },
        new ushort[] { 0x784, 0xf84, 0x1784, 0x78a, 0xf8a, 0x178a, 0x7c4, 0xfc4, 0x17c4, 0x7ca, 0xfca, 0x17ca },
        new ushort[] { 0x7b4, 0xfb4, 0x17b4, 0x7ae, 0xfae, 0x17ae, 0x7f4, 0xff4, 0x17f4, 0x7ee, 0xfee, 0x17ee },
    };

    /// <summary>The tiles a door's opening takes, from it to the line its wall is on.</summary>
    public static IEnumerable<int> Tiles(int side, int place)
    {
        const int Wide = 4, Side = 64, Half = 32;
        int at = Places[side][place] / 2, x = at % Side, y = at / Side;
        int back = side is 0 or 2 ? (side == 0 ? y : x) / Half * Half : ((side == 1 ? y : x) / Half + 1) * Half - 1;
        for (int a = Math.Min(back, side < 2 ? y : x); a <= Math.Max(back, (side < 2 ? y : x) + Wide - 1); a++)
            for (int b = 0; b < Wide; b++)
                yield return side < 2 ? a * Side + x + b : (y + b) * Side + a;
    }

    /// <summary>The tiles a door itself is drawn in, and those of the one the game draws with it across the middle of a room: one in the
    /// top or left wall of a lower or right part has its other face in the part beside.</summary>
    public static IEnumerable<int> WithTwin(int side, int place) =>
        side is 0 or 2 && place is >= 6 and <= 8 ? Drawn(side, place).Concat(Drawn(side + 1, place - 6)) : Drawn(side, place);

    /// <summary>The tiles a door itself is drawn in, in its wall.</summary>
    public static IEnumerable<int> Drawn(int side, int place)
    {
        const int Wide = 4, Deep = 3, Side = 64;
        int at = Places[side][place] / 2, first = side is 1 or 3 ? 1 : 0;
        for (int a = first; a < first + Deep; a++)
            for (int b = 0; b < Wide; b++)
                yield return side < 2 ? at + a * Side + b : at + b * Side + a;
    }

    /// <summary>Where a door is drawn in a zone's wall: its back and its mouth, from the line between the zones.</summary>
    public static (int Back, int Mouth) Opening(FloorMap map, Doorway way, Zone zone)
    {
        const int Thick = 24;
        bool first = zone.Index == way.A;
        foreach (var face in way.Faces)
        {
            if (face.Room != zone.Room || face.Side is 1 or 3 != first || face.Side < 2 != way.Vertical)
                continue;
            int at = Places[face.Side][face.Position] / 2;
            int line = way.Vertical ? way.Y - map.RoomY(zone.Room) : way.X - map.RoomX(zone.Room);
            int start = (way.Vertical ? at / 64 : at % 64) * 8;
            return first ? (line - start - Thick, line - start) : (start - line, start - line + Thick);
        }
        return way.Outer ? (Thick, Thick * 2) : (0, Thick);
    }

    /// <summary>The locks of the room the game has loaded: those open now.</summary>
    public static IEnumerable<Doorway> OpenLocks(FloorMap map, int room)
    {
        var m = Game.Memory;
        foreach (var way in map.Doorways)
            if (way.Blast)
            {
                if (map.Zones[way.A].Room == room && Enumerable.Range(0, 16).Any(i => m.Get_dung_door_tilemap_address(i) != 0
                    && FloorMap.IsBlast(m.Get_door_type_and_slot(i) & 0xfe) && (m.dung_door_opened_incl_adjacent & 0x8000 >> i) != 0))
                    yield return way;
            }
            else if (way.Lock)
                foreach (var face in way.Faces)
                    if (face.Room == room)
                        for (int i = 0; i < 16; i++)
                            if ((m.Get_dung_door_tilemap_address(i) & 0x1fff) == Places[face.Side][face.Position]
                                && (m.Get_dung_door_direction(i) & 3) == face.Side
                                && FloorMap.IsLock(m.Get_door_type_and_slot(i) & 0xfe)
                                && (m.dung_door_opened_incl_adjacent & 0x8000 >> i) != 0)
                                yield return way;
    }

    /// <summary>The shutters of the room the game has loaded, each with its way and the zone it faces.</summary>
    public static IEnumerable<Shutter> Shutters(FloorMap map, int room)
    {
        var m = Game.Memory;
        for (int i = 0; i < 16; i++)
        {
            int at = m.Get_dung_door_tilemap_address(i) & 0x1fff, side = m.Get_dung_door_direction(i) & 3;
            if (at == 0 || !Moves(i))
                continue;
            int place = Array.IndexOf(Places[side], (ushort)at);
            if (place < 0)
                continue;
            var (way, x, y, faces) = map.DoorAt(room, side, place);
            yield return new Shutter(i, way, x, y, faces);
        }
    }

    /// <summary>The faces of a lock the loaded room has: slot and place in the tile map.</summary>
    public static IEnumerable<(int Slot, int At)> Locks(FloorMap map, int room, Doorway way)
    {
        var m = Game.Memory;
        for (int i = 0; i < 16; i++)
        {
            int at = m.Get_dung_door_tilemap_address(i), side = m.Get_dung_door_direction(i) & 3, place = Array.IndexOf(Places[side], (ushort)(at & 0x1fff));
            if (at != 0 && place >= 0 && FloorMap.IsLock(m.Get_door_type_and_slot(i) & 0xfe) && map.DoorAt(room, side, place).Way == way)
                yield return (i, at);
        }
    }

    /// <summary>Whether a door of the loaded room is shut, by its own tiles.</summary>
    public static bool IsDown(int slot)
    {
        var m = Game.Memory;
        return (m.dung_bg2_attr_table[(m.Get_dung_door_tilemap_address(slot) >> 1) + 65] & 0xf0) == 0xf0;
    }

    // A door that shuts behind Link for good (0x48, 0x4a) has two faces: a plain one and a shutter. In a room made by a mod
    // the game draws both open, but on the upper level only, and that is where their way through is too: Link is stopped by
    // the wall under it, and a shutter that goes down is not seen. Here they are put as in the game's own rooms: on the
    // lower level, with what is over Link in them left on the upper one. The game's are all in side walls; a hack has them
    // in the others too (see MendTrap).
    private static void MendTraps(Painter painter)
    {
        const int Plain = 0x40, Shutter = 0x44, Lower = 0x2000, Long = 8, Side = 64, Half = 32, Wide = 3, High = 4;
        const int Over = 0x2000;
        const byte Through = 0x85;
        var m = Game.Memory;
        for (int i = 0; i < 16; i++)
        {
            int at = m.Get_dung_door_tilemap_address(i), side = m.Get_dung_door_direction(i) & 3;
            if (at == 0 || (at & Lower) != 0 || (m.Get_door_type_and_slot(i) & 0xfe) is not (Plain or Shutter))
                continue;
            m.Set_dung_door_tilemap_address(i, (ushort)(at | Lower));
            // Open, as they are drawn: the shutter goes down as any other.
            m.dung_door_opened_incl_adjacent |= (ushort)(0x8000 >> i);
            if (side < 2)
            {
                MendTrap(painter, at / 2, side == 0);
                continue;
            }
            int corner = at / 2, start = corner / Half * Half, from = side == 2 ? start : corner + 1;
            for (int row = 1; row <= 2; row++)
                for (int x = 0; x < Long; x++)
                    m.dung_bg2_attr_table[Painter.Level + from + row * Side + x] = Through;
            int first = side == 2 ? corner : corner + 1, last = first + Wide - 1, outer = side == 2 ? first : last;
            for (int row = 0; row < High; row++)
            {
                for (int x = first; x <= last; x++)
                    if (x != outer)
                    {
                        int cell = x + row * Side;
                        painter.Set(Painter.Level + cell, Painter.Get(cell));
                        painter.Set(cell, Painter.Nothing);
                    }
                // The wall from there on to the line is over him.
                for (int x = side == 2 ? start : outer; x <= (side == 2 ? outer : start + Half - 1); x++)
                    painter.Set(x + row * Side, (ushort)(Painter.Get(x + row * Side) | Over));
            }
        }
    }

    // A way between two rooms may be a door on the upper level in one and on the lower in the other. The game takes Link through
    // such a wall between two rooms, on the level he is on; on a joined floor he has to walk, and the far door is wall to him.
    // So the wall of either level is open in the door's place while he comes through, and shut again once he is in the room, as
    // in the game: from there it lets him through on the door's own level only, and only while the door is open.
    private void MendLevels(FloorMap map, int room, bool open, bool inDoorway, int x, int y)
    {
        if (!Hack.On)
            return;   // the original game's few are all walked on the lower level
        if (!_lanes.TryGetValue((map, room), out var opened))
            _lanes[(map, room)] = opened = new HashSet<int>();
        var tiles = Game.Memory.dung_bg2_attr_table;
        foreach (var way in map.Doorways)
        {
            if (!way.Outer)
                continue;
            var own = way.Faces.FindAll(f => f.Room == room);
            if (own.Count == 0)
                own = way.Marked.FindAll(f => f.Room == room);
            if (own.Count == 0 || own.Exists(f => FloorMap.IsLock(f.Type) && !FloorMap.IsMark(f.Type)))
                continue;
            var face = own[0];
            // (Not shut while any of him is in it. Opened from inside too when the two doors are on different levels; else one on
            // the other level is none for him.)
            bool near = inDoorway || Math.Abs(way.X - x) < Reach && Math.Abs(way.Y - y) < Reach;
            bool opens = open || near && way.Faces.Exists(f => f.Lower) && way.Faces.Exists(f => !f.Lower);
            OpenLane(face, opened, opens, !opens && !near, i => tiles[i], (i, kind) => tiles[i] = kind);
            MendBeyond(map, room, way, Math.Abs(way.X - x) < Reach && Math.Abs(way.Y - y) < Reach);
        }
    }

    // The next room's part of the way is met before he is in that room: his feet reach over the line while the rest of him is not
    // across, and stop there if its wall goes up to the line.
    private void MendBeyond(FloorMap map, int room, Doorway way, bool opens)
    {
        const int Kinds = 0x12000;   // in a room's memory: how each of its tiles behaves
        var beyond = way.Faces.FindAll(f => f.Room != room);
        if (beyond.Count == 0)
            beyond = way.Marked.FindAll(f => f.Room != room);
        if (beyond.Count == 0 || beyond.Exists(f => FloorMap.IsLock(f.Type) && !FloorMap.IsMark(f.Type)))
            return;
        int next = beyond[0].Room, part = map.RoomY(next) / 512 * map.Width + map.RoomX(next) / 512;
        if (Pegs.Rooms is not { } rooms || part < 0 || part >= rooms.Length || rooms[part] is not { } memory)
            return;
        if (!_lanes.TryGetValue((map, next), out var opened))
            _lanes[(map, next)] = opened = new HashSet<int>();
        OpenLane(beyond[0], opened, opens, !opens, i => memory[Kinds + i], (i, kind) => memory[Kinds + i] = kind);
    }

    // Opens the walls in a door's lane, on both levels, or puts back those it opened.
    private static void OpenLane(Face face, HashSet<int> opened, bool opens, bool shuts, Func<int, byte> get, Action<int, byte> set)
    {
        const byte Wall = 1, Way = 0x80;
        foreach (int cell in Lane(face))
            for (int level = 0; level < 2; level++)
            {
                int at = cell + level * Painter.Level;
                byte through = (byte)(Way + (face.Side < 2 ? 0 : 1) + level * 4);
                if (opens && get(at) is >= 1 and <= 3)
                {
                    set(at, through);
                    opened.Add(at);
                }
                else if (shuts && opened.Remove(at) && get(at) == through)
                    set(at, Wall);
            }
    }

    // The walls MendLevels has open, by their tiles, for each room.
    private readonly Dictionary<(FloorMap Map, int Room), HashSet<int>> _lanes = new();

    // How near the line between two rooms he may still be in the wall.
    private const int Reach = 72;

    // For reports: what is in his way when he keeps walking against a way between two rooms and does not move. Once for each.
    private void TellStuck(FloorMap map, int room, Zone zone, int x, int y)
    {
        const int Long = 45, Beside = 12, Before = 48;
        var m = Game.Memory;
        int pad = m.joypad1H_last & 15;
        if (m.submodule_index != 0 || pad is not (1 or 2 or 4 or 8) || (x, y) != _stood)
        {
            _stood = (x, y);
            _pushed = 0;
            return;
        }
        if (++_pushed != Long)
            return;
        bool vertical = pad is 4 or 8;
        int sign = pad is 1 or 4 ? 1 : -1;
        var way = map.Doorways.Find(w => w.Outer && w.Vertical == vertical
            && Math.Abs(vertical ? w.X - x : w.Y - y) < Beside && sign * (vertical ? w.Y - y : w.X - x) is > -Before and < Before);
        if (way == null || !_told.Add((map, way)))
            return;
        string Faces(List<Face> faces) => string.Join(" ", faces.Select(f => $"{f.Room:x}:{f.Side}/{f.Position}/{f.Type:x}"));
        string Beyond(int level)
        {
            var others = way.Faces.Concat(way.Marked).Where(f => f.Room != room).ToList();
            if (others.Count == 0)
                return "?";
            var next = others[0];
            int part = map.RoomY(next.Room) / 512 * map.Width + map.RoomX(next.Room) / 512;
            return part >= 0 && Pegs.Rooms is { } rooms && part < rooms.Length && rooms[part] is { } memory
                ? string.Join(" ", Lane(next).Select(c => memory[0x12000 + c + level * Painter.Level].ToString("x"))) : "?";
        }
        string Tiles(int level) => string.Join(" ", way.Faces.Concat(way.Marked).Where(f => f.Room == room).Take(1).SelectMany(Lane)
            .Select(c => m.dung_bg2_attr_table[c + level * Painter.Level].ToString("x")));
        var rules = map.Rules[room];
        _log($"no way through at {way.X},{way.Y}: Link {x},{y} level {m.link_is_on_lower_level}, room {room:x} section {zone?.Section} of {zone?.Room:x}, "
            + $"doors {Faces(way.Faces)}, marked {Faces(way.Marked)}, tags {rules.Tag1:x} {rules.Tag2:x}, shutters {m.dung_flag_trapdoors_down}, "
            + $"upper {Tiles(0)}, lower {Tiles(1)}, beyond {Beyond(0)}, below {Beyond(1)}");
    }

    private (int X, int Y) _stood;
    private int _pushed;
    private readonly HashSet<(FloorMap, Doorway)> _told = new();

    // The way through an outer door, from the door's inner edge to the edge of the room, as wide as he is.
    private static IEnumerable<int> Lane(Face face)
    {
        const int Side = 64, Deep = 3;
        int corner = Places[face.Side][face.Position] / 2, column = corner % Side, row = corner / Side;
        bool vertical = face.Side < 2, far = face.Side is 1 or 3;
        int start = vertical ? row : column, across = (vertical ? column : row) + 1;
        for (int i = far ? start : 0; i < (far ? Side : start + Deep); i++)
            for (int k = across; k <= across + 1; k++)
                yield return vertical ? i * Side + k : k * Side + i;
    }

    // The same in a wall to the north or south: two rows of the door go down a level, the third is its arch, over Link.
    private static void MendTrap(Painter painter, int corner, bool north)
    {
        const int Side = 64, Wide = 4, Lane = 1, Rows = 64, Deep = 8, Arched = 7, Over = 0x2000, Number = 0x3ff;
        const byte Through = 0x84;
        int column = corner % Side, row = corner / Side, arch = north ? row : row + 3, away = north ? -1 : 1;
        for (int k = 1; k <= 2; k++)
            for (int x = 0; x < Wide; x++)
            {
                int cell = (row + k) * Side + column + x;
                painter.Set(Painter.Level + cell, Low(Painter.Get(cell)));
                painter.Set(cell, Painter.Nothing);
            }
        // The arch, and the wall from there on, are over him.
        for (int k = 0; k < Arched && arch + k * away is >= 0 and < Rows; k++)
            for (int x = 0; x < Wide; x++)
            {
                int cell = (arch + k * away) * Side + column + x;
                painter.Set(cell, (ushort)(Low(Painter.Get(cell)) | Over));
            }
        // The way through, half as long as the wall is thick.
        int first = north ? row + 2 : row + 1;
        for (int k = 0; k < Deep + (north ? 2 : 0) && first + k * away is >= 0 and < Rows; k++)
            for (int x = Lane; x <= Lane + 1; x++)
                Game.Memory.dung_bg2_attr_table[Painter.Level + (first + k * away) * Side + column + x] = Through;

        // The frame's tiles as the game has them for a door on the lower level.
        static ushort Low(ushort tile) => (ushort)(tile & ~Number | (tile & Number) switch { 0x18 => 0x0d, 0x88 => 0x2c, 0x89 => 0x2d, var other => other });
    }

    // The two kinds the game's shutters' move is for.
    private static bool Moves(int slot) => (Game.Memory.Get_door_type_and_slot(slot) & 0xfe) is 0x18 or 0x44;

    /// <summary>The shutters around the zone Link is in are where they belong: put down, or up for good.</summary>
    public bool AtRest(FloorMap map, Zone zone) =>
        Game.Memory.submodule_index == 0 && _hidden.Count == 0
        && (!map.Rules[zone.Room].HasShutters || _down == zone.Index || _won.Contains(zone.Index));

    /// <summary>
    /// Before a game frame with Link in control. <paramref name="room"/>: the room the game has loaded;
    /// <paramref name="zone"/>: where Link is; <paramref name="settled"/>: the floor's sprites are all there.
    /// </summary>
    public void Update(FloorMap map, int room, Zone zone, int x, int y, bool inDoorway, bool settled, Enemies enemies, Painter painter)
    {
        var m = Game.Memory;
        MendTraps(painter);
        MendLevels(map, room, zone == null || zone.Room != room || !settled, inDoorway, x, y);
        TellStuck(map, room, zone, x, y);
        if (MoveSecondFaces(room))
            return;
        if (_wait > 0)
            _wait--;
        else if (OpenFarFace(map, room, x, y))
        {
            _wait = 30;   // a door that will not open must not hold Link
            return;
        }
        if (zone == null || zone.Room != room || Game.Memory.main_module_index != 7)
            return;
        var rules = map.Rules[room];
        if (inDoorway)
        {
            // (The frame of a door on the lower level begins before the door does: one shut behind him stays so as he walks up to it.)
            const int Frame = 96;   // how far from the way a door's frame reaches, on the lower level
            // (Only a shutter of the part he is in: one that belongs to the far side is raised, or it would hold him here.)
            bool shutIn = _down == zone.Index && !_won.Contains(zone.Index)
                && map.Doorways.Any(w => w.Shutters.Contains(zone.Index)
                    && Math.Abs(w.Vertical ? w.Y - y : w.X - x) < Frame && Math.Abs(w.Vertical ? w.X - x : w.Y - y) < Frame / 3);
            if (rules.HasShutters && !shutIn)
                Raise(map, room, x, y);
            Spend(rules);
            SetTags(rules.HasShutters && !shutIn ? (byte)RoomTag.ClearRoomToOpen : (byte)0, 0);
            _inside = -1;
            if (!shutIn)
                _down = -1;
            return;
        }
        if (!settled)
        {
            SetTags(0, 0);
            return;
        }
        if (_inside != zone.Index)
        {
            Spend(rules);
            _inside = zone.Index;
            SetTags(_spent.Contains((room, 0)) ? (byte)0 : OwnTag(rules.Tag1), _spent.Contains((room, 1)) ? (byte)0 : OwnTag(rules.Tag2));
            _given = room;
        }
        KeepBlast(rules);
        if (rules.KillForChest != null && !_chestShown.Contains(room) && !_spent.Contains((room, rules.ChestTag)) && rules.KillForChest.Any(q => zone.Quarters.Contains(q))
            && enemies.Left(zone, rules.KillForChest) == 0)
        {
            // The game's own tag shows it, once it finds the room clear.
            _chestShown.Add(room);
            enemies.AllClear();
            m.Set_dung_hdr_tag(rules.ChestTag, rules.ChestTag == 0 ? rules.Tag1 : rules.Tag2);
            _log($"chest {room:x}");
        }
        if (!rules.HasShutters)
            return;
        // Each part of a room has its own fight or switch, as in the game: going from one to the other shuts them again.
        var fight = rules.Fight(zone);
        if (fight != null && !_won.Contains(zone.Index) && enemies.Left(zone, fight) == 0)
        {
            _won.Add(zone.Index);
            _log($"won {room:x} section {zone.Section}");
            _down = zone.Index;
            Open(map, room, zone.Index);
            return;
        }
        if (_down != zone.Index)
        {
            _down = zone.Index;
            if (_won.Contains(zone.Index))
                Open(map, room, zone.Index);
            else
                Lower(map, room, zone, x, y);
        }
        else if (fight == null)
        {
            // Its own switch, torches or block work the shutters: won as they stand.
            if (m.dung_flag_trapdoors_down == 0) _won.Add(zone.Index); else _won.Remove(zone.Index);
        }
    }

    /// <summary>A zone's enemies are back: its fight is to be won again.</summary>
    public void Forget(FloorMap map, int zone)
    {
        var z = map.Zones[zone];
        if (map.Rules[z.Room].Fight(z) != null && _won.Remove(zone) && _down == zone)
            _down = -1;
    }

    /// <summary>A floor that was up already in a state: its rooms' tags are not as the game loads them.</summary>
    public void MetAll(FloorMap map) => _met.UnionWith(map.Plan.Rooms);

    /// <summary>
    /// A room as the game has just loaded it: it has taken away the tag of a chest already shown, of a wall already blown up.
    /// <paramref name="there"/>: such a tag is still there.
    /// </summary>
    public void Meet(FloorMap map, int room, bool there = false)
    {
        if (!_met.Add(room) || there)
            return;
        var rules = map.Rules[room];
        for (int k = 0; k < 2; k++)
            if (RoomRules.IsForLoading(k == 0 ? rules.Tag1 : rules.Tag2) && Game.Memory.Get_dung_hdr_tag(k) == 0)
                _spent.Add((room, k));
    }

    /// <summary>
    /// A room of the floor the game has made the current one while Link is in another: its chest for enemies beaten must not
    /// show, for the game looks at the enemies around Link, and as a floor comes in there are none. Update shows it.
    /// </summary>
    public void Hold(FloorMap map, int room)
    {
        if (_chestShown.Contains(room))
            return;
        for (int k = 0; k < 2; k++)
            if (Game.Memory.Get_dung_hdr_tag(k) is >= 0x29 and <= 0x32)
            {
                Meet(map, room, true);
                Game.Memory.Set_dung_hdr_tag(k, 0);
            }
    }

    // Frames a wall to blow up has stood with nothing there to blow it up.
    private int _stuck;

    // A wall that a lever or a switch blows up is done with when it is gone, whatever became of the tag that does it:
    // while it stands its tag is there, or the lever would do nothing for good.
    private void KeepBlast(RoomRules rules)
    {
        const int Wait = 60;
        var m = Game.Memory;
        for (int k = 0; k < 2; k++)
        {
            byte tag = k == 0 ? rules.Tag1 : rules.Tag2;
            if (tag is not (0x20 or 0x25 or 0x28))
                continue;
            int wall = Enumerable.Range(0, 16).FirstOrDefault(i => m.Get_dung_door_tilemap_address(i) != 0 && (m.Get_door_type_and_slot(i) & 0xfe) == 0x30, -1);
            // (The game takes the tag as the blast begins, and notes the wall as open during it.)
            bool stands = wall >= 0 && (m.dung_door_opened & 0x8000 >> wall) == 0 && m.Get_dung_hdr_tag(k) == 0 && m.dung_unk_blast_walls_2 == 0;
            _stuck = stands ? _stuck + 1 : 0;
            if (_stuck < Wait)
                return;
            _stuck = 0;
            _spent.Remove((rules.Room, k));
            m.Set_dung_hdr_tag(k, tag);
            _log($"wall to blow up in {rules.Room:x}: its tag is back");
            return;
        }
    }

    // The room whose own tags are in.
    private int _given = -1;

    // Link leaves a part of a room whose tags were in: those the game has taken away in the meantime are done with.
    private void Spend(RoomRules rules)
    {
        if (_given == rules.Room)
            for (int k = 0; k < 2; k++)
                if (OwnTag(k == 0 ? rules.Tag1 : rules.Tag2) != 0 && Game.Memory.Get_dung_hdr_tag(k) == 0)
                    _spent.Add((rules.Room, k));
        _given = -1;
    }

    // A "beat them all" tag is the mod's to run; any other is the game's.
    private static byte OwnTag(byte tag) => tag is >= 1 and <= 10 or >= 41 and <= 50 || IsWork(tag) ? (byte)0 : tag;

    // So are walls that move and water that comes and goes: see Works.
    private static bool IsWork(byte tag) => (RoomTag)tag is RoomTag.SecretWallRight or RoomTag.SecretWallLeft or RoomTag.TurnOnWater or RoomTag.TurnOffWater;

    // The shutters' move under way is the mod's: no need to see each step, nor always to hear it.
    private bool _quick, _quiet;
    // The move under way is one the mod made, its doors chosen already.
    private bool _own;

    /// <summary>
    /// After a game frame: a move of the shutters that only makes way takes three frames, not sixteen.
    /// When the room's own switch or torches start a move, only the shutters around Link's part take it.
    /// <paramref name="unseen"/>: the game has loaded a room Link is not in (its shutters go up as the floor comes in).
    /// </summary>
    public void Hurry(FloorMap map, int room, int zone, bool unseen)
    {
        var m = Game.Memory;
        if (m.submodule_index != 5)
        {
            _quick = _quiet = _own = false;
            return;
        }
        // Nothing to move: the room was only to be seen. Link is not held for it.
        if (unseen && !map.Rules[room].HasShutters && m.dung_flag_trapdoors_down == 0)
        {
            m.submodule_index = 0;
            Hush.Shutters();
            return;
        }
        if (!unseen && !_own)
            Choose(map, room, Around(map, room, zone));
        bool opening = unseen && m.dung_flag_trapdoors_down == 0;
        if (!_quick && !opening)
            return;
        // The doors change at step 8 and the game goes on at step 16.
        m.door_animation_step_indicator = (ushort)(m.door_animation_step_indicator < 8 ? 7 : 15);
        if (_quiet || opening)
            Hush.Shutters();
    }

    // Doors kept out of a move: the game moves a room's shutters all together, so the others are no shutters meanwhile.
    private readonly List<(int Slot, ushort Type)> _hidden = new();
    private int _hiddenRoom = -1;

    private void Hide(int room, int slot)
    {
        var m = Game.Memory;
        _hiddenRoom = room;
        _hidden.Add((slot, m.Get_door_type_and_slot(slot)));
        m.Set_door_type_and_slot(slot, (ushort)(slot << 8));
    }

    private void Choose(FloorMap map, int room, Func<Shutter, bool> moves)
    {
        _own = true;
        foreach (var shutter in Shutters(map, room).ToList())
            if (!moves(shutter))
                Hide(room, shutter.Slot);
    }

    // A shutter between two parts of one room has two faces and one open mark. The game moves the first face, marks the
    // door, then takes the second for done: it stays as it was, and Link is stopped at it. So the second gets a move of its
    // own, the first kept out of it.
    private bool MoveSecondFaces(int room)
    {
        var m = Game.Memory;
        if (_hidden.Count != 0)
        {
            if (_hiddenRoom != room)
                return false;
            foreach (var (slot, type) in _hidden)
                m.Set_door_type_and_slot(slot, type);
            _hidden.Clear();
        }
        bool down = m.dung_flag_trapdoors_down != 0;
        var late = new List<int>();
        for (int first = 0; first < 16; first++)
        {
            int second = SecondFace(first);
            if (second < 0)
                continue;
            int bit = 0x8000 >> first, tile = (m.Get_dung_door_tilemap_address(second) >> 1) + 65;
            bool open = (m.dung_door_opened_incl_adjacent & bit) != 0, shut = (m.dung_bg2_attr_table[tile] & 0xf0) == 0xf0;
            if (open != shut || open == down)
                continue;   // as it should be, or not at rest
            late.Add(second);
            m.dung_door_opened_incl_adjacent ^= (ushort)bit;
        }
        if (late.Count == 0)
            return false;
        for (int i = 0; i < 16; i++)
            if (Moves(i) && !late.Contains(i))
                Hide(room, i);
        Move(7);
        _quick = _quiet = _own = true;
        return true;
    }

    // The slot of the other face of a shutter through an inner wall, when this one is the first; -1 for none.
    private static int SecondFace(int first)
    {
        var m = Game.Memory;
        if (m.Get_dung_door_tilemap_address(first) == 0 || !FloorMap.IsShutter(m.Get_door_type_and_slot(first) & 0xfe))
            return -1;
        int at = m.Get_dung_door_tilemap_address(first), side = m.Get_dung_door_direction(first) & 3, place = Array.IndexOf(Places[side], (ushort)(at & 0x1fff));
        bool inner = side is 0 or 2 ? place >= 6 : place is >= 0 and < 6;
        if (!inner)
            return -1;
        int other = Places[side ^ 1][place >= 6 ? place - 6 : place + 6] | at & 0x2000;   // on its own level
        for (int i = first + 1; i < 16; i++)
            if (m.Get_dung_door_tilemap_address(i) == other && (m.Get_dung_door_direction(i) & 3) == (side ^ 1)
                && FloorMap.IsShutter(m.Get_door_type_and_slot(i) & 0xfe))
                return i;
        return -1;
    }

    private static void Move(int step)
    {
        var m = Game.Memory;
        m.dung_cur_door_pos = 0;
        m.door_animation_step_indicator = (ushort)step;
        m.submodule_index = 5;
    }

    private static void SetTags(byte first, byte second)
    {
        Game.Memory.Set_dung_hdr_tag(0, first);
        Game.Memory.Set_dung_hdr_tag(1, second);
    }

    // The ways with a shutter that faces a zone.
    private static Func<Shutter, bool> Around(FloorMap map, int room, int zone)
    {
        var places = Shutters(map, room).Where(s => s.Faces == zone).Select(s => (s.X, s.Y)).ToHashSet();
        return s => places.Contains((s.X, s.Y));
    }

    private static bool Any(FloorMap map, int room, bool down, Func<Shutter, bool> which)
    {
        foreach (var shutter in Shutters(map, room))
            if (which(shutter) && IsDown(shutter.Slot) == down)
                return true;
        return false;
    }

    // The shutters around a zone go down as Link comes in.
    private void Lower(FloorMap map, int room, Zone zone, int x, int y)
    {
        var around = Around(map, room, zone.Index);
        bool move = Any(map, room, false, around);
        Game.Memory.dung_flag_trapdoors_down = 1;
        if (!move)
            return;
        // With no fight in it, one that is nowhere near, or on the level above him, takes none of his time.
        const int Close = 160;
        bool far = map.Rules[room].Fight(zone) == null && (Game.Memory.link_is_on_lower_level != 0 || !Shutters(map, room).Any(s => around(s) && Math.Abs(s.X - x) < Close && Math.Abs(s.Y - y) < Close));
        Choose(map, room, around);
        Move(far ? 7 : 0);
        _quick = _quiet = far;
        _log($"shutters down {room:x} section {zone.Section}");
    }

    // The shutters around a zone go up, the game's own way.
    private void Open(FloorMap map, int room, int zone)
    {
        var around = Around(map, room, zone);
        var m = Game.Memory;
        if (!Any(map, room, true, around))
        {
            m.dung_flag_trapdoors_down = 0;
            return;
        }
        m.dung_flag_trapdoors_down = 1;
        Choose(map, room, around);
        Game.World.Rooms.OpenShutters();
    }

    // The way Link goes through, at once, as the game does it between two rooms. The room's others with it: in the game a room
    // left is loaded anew, its shutters up. One that stayed down would hold him when he comes round to it from the other side.
    private void Raise(FloorMap map, int room, int x, int y)
    {
        bool all = Any(map, room, true, _ => true);
        Game.Memory.dung_flag_trapdoors_down = 0;
        if (!all)
            return;
        bool near = Any(map, room, true, s => Doorway.Near(s.X, s.Y, x, y));
        Choose(map, room, _ => true);
        Move(7);
        _quick = true;
        _quiet |= !near;
    }

    private static readonly int[] FrontX = { 0, 0, -1, 17 }, FrontY = { -1, 24, 8, 8 }, Second = { 2, 2, 0x80, 0x80 };

    // Link in a doorway against a closed door from behind: he came through its other face, so it opens.
    private bool OpenFarFace(FloorMap map, int room, int x, int y)
    {
        var m = Game.Memory;
        int way = m.link_direction_facing >> 1 & 3;
        // The tiles are looked at by their place in a room: they must be those of the one he is in, or is stepping into.
        int px = x - 8 + FrontX[way] - map.RoomX(room), py = y - 12 + FrontY[way] - map.RoomY(room);
        if (px < 0 || py < 0 || px >= 512 || py >= 512)
            return false;
        int at = (Game.Link.Y + FrontY[way] & 0x1f8) << 3 | (Game.Link.X + FrontX[way] & 0x1f8) >> 3
                 | (m.link_is_on_lower_level != 0 ? 0x1000 : 0);
        if ((m.dung_bg2_attr_table[at] & 0xf0) != 0xf0 && (m.dung_bg2_attr_table[at += Second[way]] & 0xf0) != 0xf0)
            return false;
        int slot = m.dung_bg2_attr_table[at] & 15, type = m.Get_door_type_and_slot(slot) & 0xfe;
        if ((m.Get_dung_door_direction(slot) & 3 ^ 1) != way)
            return false;
        if (FloorMap.IsShutter(type))
        {
            Raise(map, room, x, y);
            return true;
        }
        if (type is not (0x1c or 0x1e) && !FloorMap.IsCracked(type))
            return false;
        m.dung_cur_door_pos = (ushort)at;
        m.door_animation_step_indicator = 0;
        m.submodule_index = (byte)(FloorMap.IsCracked(type) ? 9 : 4);
        _log($"far face {room:x} slot {slot} type {type:x}");
        return true;
    }
}
