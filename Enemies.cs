using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The enemies of a joined floor, as the game has them room by room: a room's own are set up by the game from its list, wait
/// untouched until Link comes in, and are set up anew when he comes back, but for the dead ones: those stay dead until he has
/// been in four other rooms.
/// </summary>
public sealed class Enemies
{
    /// <summary>A sprite of a room's list: where and how the game puts it.</summary>
    private sealed record Spot(int Room, int Zone, int Index, int Type, int X, int Y, int Floor, int Subtype, int Drop, bool Counts, bool Returns);

    private sealed class Track
    {
        public int Kind, Zone = -1, Room = -1, Home = -1, Quarter, Spot = -1, LastX, LastY;
        public bool Counts, Frozen, Inside, Seen, Dying;
        // A statue, on a switch as Link left.
        public bool Holds;
        // Untouched since the game set it up.
        public bool Fresh = true;
        // As it was when it stopped, by Fields.
        public int[] Was;
    }

    // The unseen things that drop or make enemies.
    private sealed class Spawner
    {
        public int Room, Zone, Type, X, Y, Floor, Slot = -1, Gen1, Gen2, Gen3, Gone, Down;   // (Gone, Down: how far a falling floor has come from X, Y)
        public bool There;
    }

    private const int SpawnerSlots = 8, GameSlots = 16, Visits = 4, None = 0xffff;
    // Antifairies going round together until the game finds the room clear: then they fly off on their own.
    private const int Circle = 0x82;
    private const int Carried = 10;
    // One that Link pushes, on a switch too; the pit whose own enemy is known to it by its place.
    private const int Statue = 0x1c, Pit = 0x63;
    // Spawners that make a floor fall away.
    private const int FirstFloor = 10, LastFloor = 15;
    // Of the game's own places, those kept free for what comes up as Link plays.
    private const int Spare = 6;
    // A Mini-Moldorm's tail is kept in memory by its place, and there is none for the places from this one on: the game takes it away.
    private const int Worm = 0x18, WormSlots = 20;
    private const SpriteState SettingUp = (SpriteState)8;
    // It takes Link back to the way in; HeldLink, of Fields: whether it has him.
    private const int Wallmaster = 0x90, HeldLink = 24;

    // All a sprite's own code goes by.
    private static readonly (Func<Sprite, int> Get, Action<Sprite, int> Set)[] Fields =
    {
        (s => s.X, (s, v) => s.X = v), (s => s.Y, (s, v) => s.Y = v), (s => s.Z, (s, v) => s.Z = v),
        (s => s.SubpixelX, (s, v) => s.SubpixelX = v), (s => s.SubpixelY, (s, v) => s.SubpixelY = v), (s => s.SubpixelZ, (s, v) => s.SubpixelZ = v),
        (s => s.VelocityX, (s, v) => s.VelocityX = v), (s => s.VelocityY, (s, v) => s.VelocityY = v), (s => s.VelocityZ, (s, v) => s.VelocityZ = v),
        (s => s.Timer, (s, v) => s.Timer = v), (s => s.Timer2, (s, v) => s.Timer2 = v), (s => s.Timer3, (s, v) => s.Timer3 = v),
        (s => s.Timer4, (s, v) => s.Timer4 = v), (s => s.Timer5, (s, v) => s.Timer5 = v), (s => s.StunTimer, (s, v) => s.StunTimer = v),
        (s => s.RecoilX, (s, v) => s.RecoilX = v), (s => s.RecoilY, (s, v) => s.RecoilY = v), (s => s.RecoilTimer, (s, v) => s.RecoilTimer = v),
        (s => s.AiState, (s, v) => s.AiState = v), (s => s.Frame, (s, v) => s.Frame = v), (s => s.HeadDirection, (s, v) => s.HeadDirection = v),
        (s => s.AnimationClock, (s, v) => s.AnimationClock = v), (s => s.Subtype, (s, v) => s.Subtype = v), (s => s.Subtype2, (s, v) => s.Subtype2 = v),
        (s => s.VarA, (s, v) => s.VarA = v), (s => s.VarB, (s, v) => s.VarB = v), (s => s.VarC, (s, v) => s.VarC = v),
        (s => s.VarE, (s, v) => s.VarE = v), (s => s.VarG, (s, v) => s.VarG = v), (s => s.Floor, (s, v) => s.Floor = v),
        (s => s.Health, (s, v) => s.Health = v),
        (s => s[SpriteField.Flags], (s, v) => s[SpriteField.Flags] = v), (s => s[SpriteField.Flags2], (s, v) => s[SpriteField.Flags2] = v),
        (s => s[SpriteField.Flags3], (s, v) => s[SpriteField.Flags3] = v), (s => s[SpriteField.Flags5], (s, v) => s[SpriteField.Flags5] = v),
        (s => s[SpriteField.DeflBits], (s, v) => s[SpriteField.DeflBits] = v), (s => s[SpriteField.BumpDamage], (s, v) => s[SpriteField.BumpDamage] = v),
        (s => s[SpriteField.OamFlags], (s, v) => s[SpriteField.OamFlags] = v), (s => s[SpriteField.I], (s, v) => s[SpriteField.I] = v),
        (s => s.IgnoresProjectiles ? 1 : 0, (s, v) => s.IgnoresProjectiles = v != 0), (s => s.Untouchable ? 1 : 0, (s, v) => s.Untouchable = v != 0),
    };

    // Places that had one the sword must pass as it waited. The game keeps that by place, and forgets it only for a sprite of a
    // room's list: what comes up in the place later, as a boss's eyes or a wizard's fireballs do, would not be hit either.
    private static readonly HashSet<int> Marked = new();

    private readonly Dictionary<int, Track> _tracks = new();
    private readonly List<Spot> _spots = new();
    private readonly List<Spawner> _spawners = new();
    // Sprites the mod had set up, by slot: their place in the list.
    private readonly Dictionary<int, int> _put = new();
    // The dead of each room (its copy) Link was in lately, a bit for each place in its list. Kept from floor to floor.
    private readonly Dictionary<int, int> _dead = new();
    // Zones Link has been in: to set up anew before he is in them again, their room left; or only their living to send back to
    // their places, the room not left. Of the first, those he has been away from for long: nothing is left of his last visit.
    private readonly HashSet<int> _left = new(), _strayed = new(), _forgotten = new();
    private FloorMap _map;
    private int _ox, _oy, _active = -1, _zone = -1, _room = -1;
    private bool _inDoorway;
    private bool _begun, _circling;
    // A state was loaded with nothing kept of its enemies: their marks may be the mod's, not their own.
    private bool _doubt;

    /// <summary>Zones whose enemies came back in the last <see cref="Update"/>.</summary>
    public readonly List<int> Revived = new();

    /// <summary>The floor is left.</summary>
    public void Clear()
    {
        _tracks.Clear();
        _spots.Clear();
        _spawners.Clear();
        _put.Clear();
        _left.Clear();
        _strayed.Clear();
        _forgotten.Clear();
        Revived.Clear();
        (_map, _active, _zone, _room) = (null, -1, -1, -1);
        _begun = _circling = _doubt = false;
    }

    // ---- States ----

    /// <summary>All of it as numbers, for a state.</summary>
    public int[][] Save()
    {
        static int B(bool b) => b ? 1 : 0;
        var all = new List<int[]>();
        if (_begun)
        {
            all.Add(new[] { 0, _zone });
            foreach (var (slot, t) in _tracks)
                all.Add(new[] { 1, slot, t.Kind, t.Zone, t.Room, t.Quarter, t.Spot, t.LastX, t.LastY, B(t.Counts), B(t.Frozen), B(t.Inside), B(t.Dying), B(t.Fresh) }
                    .Concat(t.Was ?? Array.Empty<int>()).ToArray());
            all.AddRange(_spawners.Select(s => new[] { 2, s.Slot, s.Gen1, s.Gen2, s.Gen3, B(s.There), s.Gone, s.Down }));
            all.AddRange(_left.Select(z => new[] { 3, z }));
            all.AddRange(_forgotten.Select(z => new[] { 4, z }));
            all.AddRange(_strayed.Select(z => new[] { 6, z }));
            all.AddRange(_put.Select(p => new[] { 5, p.Key, p.Value }));
        }
        return all.ToArray();
    }

    /// <summary>The places in the game's list whose sprites the sword is kept from, on any map.</summary>
    public static int[] SaveMarked() => Marked.Order().ToArray();

    /// <summary>As they were when the state was saved.</summary>
    public static void RestoreMarked(int[] saved)
    {
        Marked.Clear();
        Marked.UnionWith(saved ?? Array.Empty<int>());
    }

    /// <summary>The dead of the rooms Link was in lately, on any floor.</summary>
    public int[][] SaveDead() => _dead.Select(p => new[] { p.Key, p.Value }).ToArray();

    /// <summary>
    /// As they were when the state was saved; <paramref name="saved"/> null: not known, and then who is not there is dead, if the floor is
    /// up (<paramref name="up"/>). Else that would go for the next floor Link comes to, whose other rooms are not in yet.
    /// </summary>
    public void Restore(FloorMap map, int[][] saved, int[][] dead, bool up)
    {
        Clear();
        _dead.Clear();
        foreach (var v in dead ?? Array.Empty<int[]>())
            _dead[v[0]] = v[1];
        if (saved == null || map == null)
        {
            _doubt = up;
            return;
        }
        Read(map);
        int spawner = 0;
        foreach (var v in saved)
            switch (v[0])
            {
                case 0: _zone = v[1]; break;
                case 1:
                    _tracks[v[1]] = new Track
                    {
                        Kind = v[2], Zone = v[3], Room = v[4], Quarter = v[5], Spot = v[6], LastX = v[7], LastY = v[8],
                        Counts = v[9] != 0, Frozen = v[10] != 0, Inside = v[11] != 0, Dying = v[12] != 0, Fresh = v[13] != 0,
                        Was = v.Length == 14 + Fields.Length ? v[14..] : null,
                    };
                    break;
                case 2 when spawner < _spawners.Count:
                    var s = _spawners[spawner++];
                    (s.Slot, s.Gen1, s.Gen2, s.Gen3, s.There) = (v[1], v[2], v[3], v[4], v[5] != 0);
                    (s.Gone, s.Down) = v.Length > 7 ? (v[6], v[7]) : (0, 0);   // (not in states of 2.0.78 and before)
                    break;
                case 3: _left.Add(v[1]); break;
                case 4: _forgotten.Add(v[1]); break;
                case 5: _put[v[1]] = v[2]; break;
                case 6: _strayed.Add(v[1]); break;
            }
        // (States of 2.0.23 and before can have the living among the dead.)
        foreach (var t in _tracks.Values)
            if (t.Spot >= 0 && t.Spot < _spots.Count && !t.Dying && _dead.TryGetValue(_map.Copy(_spots[t.Spot].Room), out int gone))
                _dead[_map.Copy(_spots[t.Spot].Room)] = gone & ~(1 << _spots[t.Spot].Index);
        _begun = true;
    }

    // The marks a sprite of the game has of its own, in place of those the mod may have left on it.
    private static void Mend(Sprite s)
    {
        if (s.Kind is not (ActorKind.Enemy or ActorKind.Boss or ActorKind.Hazard))
            return;
        bool held = s.State == SpriteState.Stunned && s.StunTimer >= 128, own = (Table("kSpriteInit_Flags3", (int)s.GameType) & 0x40) != 0;
        if (!held && s.Invincible == own)
            return;
        s.Invincible = own;
        s.IgnoresProjectiles = s.Untouchable = false;
        if (held)
            (s.State, s.StunTimer, s.RecoilTimer) = (SpriteState.Active, 0, 0);
    }

    // ---- The rooms' lists ----

    private static int Table(string name, int type)
    {
        var table = Game.Data.Tables.Get<byte>(name);
        return type >= 0 && type < table.Length ? table[type] : 0;
    }

    /// <summary>A type the game brings back each time.</summary>
    public static bool AlwaysReturns(int type) => (Table("kSpriteInit_DeflBits", type) & 1) != 0;

    private static bool IsFoe(ActorKind kind) => kind is ActorKind.Enemy or ActorKind.Boss or ActorKind.Hazard;

    private void Read(FloorMap map)
    {
        _map = map;
        foreach (var (room, list) in map.Sprites)
        {
            int index = 0, last = -1;
            foreach (var p in list)
            {
                if (p.IsKeyDrop)
                {
                    if (last >= 0)
                        _spots[last] = _spots[last] with { Drop = p.B0 == 0xfe ? 1 : 2 };
                    continue;
                }
                int x = map.RoomX(room) + (p.B1 << 4 & 0x1ff), y = map.RoomY(room) + (p.B0 << 4 & 0x1ff), floor = p.B0 >> 7;
                if (p.Type != 0xe4 && p.B1 >= 0xe0)
                {
                    var s = new Spawner { Room = room, Zone = map.ZoneAt(x, y), Type = p.Type, X = p.Type == 3 ? x - 8 : x, Y = y, Floor = floor };
                    Refill(s);
                    _spawners.Add(s);
                    continue;
                }
                last = -1;
                if (IsFoe(Game.Sprites[(SpriteId)p.Type].Kind))
                {
                    last = _spots.Count;
                    _spots.Add(new Spot(room, map.ZoneAt(x + 8, y + 8), index, p.Type, x, y, floor, p.Subtype, 0,
                        (Table("kSpriteInit_Flags4", p.Type) & 0x40) == 0, AlwaysReturns(p.Type)));
                }
                index++;
            }
        }
    }

    // The game's counts of one just put in.
    private static void Refill(Spawner s) =>
        (s.There, s.Gen1, s.Gen2, s.Gen3, s.Gone, s.Down) = (true, 0, s.Type is 10 or 11 ? 160 : s.Type == 3 ? 255 : 0, 0, 0, 0);

    /// <summary>One at a place in the list of a room, by its copy's number, Link was in lately.</summary>
    public bool IsDead(int copy, int index) => _dead.TryGetValue(copy, out int dead) && (dead >> index & 1) != 0;

    private bool IsDead(Spot p) => _dead.TryGetValue(_map.Copy(p.Room), out int dead) && (dead >> p.Index & 1) != 0;

    private void Died(int spot)
    {
        if (spot < 0 || _spots[spot].Returns)
            return;
        int room = _map.Copy(_spots[spot].Room);
        _dead[room] = _dead.GetValueOrDefault(room) | 1 << _spots[spot].Index;
    }

    // ---- The rooms Link was in lately: the game's own list of them ----

    private static bool IsRecent(int room) => Enumerable.Range(0, Visits).Any(i => Game.Memory.Get_dungeon_room_history(i) == room);

    private IEnumerable<int> ZonesOf(int room) => _map.Zones.Where(z => z.Room == room).Select(z => z.Index);

    private void Visit(int room)
    {
        var m = Game.Memory;
        int id = _map.Copy(room);
        if (!IsRecent(id))
        {
            int gone = m.Get_dungeon_room_history(Visits - 1);
            for (int i = Visits - 1; i > 0; i--)
                m.Set_dungeon_room_history(i, m.Get_dungeon_room_history(i - 1));
            m.Set_dungeon_room_history(0, (ushort)id);
            if (gone != None)
            {
                _dead.Remove(gone);
                int here = _map.Original(gone);
                if (here >= 0)
                    foreach (int zone in ZonesOf(here))
                    {
                        _left.Add(zone);
                        _forgotten.Add(zone);
                    }
                else if (gone < 0x800)
                    m.Set_sprite_where_in_room(gone, 0);
            }
        }
        _dead.TryAdd(id, 0);
    }

    // ---- Every frame ----

    /// <summary>Known from before: a state was loaded. Else the game has yet to bring the floor's other rooms in.</summary>
    public bool IsKnown => _begun || _doubt;

    /// <summary>
    /// Before a game frame. <paramref name="active"/>: the zone Link is in; <paramref name="settled"/>: the floor's shutters are
    /// all up, which the game does by itself while nothing counts as an enemy; <paramref name="next"/>: the zones past the doorway
    /// Link is in.
    /// </summary>
    public void Update(FloorMap map, int originX, int originY, int active, bool settled, bool inDoorway, IEnumerable<int> next)
    {
        Revived.Clear();
        (_ox, _oy, _active, _inDoorway) = (originX, originY, active, inDoorway);
        bool begins = !_begun;
        if (begins)
            Begin(map);
        HouseWorms();
        Look();
        if (active >= 0 && active != _zone)
        {
            int room = map.Zones[active].Room, from = _zone < 0 ? -1 : map.Zones[_zone].Room;
            if (from == room)
                _strayed.Add(_zone);
            else if (from >= 0)
                _left.UnionWith(ZonesOf(from));
            _zone = active;
            if (from != room)
                Visit(room);
            if (!HasStatue(active))
                // As the game does between two parts of a room: a statue on a switch in the other one is nothing to this one.
                Game.Memory.dung_flag_statechange_waterpuzzle = 0;
            Renew(active);
        }
        // And between two rooms, which are not the same from the middle of a doorway on: the game has the next one at hand, Link's zone is
        // still the last. What a statue, a lever or an eye did there would open doors and move walls here. Only a statue
        // still on its switch in this one counts, or the door it opened would shut and open again as Link comes back through it.
        int loaded = map.Original(Game.Memory.dungeon_room_index);
        if (loaded >= 0 && loaded != _room)
        {
            if (_room >= 0)
                Game.Memory.dung_flag_statechange_waterpuzzle = (byte)(_tracks.Values.Any(t => t.Kind == Statue && t.Holds && t.Zone >= 0 && map.Zones[t.Zone].Room == loaded) ? 1 : 0);
            _room = loaded;
        }
        if (begins)
            Compare();
        foreach (int zone in next)
            Renew(zone);
        foreach (int zone in _left.Union(_strayed).Where(z => z != _zone).ToList())
            if (IsInView(zone))
                SendHome(zone);
            else
                SetUp(zone);
        Look();
        foreach (var s in Game.Actors.Sprites)
            if (_tracks.TryGetValue(s.Slot, out var t))
                Drive(s, t);
        MakeRoom();
        RunSpawners();
        _doubt = false;
        Mark(settled);
    }

    // A Wallmaster with Link in its grip, stopped as it was or not.
    private static bool Carries(Sprite s, Track t) =>
        t.Kind == Wallmaster && (int)s.State > 7 && (t.Frozen && t.Was != null ? t.Was[HeldLink] : s.VarA) != 0;

    private bool HasStatue(int zone) => _tracks.Values.Any(t => t.Kind == Statue && t.Zone == zone);

    private void Renew(int zone)
    {
        if (_left.Contains(zone) || _strayed.Contains(zone))
            SetUp(zone);
    }

    private void Begin(FloorMap map)
    {
        if (_map == null)
            Read(map);
        _begun = true;
        // Come into the dungeon anew, or in another game: the game has just started its list, and the dead with it.
        if (Game.Memory.Get_dungeon_room_history(1) == None && !_doubt)
            _dead.Clear();
        foreach (int room in _dead.Keys.Where(r => !IsRecent(r)).ToList())
            _dead.Remove(room);
        // The game has eight places for the spawners of all the rooms: the mod gives them to those of Link's part.
        for (int i = 0; i < SpawnerSlots; i++)
            Game.Memory.overlord_type[i] = 0;
    }

    // The floor just came in: whom the game left out is dead, or the mod knows better.
    private void Compare()
    {
        var there = _tracks.Values.Select(t => t.Spot).ToHashSet();
        for (int i = 0; i < _spots.Count; i++)
        {
            int id = _map.Copy(_spots[i].Room);
            if (there.Contains(i) == !IsDead(_spots[i]))
                continue;
            if (_doubt || !_dead.ContainsKey(id) && IsRecent(id))
                Died(i);
            else
                _left.Add(_spots[i].Zone);
        }
        Renew(_zone);
    }

    // Who is there.
    private void Look()
    {
        foreach (var t in _tracks.Values)
            t.Seen = false;
        foreach (var s in Game.Actors.Sprites)
        {
            if (!_tracks.TryGetValue(s.Slot, out var t) || t.Kind != (int)s.GameType)
            {
                if (_doubt)
                    Mend(s);
                _tracks[s.Slot] = t = First(s, t);
            }
            t.Seen = true;
            t.Dying |= (int)s.State is >= 1 and <= 7;
        }
        foreach (var (slot, t) in _tracks.Where(p => !p.Value.Seen).ToList())
        {
            if (t.Dying)
                Died(t.Spot);
            _tracks.Remove(slot);
        }
        _put.Clear();
    }

    private Track First(Sprite s, Track before)
    {
        int x = s.X + 8 - _ox, y = s.Y + 8 - _oy, zone = _map.ZoneAt(x, y), room = zone < 0 ? -1 : _map.Zones[zone].Room;
        bool foe = IsFoe(s.Kind);
        int spot = -1, home = before is { Spot: >= 0 } ? _spots[before.Spot].Room : room;
        if (_put.TryGetValue(s.Slot, out int put))
            spot = put;
        else if (before != null && foe)
            spot = before.Spot;   // one that turned into another
        else if (before != null)
            Died(before.Spot);    // what it left
        else if (foe && s.PlacementIndex >= 0)
            spot = _spots.FindIndex(p => p.Room == room && p.Index == s.PlacementIndex);
        if (spot >= 0 && before == null && (int)s.GameType == _spots[spot].Type && !_doubt)
        {
            // By its place in the list, wherever it has got to.
            (x, y, room) = (_spots[spot].X + 8, _spots[spot].Y + 8, _spots[spot].Room);
            zone = _map.ZoneAt(x, y);
        }
        return new Track
        {
            LastX = s.X, LastY = s.Y,
            Kind = (int)s.GameType, Zone = zone, Room = room, Home = home, Spot = spot, Quarter = (x >> 8 & 1) + (y >> 8 & 1) * 2,
            // One the game has just made says itself (a guard's look ahead is none); the others may carry the mod's mark.
            Counts = foe && (spot < 0 && before == null && !_doubt ? !s.NotAnEnemy : (Table("kSpriteInit_Flags4", (int)s.GameType) & 0x40) == 0),
        };
    }

    /// <summary>The room a thing came up in, or whose enemy left it; -1: not known.</summary>
    public int HomeOf(int slot) => _tracks.TryGetValue(slot, out var t) ? t.Home : -1;

    /// <summary>One with no body of its own: a guard's look ahead.</summary>
    public bool IsProbe(Sprite s) => IsFoe(s.Kind) && _tracks.TryGetValue(s.Slot, out var t) && t.Spot < 0 && !t.Counts;

    private void Drive(Sprite s, Track t)
    {
        if (t.Zone < 0)
            return;
        if (s.Kind == ActorKind.Projectile)
        {
            if (t.Zone != _active && s.State == SpriteState.Active)
                s.State = SpriteState.Inactive;
            return;
        }
        bool statue = t.Kind == Statue;
        if (!IsFoe(s.Kind) && !statue)
            return;
        if (Carries(s, t))
        {
            // Up and out of the picture with Link, over the wall to another room too: only its own code lets him go.
            if (t.Frozen)
                Thaw(s, t);
            return;
        }
        if (t.Zone != _active || statue && _map.Zones[t.Zone].Room != _room)
        {
            // Every frame a statue says whether a switch is pressed, or a lever pulled, for the room Link is in: only one of that room may.
            if (statue && !t.Frozen)
                LetGo(s, t);
            if (t.Frozen || s.State == SpriteState.Active)
                Hold(s, t);
            // (While it waits it is still drawn by its own code, which slows Link down for as long as this runs.)
            if (statue)
                s.Timer = 0;
            return;
        }
        if (t.Frozen)
            Thaw(s, t);
        t.Fresh = false;
        if (statue)
        {
            t.Holds = Game.Memory.dung_flag_statechange_waterpuzzle != 0;
            return;
        }
        KeepIn(_map.Zones[t.Zone], s, t);
    }

    // What the game may count: the enemies left around Link, and with them the antifairies that wait for their end.
    private void Mark(bool settled)
    {
        bool left = _tracks.Values.Any(t => t.Counts && t.Zone == _active);
        _circling = left && _tracks.Values.Any(t => t.Kind == Circle && t.Zone == _active);
        foreach (var s in Game.Actors.Sprites)
            s.NotAnEnemy = !(settled && _tracks.TryGetValue(s.Slot, out var t) && t.Zone == _active && (t.Counts || left && t.Kind == Circle));
        if (!settled)
            AllClear();
    }

    /// <summary>For the frame to come the game finds the room clear; antifairies going round are held, not to fly off at it.</summary>
    public void AllClear()
    {
        foreach (var s in Game.Actors.Sprites)
        {
            s.NotAnEnemy = true;
            if (_circling && _tracks.TryGetValue(s.Slot, out var t) && t.Kind == Circle && t.Zone == _active && s.State == SpriteState.Active)
                Hold(s, t);
        }
    }

    /// <summary>Enemies left in some quarters of a zone, those still to fall in included.</summary>
    public int Left(Zone zone, int[] quarters) =>
        _tracks.Values.Count(t => t.Counts && t.Zone == zone.Index && quarters.Contains(t.Quarter))
        + _spawners.Count(s => s.There && s.Zone == zone.Index && s.Type is 0x14 or 0x18);

    // ---- A room as the game sets it up when Link comes in ----

    private bool Shows(int x, int y)
    {
        const int Near = 32;
        var v = Game.World.View;
        return x > v.X - Near && x < v.X + v.Width + Near && y > v.Y - Near && y < v.Y + v.Height + Near;
    }

    private bool Shows(Spot p) => Shows(_ox + p.X, _oy + p.Y);

    private bool IsInView(int zone) =>
        _spots.Exists(p => p.Zone == zone && !IsDead(p) && Shows(p))
        || Game.Actors.Sprites.Any(s => _tracks.TryGetValue(s.Slot, out var t) && t.Zone == zone && Shows(s.X, s.Y));

    // Alive, and still what the list has.
    private bool IsItself(Sprite s, Track t) =>
        t.Spot >= 0 && !t.Dying && (int)s.State >= 9 && (int)s.State != Carried && (int)s.GameType == _spots[t.Spot].Type && !IsDead(_spots[t.Spot]);

    // Some come with others the list does not have: those go back all together.
    private bool HasOthers(int zone) =>
        Game.Actors.Sprites.Any(s => IsFoe(s.Kind) && _tracks.TryGetValue(s.Slot, out var t) && t.Zone == zone && !IsItself(s, t));

    // The living go back to their places one by one, each out of sight.
    private void SendHome(int zone)
    {
        if (HasOthers(zone))
            return;
        foreach (var s in Game.Actors.Sprites.ToList())
            if (_tracks.TryGetValue(s.Slot, out var t) && t.Zone == zone && !t.Fresh && IsItself(s, t)
                && !Shows(s.X, s.Y) && !Shows(_spots[t.Spot]))
                Put(s, t.Spot);
    }

    // Link comes to a zone, or it is out of sight. Its room not left meanwhile: only its living go back to their places.
    private void SetUp(int zone)
    {
        bool left = _left.Remove(zone), forgotten = _forgotten.Remove(zone), back = false;
        _strayed.Remove(zone);
        if (!left)
        {
            if (!HasOthers(zone))
                foreach (var s in Game.Actors.Sprites.ToList())
                    if (_tracks.TryGetValue(s.Slot, out var t) && t.Zone == zone && !t.Fresh && IsItself(s, t))
                        Put(s, t.Spot);
            return;
        }
        foreach (var s in Game.Actors.Sprites)
            if (_tracks.TryGetValue(s.Slot, out var t) && t.Kind == Statue && t.Zone == zone && !t.Holds)
                Return(s, t);
        bool others = HasOthers(zone);
        var there = new HashSet<int>();
        foreach (var s in Game.Actors.Sprites.ToList())
        {
            if (!_tracks.TryGetValue(s.Slot, out var t) || t.Zone != zone || (int)s.State == Carried)
                continue;   // Link has it over his head
            if (!IsFoe(s.Kind) && s.Kind != ActorKind.Projectile && !(s.Kind == ActorKind.Pickup && (!IsKey(s) || forgotten)))
                continue;
            if (t.Dying)
                Died(t.Spot);
            if (IsItself(s, t) && there.Add(t.Spot))
            {
                if (!t.Fresh || others)
                    Put(s, t.Spot);
                continue;
            }
            _tracks.Remove(s.Slot);
            s.State = SpriteState.Inactive;
        }
        for (int i = 0; i < _spots.Count; i++)
        {
            var p = _spots[i];
            if (p.Zone != zone || there.Contains(i) || IsDead(p) || Make(p) is not { } s)
                continue;
            Put(s, i);
            back |= p.Counts;
        }
        foreach (var s in _spawners.Where(s => s.Zone == zone))
        {
            if (s.Slot >= 0)
                Game.Memory.overlord_type[s.Slot] = 0;
            s.Slot = -1;
            back |= !s.There && s.Type is 0x14 or 0x18;
            Refill(s);
        }
        if (back)
            Revived.Add(zone);
    }

    private static bool IsKey(Sprite s) => (int)s.GameType is 0xe4 or 0xe5;

    // At its place, for the game to set it up on the frame to come.
    private void Put(Sprite s, int spot)
    {
        var p = _spots[spot];
        (s.X, s.Y, s.Floor, s.Subtype, s.Drop) = (_ox + p.X, _oy + p.Y, p.Floor, p.Subtype, (SpriteDrop)p.Drop);
        s.State = SettingUp;
        _put[s.Slot] = spot;
        _tracks.Remove(s.Slot);
    }

    // In a slot past the game's sixteen, as the other rooms' are: the game's are for what comes up as Link plays.
    private Sprite Make(Spot p) => Make(p.Type, _ox + p.X, _oy + p.Y);

    /// <summary>One of the things that lie in a room from the start.</summary>
    public Sprite Bring(int type, int x, int y) => Make(type, x, y);

    private Sprite Make(int type, int x, int y)
    {
        // Its home is the only place left open to a worm, and the others leave those past the game's to the worms.
        int home = type == Worm ? WormHome() : -1;
        var state = Game.Memory.sprite_state;
        var closed = type == 0xcf || type == Worm && home < 0 ? new List<int>()
            : Enumerable.Range(0, Math.Min(WormSlots, Slots.All)).Where(i => i != home && state[i] == 0).ToList();
        foreach (int i in closed)
            state[i] = 1;
        try
        {
            return Game.Sprites[(SpriteId)type].Spawn(x, y);
        }
        finally
        {
            foreach (int i in closed)
                state[i] = 0;
        }
    }

    // A free place for a worm: past the game's sixteen, made free if it must, else one of the game's. -1: none, or not there yet.
    private int WormHome()
    {
        var state = Game.Memory.sprite_state;
        int all = Math.Min(WormSlots, Slots.All);
        for (int i = GameSlots; i < all; i++)
            if (state[i] == 0)
                return i;
        for (int i = GameSlots; i < all; i++)
            if (Slots.CanMove && Game.Actors.Sprites.FirstOrDefault(s => s.Slot == i) is { } other && (int)other.GameType != Worm && MoveAway(other))
                return i;
        return Enumerable.Range(0, GameSlots).Where(i => state[i] == 0).DefaultIfEmpty(-1).First();
    }

    // The worms the game has put where they cannot be.
    private void HouseWorms()
    {
        if (!Slots.CanMove)
            return;
        foreach (var worm in Game.Actors.Sprites.Where(s => (int)s.GameType == Worm && s.Slot >= WormSlots).ToList())
        {
            if (WormHome() < 0 || Make(Worm, worm.X, worm.Y) is not { } place)
                return;
            Move(worm.Slot, place.Slot);
        }
    }

    // ---- Waiting ----

    // Held as the game holds a stunned enemy thrown back: drawn, with none of its own code run, nor pits, water or a fall.
    private static void Hold(Sprite s, Track t)
    {
        if (!t.Frozen || t.Was == null)
        {
            if (Marked.Contains(s.Slot))
                s.Untouchable = false;   // (of the one that waited there before)
            t.Frozen = true;
            t.Was = Fields.Select(f => f.Get(s)).ToArray();
        }
        else
            for (int i = 0; i < Fields.Length; i++)
                Fields[i].Set(s, t.Was[i]);
        s.State = SpriteState.Stunned;
        s.StunTimer = 255;
        s.VelocityX = s.VelocityY = s.VelocityZ = s.RecoilX = s.RecoilY = 0;
        s.RecoilTimer = 8;
        s.Timer = Math.Max(s.Timer, 0x40);
        s.Invincible = s.IgnoresProjectiles = s.Untouchable = true;
        Marked.Add(s.Slot);
        // Some go for good when they are out of the picture.
        (s.RemovedOffScreen, s.AlwaysActive) = (false, true);
    }

    /// <summary>The sword reaches again what is in the places where none waits now. Before each frame, on any map.</summary>
    public void Unmark()
    {
        if (Marked.Count == 0)
            return;
        foreach (var s in Game.Actors.Sprites)
            if (Marked.Contains(s.Slot) && !(_tracks.TryGetValue(s.Slot, out var t) && t.Frozen))
            {
                s.Untouchable = false;
                Marked.Remove(s.Slot);
            }
    }

    private static void Thaw(Sprite s, Track t)
    {
        t.Frozen = false;
        for (int i = 0; t.Was != null && i < Fields.Length; i++)
            Fields[i].Set(s, t.Was[i]);
        s.State = SpriteState.Active;
    }

    // Link is no longer at a statue he had hold of.
    private static void LetGo(Sprite s, Track t)
    {
        var m = Game.Memory;
        const int Pushing = 0x81;
        if (s.VarA == 0 && m.link_is_near_moveable_statue == 0 && m.bitmask_of_dragstate != Pushing)
            return;
        s.VarA = 0;
        m.link_is_near_moveable_statue = m.link_speed_setting = m.link_grabbing_wall = m.bitmask_of_dragstate = 0;
        m.link_cant_change_direction &= 0xfe;
    }

    // A statue left where it is no use is back where the game has it when Link comes again, or one in a corner would stay there for good.
    private static void Return(Sprite s, Track t)
    {
        (s.X, s.Y) = (t.LastX, t.LastY);
        if (t.Was != null)
            (t.Was[0], t.Was[1]) = (t.LastX, t.LastY);
    }

    // Those that wait give the game's own places up.
    private void MakeRoom()
    {
        if (!Slots.CanMove)
            return;
        for (int free = Slots.Free(); free < Spare; free++)
        {
            var (from, t) = _tracks.FirstOrDefault(p => p.Key < GameSlots && p.Value.Frozen && p.Value.Zone != _active && p.Value.Kind != Worm);
            if (t == null || Game.Actors.Sprites.FirstOrDefault(s => s.Slot == from) is not { } old || !MoveAway(old))
                return;
        }
    }

    // To a place past the game's and the worms'.
    private bool MoveAway(Sprite old)
    {
        int from = old.Slot;
        if (Make((int)old.GameType, old.X, old.Y) is not { } place || place.Slot < GameSlots)
            return false;
        Move(from, place.Slot);
        return true;
    }

    // A sprite to another place, made ready for it, and what is known of it by its place.
    private void Move(int from, int to)
    {
        const int Head = 20;   // of Fields: where a pit keeps the place of its enemy
        Slots.Move(from, to);
        if (_tracks.Remove(from, out var t))
            _tracks[to] = t;
        else
            _tracks.Remove(to);
        if (_put.Remove(from, out int spot))
            _put[to] = spot;
        foreach (var s in Game.Actors.Sprites)
            if ((int)s.GameType == Pit && s.HeadDirection == from)
            {
                s.HeadDirection = to;
                if (_tracks.TryGetValue(s.Slot, out var pit) && pit.Was != null)
                    pit.Was[Head] = to;
            }
    }

    // What ends at the picture's edge in the game: fireballs, and the unseen things a guard sends out to look for Link (of his own kind,
    // knowing who sent them). Held at the room's edge they would stay there for good, more and more of them.
    private static bool IsPassing(Sprite s)
    {
        const int Guard = 0x41, Fireball = 0x55;
        return (int)s.GameType == Fireball || (int)s.GameType == Guard && Game.Memory.sprite_C[s.Slot] != 0;
    }

    // The game stops an enemy at a room's end; joined rooms have none. Doors are wall to those that mind walls.
    private void KeepIn(Zone z, Sprite s, Track t)
    {
        int x = s.X + 8 - _ox, y = s.Y + 8 - _oy;
        if (x >= z.X0 && x < z.X1 && y >= z.Y0 && y < z.Y1)
            (t.LastX, t.LastY, t.Inside) = (s.X, s.Y, true);
        else if (t.Inside && s.State == SpriteState.Active)
        {
            if (s.RemovedAtEdges || IsPassing(s))
                s.State = SpriteState.Inactive;
            else
                (s.X, s.Y) = (t.LastX, t.LastY);
        }
    }

    // ---- Spawners ----

    // One that makes a floor fall, in a room that is not the one at hand.
    private bool IsElsewhere(Spawner s) => s.Type is >= FirstFloor and <= LastFloor && s.Room != _room;

    private void RunSpawners()
    {
        var m = Game.Memory;
        foreach (var s in _spawners)
        {
            if (s.Slot >= 0 && m.overlord_type[s.Slot] == 0)
                (s.Slot, s.There) = (-1, false);   // it has done its work
            // The floor of a room Link has left, if only to its doorway's other half, is whole again (FallenFloors): it falls from the start.
            if (IsElsewhere(s))
            {
                if (s.Slot >= 0)
                    m.overlord_type[s.Slot] = 0;
                s.Slot = -1;
                Refill(s);
            }
            if (s.Slot >= 0 && s.Zone != _active)
            {
                (s.Gen1, s.Gen2, s.Gen3) = (m.overlord_gen1[s.Slot], m.overlord_gen2[s.Slot], m.overlord_gen3[s.Slot]);
                // A floor goes on from the place it has come to: its next steps are told from there.
                if (s.Type is >= FirstFloor and <= LastFloor)
                    (s.Gone, s.Down) = ((short)((m.overlord_x_lo[s.Slot] | m.overlord_x_hi[s.Slot] << 8) - _ox - s.X), (short)((m.overlord_y_lo[s.Slot] | m.overlord_y_hi[s.Slot] << 8) - _oy - s.Y));
                m.overlord_type[s.Slot] = 0;
                s.Slot = -1;
            }
        }
        foreach (var s in _spawners.Where(s => s.There && s.Slot < 0 && s.Zone == _active && s.Zone >= 0 && !IsElsewhere(s)))
        {
            int i = SpawnerSlots - 1;
            while (i >= 0 && m.overlord_type[i] != 0)
                i--;
            if (i < 0)
                break;
            int x = _ox + s.X + s.Gone, y = _oy + s.Y + s.Down;
            (m.overlord_x_lo[i], m.overlord_x_hi[i], m.overlord_y_lo[i], m.overlord_y_hi[i]) = ((byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8));
            (m.overlord_gen1[i], m.overlord_gen2[i], m.overlord_gen3[i]) = ((byte)s.Gen1, (byte)s.Gen2, (byte)s.Gen3);
            m.overlord_floor[i] = (byte)s.Floor;
            m.overlord_type[i] = (byte)s.Type;
            s.Slot = i;
        }
        foreach (var s in _spawners.Where(s => s.Slot >= 0))
            Slots.SpawnerIn(s.Slot, _map.Copy(s.Room));
        Aim();
    }

    /// <summary>The places in the room at hand whose floor falls in the game frame to come.</summary>
    public IEnumerable<int> Falling()
    {
        var m = Game.Memory;
        foreach (var s in _spawners.Where(s => s.Slot >= 0 && s.Type is >= FirstFloor and <= LastFloor && m.overlord_type[s.Slot] != 0 && m.overlord_gen2[s.Slot] == 0))
            yield return (m.overlord_y_lo[s.Slot] | (m.overlord_y_hi[s.Slot] & 1) << 8) / 8 * 64 + (m.overlord_x_lo[s.Slot] | (m.overlord_x_hi[s.Slot] & 1) << 8) / 8;
    }

    // The room full of cannons fires from its walls by the room the game loaded first, and only with its last wall on the console's
    // screen. On a joined floor that is where Link came in, and the screen goes with Link: it is told his room, and is always on it.
    // Floors that fall away begin to once on the screen, which in the game they are as Link comes in.
    private void Aim()
    {
        const int FirstFishHole = 16, LastFishHole = 19, FishNow = 128, FishLater = 255, MostFish = 5;
        const int Cannons = 2, OnScreen = 0x40, Half = 256;
        var m = Game.Memory;
        foreach (var s in _spawners.Where(s => s.Slot >= 0))
        {
            if (s.Type is >= FirstFloor and <= LastFloor && m.overlord_gen3[s.Slot] == 0)
                m.overlord_gen3[s.Slot] = 1;
            // The game takes the tiles out of the room it has at hand, which can be the next one within a frame: none falls while Link is in a doorway.
            if (s.Type is >= FirstFloor and <= LastFloor && m.overlord_gen2[s.Slot] == 0 && _inDoorway)
                m.overlord_gen2[s.Slot] = 1;
            // The holes fish come out of: the game means to stop at five, but counts another enemy, so only its sixteen places held them
            // back. A joined floor has many more places, and they filled every one of them. Another try a little later.
            if (s.Type is >= FirstFishHole and <= LastFishHole && m.overlord_gen2[s.Slot] == FishNow && FishIn(s) >= MostFish)
                m.overlord_gen2[s.Slot] = FishLater;
            if (s.Type != Cannons)
                continue;
            (m.byte_7E0FB0, m.byte_7E0FB1) = ((byte)((_ox + s.X) >> 8), (byte)((_oy + s.Y - Half) >> 8));
            int x = m.BG2HOFS_copy2 + OnScreen, y = m.BG2VOFS_copy2 + OnScreen, i = s.Slot;
            (m.overlord_x_lo[i], m.overlord_x_hi[i], m.overlord_y_lo[i], m.overlord_y_hi[i]) = ((byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8));
        }
    }

    // The fish out of the holes (Pirogusu) that are in a hole's room.
    private int FishIn(Spawner hole)
    {
        const int Fish = 0x94, Bits = 9;
        return Game.Actors.Sprites.Count(f => (int)f.GameType == Fish && f.State != SpriteState.Inactive
            && (f.X - _ox) >> Bits == hole.X >> Bits && (f.Y - _oy) >> Bits == hole.Y >> Bits);
    }
}
