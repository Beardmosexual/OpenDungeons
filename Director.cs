using Triforge.Api;

namespace OpenInteriors;

/// <summary>Frame by frame: where Link is on a joined floor, and what that reveals, wakes and shuts.</summary>
public sealed class Director
{
    // The game's modules with a room on the screen: play, a door closing or opening the view, a text or a menu, dying.
    private const int Play = 7, ViewCloses = 0x0f, ViewOpens = 0x10, Interface = 0x0e, Dying = 0x12;
    private const int SettleFrames = 10, ShuttersUp = 120, BossFade = 15;
    // Link is out of a doorway after this many frames out of its tiles: sideways steps in it lose them for one.
    private const int StepOut = 6, FadeFrames = 30;
    // More of them make a dark room no lighter.
    private const int MostTorches = 3;

    private readonly List<FloorMap> _maps;
    private readonly Progress _progress;
    private readonly Options _options;
    private readonly Action<string> _log;
    private readonly ModFileData _data;
    private readonly Enemies _enemies;
    private readonly Ways _between;
    private readonly Stairs _stairs = new();
    private readonly Doors _doors;
    private readonly Locks _locks;
    private readonly BlocksBack _blocks;
    private readonly FallenFloors _fallen;
    private readonly StarFloors _stars;
    private readonly PotsBack _pots;
    private bool _comes = true;
    private readonly Shade _shade;
    private readonly Sparks _sparks;
    private readonly Tops _tops;
    private readonly InHand _hand;
    private readonly Loaded _loaded;
    private readonly Exits _exits = new();
    private readonly Warps _warps = new();
    private readonly Fairies _fairies = new();
    private readonly Pipes _pipes = new();
    private readonly Arrivals _arrivals = new();
    private readonly Doorstep _doorstep = new();
    private readonly Pegs _pegs = new();
    private readonly OwnSwitches _own;
    private readonly RoomKeys _keys;
    private readonly OverUnder _overUnder = new();
    private readonly Embers _embers = new();
    private readonly Fit _fit;
    private readonly Works _works;
    private readonly Scenes _scenes;
    private readonly Painter _painter = new();

    private FloorMap _map;
    private bool _placed;
    private int _ox, _oy, _frames, _here, _active, _room, _layer, _clock = -1, _out, _walked = -1, _from = -1;
    private bool _early, _inDoorway;
    // The room Link comes into had a tag that hides a chest as it was loaded.
    private bool _hides;
    private float[] _shown, _dark, _ways;
    private Bars _bars;
    private Paths _paths;
    private Beams _beams;
    // Ways open now, zones an open way leads to.
    private bool[] _open, _reached;
    // The tiles of the torches lit in each room.
    private readonly Dictionary<int, (int X, int Y)[]> _lit = new();

    public Director(List<FloorMap> maps, Progress progress, Options options, ModFileData data, Action<string> log, Ways ways, Shade shade, Tops tops, InHand hand, Sparks sparks, Loaded loaded)
    {
        _loaded = loaded;
        _fit = new Fit(maps);
        _works = new Works(_fit, _painter);
        _scenes = new Scenes(_painter, Original);
        (_shade, _tops, _hand, _sparks) = (shade, tops, hand, sparks);
        _between = ways;
        (_maps, _progress, _options, _data, _log) = (maps, progress, options, data, log);
        _enemies = new Enemies();
        _doors = new Doors(log);
        _own = OwnSwitches.Install();
        _locks = new Locks(log);
        _blocks = new BlocksBack(log);
        _keys = RoomKeys.Install(_enemies, _blocks);
        _fallen = new FallenFloors(_blocks, log);
        _stars = new StarFloors(_blocks, log);
        _pots = new PotsBack(_blocks, _enemies, log);
    }

    /// <summary>Forgets the floor: Link left it, or the game jumped to another moment.</summary>
    public void Leave()
    {
        _pegs.Forget();
        _own.Forget();
        _keys.Forget();
        if (_map == null)
            return;
        (_goneRoom, _goneDark) = _placed && _active >= 0 ? (_map.Zones[_active].Room, _dark[_active]) : (-1, 0);
        Beside = _placed && _active >= 0 ? (_map.Zones[_active].Room, Around(_map.Zones[_active])) : (-1, new());
        _gone = null;
        _map = null;
        _enemies.Clear();
        _doors.Clear();
        _locks.Clear();
        _blocks.Clear();
        _fallen.Clear();
        _stars.Clear();
        _pots.Clear();
        _doorstep.Clear();
        _shade.Clear();
        _lit.Clear();
        _works.Clear();
        _scenes.Clear();
        _painter.Clear();
        _progress.Push();
    }

    /// <summary>The floor as it stands, for a state of the game: see <see cref="Loaded"/>.</summary>
    public void Save(ModFileData data)
    {
        var m = Game.Memory;
        data.Set("At", new[] { m.dungeon_room_index, m.frame_counter, Game.Link.X, Game.Link.Y, _map?.Head ?? 0, _map?.Zones.Count ?? 0 });
        data.Set("Floor", _map == null ? Array.Empty<int[]>() : _enemies.Save());
        data.Set("Dead", _enemies.SaveDead());
        data.Set("Solid", _map == null ? Array.Empty<string>() : _beams.Save());
        data.Set("Tops", _map == null ? Array.Empty<string>() : _tops.Save(_map.Plan.Rooms));
        data.Set("Pillars", _map == null ? Array.Empty<string>() : _tops.SaveCaps(_map.Plan.Rooms));
        data.Set("Upper", _map == null ? Array.Empty<string>() : _tops.SaveUpper(_map.Plan.Rooms));
        data.Set("Fit", _map == null ? Array.Empty<int[]>() : _fit.Save(_map.Plan.Rooms));
        data.Set("Works", _map == null ? Array.Empty<int>() : _works.Save());
        data.Set("Fallen", _map == null ? Array.Empty<int[]>() : _fallen.Save());
        data.Set("Stars", _map == null ? Array.Empty<int[]>() : _stars.Save());
        data.Set("Pots", _map == null ? Array.Empty<int[]>() : _pots.Save());
        data.Set("Won", _map == null ? Array.Empty<int>() : _doors.Save());
        data.Set("Way", _between.Save());
        data.Set("Held", Enemies.SaveMarked());
        data.Set("Shown", _loaded.Save());
        data.Set("Leaving", Leaving.Save());
        data.Set("Doors", _map == null ? Array.Empty<int>() : _doors.SaveNow());
        data.Set("Locks", _map == null ? Array.Empty<string>() : _locks.Save(_map));
        data.Set("Steps", _map == null || !_placed ? Array.Empty<int>() : new[] { _frames, _room, _out, _inDoorway ? 1 : 0, _crossing ? 1 : 0, _switches, _thrown, _comes ? 1 : 0, _here, _active, _from, _upInState ? 1 : 0 });
    }

    /// <summary>
    /// The game is at another moment, a state's. The mod's part of it is in <paramref name="data"/>, unless the state is older
    /// than that or was saved without the mod.
    /// </summary>
    public void Loaded(ModFileData data)
    {
        if (_early)
        {
            _early = false;
            return;
        }
        _exits.Clear();
        _arrivals.Clear();
        Leave();
        _progress.Load();
        bool same = data.Get("At", Array.Empty<int>()) is { Length: 6 } at && IsMoment(at);
        _between.Restore(same ? data.Get<int[]>("Way") : null);
        Enemies.RestoreMarked(same ? data.Get<int[]>("Held") : null);
        _loaded.Restore(same ? data.Get<int[]>("Shown") : null);
        Leaving.Restore(same ? data.Get<int[]>("Leaving") : null);
        bool known = IsNow(data.Get("At", Array.Empty<int>())) && data.Get<int[][]>("Floor") is { Length: > 0 };
        int head = known ? data.Get<int[]>("At")[4] : -1;
        _enemies.Restore(_maps.Find(x => x.Head == head), known ? data.Get<int[][]>("Floor") : null, known ? data.Get<int[][]>("Dead") : null, StandsUp());
        _doors.Restore(known ? data.Get<int[]>("Won") : null, known ? data.Get<int[]>("Doors") : null);
        _locks.Restore(_maps.Find(x => x.Head == head), known ? data.Get<string[]>("Locks") : null);
        _steps = known && data.Get<int[]>("Steps") is { Length: 12 } steps ? steps : null;
        _solid = known ? data.Get<string[]>("Solid") : null;
        _tops.Restore(known ? data.Get<string[]>("Tops") : null, known ? data.Get<string[]>("Upper") : null, known ? data.Get<string[]>("Pillars") : null);
        _fallen.Restore(known ? data.Get<int[][]>("Fallen") : null);
        _stars.Restore(known ? data.Get<int[][]>("Stars") : null);
        _pots.Restore(known ? data.Get<int[][]>("Pots") : null);
        _fit.Restore(known ? data.Get<int[][]>("Fit") : null);
        _work = known ? data.Get<int[]>("Works") : null;
        _upInState = known;
        _log(known ? "state" : "state without the mod's part");
    }

    // Whether the loaded state has Link on a joined floor with all its rooms in: not elsewhere, nor on his way in.
    private bool StandsUp()
    {
        var m = Game.Memory;
        return m.player_is_indoors != 0 && _maps.Exists(f => f.Original(m.dungeon_room_index) >= 0)
            && (m.main_module_index == Play ? m.submodule_index == 0 : m.main_module_index is Interface or ViewCloses or ViewOpens or Dying);
    }

    // The moment a state's part was kept at, or the frame after.
    private bool IsNow(int[] at) => at.Length == 6 && _maps.Exists(f => f.Head == at[4] && f.Zones.Count == at[5]) && IsMoment(at);

    private static bool IsMoment(int[] at)
    {
        var m = Game.Memory;
        return at[0] == m.dungeon_room_index && (byte)(m.frame_counter - at[1]) <= 2
            && Math.Abs(at[2] - Game.Link.X) <= 8 && Math.Abs(at[3] - Game.Link.Y) <= 8;
    }

    // The game tells of a loaded state after a frame of it: the enemies must not have run by then.
    private void Watch()
    {
        _early = false;
        int now = Game.Memory.frame_counter;
        bool jumped = _clock < 0 || (byte)(now - _clock) > 1;
        _clock = now;
        if (!jumped || !IsNow(_data.Get("At", Array.Empty<int>())))
            return;
        Loaded(_data);
        _early = true;
    }

    /// <summary>Before a game frame: the enemies, the doors.</summary>
    public void Before()
    {
        var m = Game.Memory;
        Watch();
        _comes |= m.main_module_index != Play || m.submodule_index != 0;
        _between.Step(_progress);
        _enemies.Unmark();
        if (_exits.IsOut && _exits.Ends(_ox, _oy))
            Leave();
        if (!Find() || m.main_module_index != Play || _exits.IsOut || _loaded.Waits)
            return;
        int room = _map.Original(m.dungeon_room_index);
        bool arrives = _comes && m.submodule_index == 0;
        if (arrives)
        {
            _comes = false;
            Passages.Mend(_log);
        }
        if (m.submodule_index == 0)
            _pegs.Step(m.dungeon_room_index);
        else
            _pegs.Forget();
        if (!_placed)
        {
            // Hold the shutters' tag back until the floor is up, or the room Link comes into would open and shut again.
            // (In a loaded state it was up already.)
            for (int k = 0; k < 2 && _steps == null; k++)
            {
                bool loads = RoomRules.IsForLoading(m.Get_dung_hdr_tag(k));
                _hides |= loads;
                // (One that hides a chest stays while the game loads the room: without it the chest is solid, and opens, unseen.)
                if (!loads || m.submodule_index == 0)
                    m.Set_dung_hdr_tag(k, 0);
            }
            if (m.submodule_index != 0)
                return;
            if (_upInState)
                _doors.MetAll(_map);
            else
                _doors.Meet(_map, room, _hides);
            Place(room);
            if (_steps is { } s)
                (_frames, _room, _out, _inDoorway, _crossing, _switches, _thrown, arrives, _here, _active, _from, _upInState) =
                    (s[0], s[1], s[2], s[3] != 0, s[4] != 0, (byte)s[5], (byte)s[6], arrives && s[7] != 0, s[8], s[9], s[10], s[11] != 0);
            _steps = null;
        }
        Locate();
        if (room >= 0 && _here >= 0 && _map.Zones[_here].Room != room)
            _doors.Hold(_map, room);
        if (m.submodule_index == 0)
        {
            // Nothing takes him through a doorway but his own steps, unless it shuts behind him.
            if (m.force_move_any_direction != 0 && WalkedThrough() is { } way && !_doors.ShutsBehind(_map, way.Way, way.Into, _enemies))
                m.force_move_any_direction = 0;
            _out = m.is_standing_in_doorway != 0 ? 0 : _out + 1;
            _inDoorway = _out < StepOut || IsInTunnel();
            Follow.Mend();
            _doorstep.Step(_inDoorway);
            Layers.SetStairs();
            int now = _here < 0 ? _room : _map.Zones[_here].Room;
            Come();
            _crossing |= _room >= 0 && now != _room;
            // The game forgets a doorway's switches where only its other layer is a passage, and that can be before he is across.
            // One who turns back before he comes to those of the next room goes back over the ones that took him there.
            if (m.room_transitioning_flags != 0)
                _switches = m.room_transitioning_flags;
            if (_crossing && !IsAcross(now))
            {
                _crossing = false;
                _thrown = _switches != 0 ? _switches : _thrown;
                Layers.Cross(_thrown);
                _switches = 0;
            }
            else if (!_crossing && !_inDoorway)
                _switches = _thrown = 0;
            _room = now;
            if (m.link_is_on_lower_level != _layer)
                _log($"layer {_layer = m.link_is_on_lower_level} in {room:x}, stairs {m.kind_of_in_room_staircase}");
        }
        // The game brings the floor's other rooms in, enemies and all, in the first frame Link can move.
        if (_frames > 0 || _enemies.IsKnown)
            _enemies.Update(_map, _ox, _oy, _active, _upInState || _frames > ShuttersUp, _inDoorway, _inDoorway ? Beyond() : Array.Empty<int>());
        if (m.submodule_index == 0 && (_frames > 0 || _enemies.IsKnown))
        {
            _keys.Step(_map, room, _ox, _oy);
            _fairies.Step(_map, _ox, _oy, _active);
            _pipes.Step(_map, room, _ox, _oy);
        }
        foreach (int back in _enemies.Revived)
            _doors.Forget(_map, back);
        if (room >= 0)
        {
            OverUnder.Before(room);
            _stars.Before(_map, room);
        }
        if (m.submodule_index != 0)
            return;
        if (room >= 0)
            _own.Step(_map, room, _ox, _oy);
        if (room >= 0)
        {
            // (From the middle of a doorway on: the game loads the room anew however soon Link turns back.)
            bool over = _here >= 0 && _map.Zones[_here].Room == room;
            _blocks.Step(_map, room, over, _beams.Look);
            _fallen.Step(_map, room, over, _enemies.Falling(), _beams.Look);
            _stars.Step(_map, room, over, _beams.Look);
            _pots.Step(_map, room, over, _beams.Look);
        }
        _scenes.Before(_map, room, Game.Link.X + 8 - _ox, Game.Link.Y + 12 - _oy, _here);
        if (room >= 0 && _here >= 0 && _map.Zones[_here].Room == room)
        {
            Fit.Keep(room);
            Fit.Join(room);
            _works.Step(_map, room);
            if (_works.IsBusy)
                return;
        }
        // (Nor may Link be put elsewhere in the first frame: the game places the floor by where he stands. A teleporter can lead
        // to a room of the same floor, which has long settled.)
        if (!arrives && _frames > SettleFrames && room >= 0 && _exits.Before(_map, room, _ox, _oy))
            return;
        _frames++;
        // (In the first frame the game sets the view's limits to the whole floor's: not to be held, or put back.)
        if (!arrives)
            _stairs.Before();
        if (!arrives && _frames > SettleFrames && _locks.Step(_map, room, _here < 0 ? null : _map.Zones[_here], _ox, _oy, _progress.Opened))
            return;
        _doors.Update(_map, room, _here < 0 ? null : _map.Zones[_here], Game.Link.X + 8 - _ox, Game.Link.Y + 12 - _oy, _inDoorway, _frames > SettleFrames, _enemies, _painter);
        // The game brings the floor in only while nothing moves. Shutters set going as Link comes in, as by a way in from outside, put
        // that off, and enemies put in meanwhile would be there twice.
        if (_frames == 1 && m.submodule_index != 0)
            _frames = 0;
    }

    /// <summary>Before a game frame, once all else is done: tiles changed go to the screen.</summary>
    public void Send() => _painter.Send();

    /// <summary>After it, first of all.</summary>
    public void Back()
    {
        _warps.After(_exits.IsOut ? null : _map, _ox, _oy);
        _scenes.Back();
    }

    /// <summary>After a game frame: what shows.</summary>
    public void After()
    {
        var m = Game.Memory;
        _painter.Check();
        _keys.After();
        if (_map != null)
            _scenes.After(_map.Original(m.dungeon_room_index));
        _stairs.After();
        _locks.Back();
        _exits.After();
        bool joined = Find();
        _arrivals.After(joined, _loaded.Waits);
        Landing.After(_maps);
        if (!joined)
            return;
        _overUnder.After();
        _embers.After();
        int module = m.main_module_index;
        // What he leaves stays as it is.
        if (_exits.IsOut || _loaded.Waits)
        {
            Draw(module);
            return;
        }
        if (!_placed)
        {
            // Coming in by an entrance: the view opens on the room before Link can move.
            var (left, top) = Arriving(m);
            (_ox, _oy) = (left - _map.RoomX(m.dungeon_room_index), top - _map.RoomY(m.dungeon_room_index));
        }
        else
            _gone = null;
        Locate();
        int room = _map.Original(m.dungeon_room_index);
        if (module == Play && _placed)
            _doors.Meet(_map, room);
        if (module == Play && _placed && _here >= 0)
            _doors.Hurry(_map, room, _here, _map.Zones[_here].Room != room);
        if (module == Play && m.submodule_index == 0 && _placed)
        {
            foreach (var way in Doors.OpenLocks(_map, room))
                _progress.Opened.Add(Progress.Key(_map, way));
            _lit[room] = Enumerable.Range(0, 16).Select(i => (int)m.Get_dung_object_tilemap_pos(i)).Where(t => (t & 0x8000) != 0)
                .Select(t => ((t & 0x3fff) / 2 % 64, (t & 0x3fff) / 128)).ToArray();
        }
        if (module == Play && _placed && _frames > 0 && (!_beams.Knows(room) || _frames % 8 == 0))
        {
            _beams.Look(room, i => m.dung_bg2_attr_table[i]);
            _tops.Look(room);
        }
        else if (module == Play && _placed && _works.IsBusy && _works.IsWall)
            _tops.Look(room, _works.Look);
        else if (!_placed && room >= 0)
            _tops.Look(room);   // the walls' tops of the one he comes into, as soon as its tiles are there
        SeeDoors(module == Play && _placed);
        Layer();
        Reveal();
        Reach();
        Fade();
        Draw(module);
    }

    private void Draw(int module)
    {
        var m = Game.Memory;
        // As he dies the game puts red, then its text, in the room's place, until a fairy brings him back.
        const int RoomGone = 4, RoomBack = 13;
        if (Game.Graphics.IsHudShown && (module != Dying || m.submodule_index is < RoomGone or >= RoomBack))
        {
            var lamp = _hand.At(_ox, _oy);
            var sparks = _sparks.Seen(_ox, _oy, (x, y) => _map.ZoneAt(x, y) is >= 0 and var z && _shown[z] > 0);
            var bodies = sparks.Length > 0 || _dark.Any(d => d > 0) || lamp.Flicker * lamp.InHand > 0
                ? Bodies.Seen(_ox, _oy, _enemies.IsProbe, (x, y) => _map.ZoneAt((int)x, (int)y) is >= 0 and var z && _shown[z] > 0) : Array.Empty<Body>();
            _shade.Fires = Fires();
            _shade.Beside = _placed || _goneRoom < 0 ? new() : Beside.Quarters;
            _shade.Draw(_map, _ox, _oy, _shown, _dark, _ways, _beams, _tops, _options.DarkTops, bodies, lamp, sparks, Behind(), _placed ? null : _gone, _goneDark);
        }
        else
            _shade.Clear();
    }

    /// <summary>The rooms he comes from, while the view goes over to a joined floor.</summary>
    public Func<List<(int, int, int)>> Left { get; set; } = () => new();

    /// <summary>One at a place in the list of a room of the game, which Link killed not long ago.</summary>
    public bool IsDead(int room, int index)
    {
        int type = Floors.Now(room).Sprites.Where(p => !p.IsKeyDrop && (p.Type == 0xe4 || p.B1 < 0xe0)).ElementAt(index).Type;
        if (Enemies.AlwaysReturns(type))
            return false;
        return _maps.Find(x => x.Plan.Rooms.Contains(room)) is { } map && _enemies.IsDead(map.Copy(room), index)
            || (Game.Memory.Get_sprite_where_in_room(room) >> index & 1) != 0;
    }

    /// <summary>The joined floor Link is on, if any, and its top left in the world.</summary>
    public FloorMap Floor => _map;
    public (int X, int Y) Corner => (_ox, _oy);

    /// <summary>Link is on a joined floor.</summary>
    public bool IsUp => _map != null;

    /// <summary>The game's room a number stands for: itself, or the one it is a copy of.</summary>
    public int Original(int room) => _maps.Select(x => x.Original(room)).Where(r => r >= 0).DefaultIfEmpty(room).First();

    // What was under way in a room.
    private int[] _work;
    // What was solid in its dark rooms.
    private string[] _solid;
    // The floor was up already in the state loaded.
    private bool _upInState;
    // How far Link was on it (see Save), null: not known.
    private int[] _steps;
    public readonly Leaving Leaving = new();

    // The joined floor Link is on, if any.
    private bool Find()
    {
        var m = Game.Memory;
        bool shown = m.player_is_indoors != 0 && m.main_module_index is Play or Interface or ViewCloses or ViewOpens or Dying;
        var map = shown && m.player_is_indoors != 0 ? _maps.Find(x => x.Original(_loaded.Room) >= 0) : null;
        if (map == _map)
            return map != null;
        // (From one floor on to the next: this one was not up in the state loaded.)
        if (map == null || _map != null)
            (_upInState, _steps) = (false, null);
        if (_map == null)
            (_goneRoom, _goneDark, Beside) = (-1, 0, (-1, new()));   // he comes from no floor: not from the one he was on before that
        Leave();
        if (map == null)
            return false;
        (_map, _placed, _frames, _here, _active) = (map, false, 0, -1, -1);
        (_room, _layer, _out, _inDoorway, _crossing, _switches, _thrown) = (-1, -1, StepOut, false, false, 0, 0);
        _bars = new Bars(map);
        _paths = new Paths(map);
        _beams = new Beams(map);
        _beams.Restore(_solid);
        _solid = null;
        _works.Restore(_work);
        if (_upInState)
            _scenes.Keep();
        _work = null;
        (_walked, _from, _hides) = (-1, -1, false);
        (_open, _reached) = (new bool[map.Doorways.Count], new bool[map.Zones.Count]);
        _shown = new float[map.Zones.Count];
        _dark = new float[map.Zones.Count];
        _ways = new float[map.Doorways.Count];
        _log($"on {map.Plan.Name}");
        return true;
    }

    // The floor's top left in the world, from the room Link comes into: where the game puts the joined rooms.
    private void Place(int room)
    {
        _ox = (Game.Link.X + 8 & ~0x1ff) - _map.RoomX(room);
        _oy = (Game.Link.Y + 12 & ~0x1ff) - _map.RoomY(room);
        _placed = true;
    }

    // The room he comes from while the view slides over, and how dark it was.
    private (int X, int Y)? _gone;
    private int _goneRoom = -1;
    private float _goneDark;

    /// <summary>The room he has left the floor from, and the floor's other quarters: the view still sees them as it slides off.</summary>
    public (int Room, List<Quarter> Quarters) Beside { get; private set; } = (-1, new());

    private List<Quarter> Around(Zone from)
    {
        const int Side = 512, Half = Side / 2;
        int left = from.X0 / Side * Side, top = from.Y0 / Side * Side;
        var quarters = new List<Quarter>();
        // (And one room further: the game shows what is beside them by their numbers.)
        for (int y = -Side; y < _map.Height * Side + Side; y += Half)
            for (int x = -Side; x < _map.Width * Side + Side; x += Half)
            {
                int zone = _map.ZoneAt(x, y);
                int room = zone < 0 ? -1 : _map.Zones[zone].Room;
                if (zone != from.Index)
                    quarters.Add(new Quarter(x - left, y - top, room, zone < 0 ? 0 : _shown[zone], zone < 0 ? 0 : _dark[zone]));
            }
        return quarters;
    }

    // The rooms seen beside those of the floor while the view slides over: he may come from a floor, or from outside of any.
    // (Where it is seen, not where its number would put it: some doors lead to a room of another row.)
    private List<(int, int, int)> Behind() => _placed ? new() : _gone is not var (x, y) ? Left()
        : _goneRoom >= 0 ? new() { (_goneRoom, x, y) } : Left().Take(1).Select(r => (r.Item1, x, y)).ToList();

    // The top left of the room that is coming in. While the view slides from one room to the next, Link is still in the one he
    // leaves, and the game's rooms are side by side as their numbers are.
    private (int X, int Y) Arriving(GameMemory m)
    {
        const int Slides = 2, Side = 512, Across = 16, Down = 32;
        int x = Game.Link.X + 8 & ~(Side - 1), y = Game.Link.Y + 12 & ~(Side - 1), room = _map.Original(m.dungeon_room_index);
        if (m.main_module_index != Play || m.submodule_index != Slides || room < 0)
            return (x, y);
        int dx = (room % Across - x / Side + Across / 2 & Across - 1) - Across / 2, dy = (room / Across - y / Side + Down / 2 & Down - 1) - Down / 2;
        if (Math.Abs(dx) + Math.Abs(dy) != 1)
            return (x, y);
        _gone = (x, y);
        return (x + dx * Side, y + dy * Side);
    }

    private void Locate()
    {
        int before = _active;
        int x = Game.Link.X + 8 - _ox, y = Game.Link.Y + 12 - _oy;
        if (!_placed && _gone != null)
        {
            // Not there yet: the part of it he comes into.
            int room = Game.Memory.dungeon_room_index;
            (x, y) = (Math.Clamp(x, _map.RoomX(room), _map.RoomX(room) + 511), Math.Clamp(y, _map.RoomY(room), _map.RoomY(room) + 511));
        }
        _here = _map.ZoneAt(x, y);
        if (_here >= 0 && (_active < 0 || !_inDoorway))
            _active = _here;
        if (_active != before && _active >= 0)
            _log($"in {_map.Zones[_active].Room:x} section {_map.Zones[_active].Section}");
    }

    private bool IsUnlocked(Doorway way) => !way.Lock || _progress.Opened.Contains(Progress.Key(_map, way));

    // The joined way the game is walking Link through, and where to.
    private (Doorway Way, Zone Into)? WalkedThrough()
    {
        int to = Game.Memory.force_move_any_direction & 0xf, x = Game.Link.X + 8 - _ox, y = Game.Link.Y + 12 - _oy;
        var way = _map.Doorways.Find(w => w.IsNear(x, y) && w.Vertical == ((to & 12) != 0));
        return way == null ? null : (way, _map.Zones[(to & 10) != 0 ? way.A : way.B]);
    }

    // The zones past the doorway he is in.
    private IEnumerable<int> Beyond()
    {
        int x = Game.Link.X + 8 - _ox, y = Game.Link.Y + 12 - _oy;
        return _active < 0 ? Array.Empty<int>() : _map.WaysOf(_active).Select(i => _map.Doorways[i]).Where(w => w.IsNear(x, y)).Select(w => w.Other(_active)).ToList();
    }

    private bool _crossing;
    // The switches of the doorway Link is in, and those thrown as he went from one room to the other in it.
    private int _switches, _thrown;

    // Half in the room he comes from, on a level that goes on into the next one: it is all of him that changes levels, once he is in.
    private bool IsAcross(int room)
    {
        const int Size = 15, Head = 8;
        int left = Game.Link.X - _ox, top = Game.Link.Y + Head - _oy, x0 = _map.RoomX(room), y0 = _map.RoomY(room);
        bool In(int x, int y) => x >= x0 && y >= y0 && x < x0 + 512 && y < y0 + 512;
        if (In(left, top) && In(left + Size, top + Size))
            return false;
        int level = Game.Memory.link_is_on_lower_level;
        for (int i = 0; i < 4; i++)
        {
            int x = left + (i & 1) * Size, y = top + (i >> 1) * Size;
            if (In(x, y) && _beams.At(level, x, y) != Solids.Free)
                return false;
        }
        return true;
    }

    // Between the two doors of a way, whatever tile he is on.
    private bool IsInTunnel()
    {
        int x = Game.Link.X + 8 - _ox, y = Game.Link.Y + 12 - _oy;
        return _map.Doorways.Exists(w => Math.Abs(w.Vertical ? w.X - x : w.Y - y) < 16 && Math.Abs(w.Vertical ? w.Y - y : w.X - x) < 32);
    }

    // The ways open now.
    private void SeeDoors(bool still)
    {
        if (_here < 0)
            return;
        bool inDoorway = _inDoorway;
        int x = Game.Link.X + 8 - _ox, y = Game.Link.Y + 12 - _oy, room = _map.Zones[_here].Room;
        bool look = still && !inDoorway && room == _map.Original(Game.Memory.dungeon_room_index) && _doors.AtRest(_map, _map.Zones[_here]);
        if (look)
        {
            _bars.See(room, _here);
            // Where he can walk, once in a while: a door or a floor may have changed it.
            if (_walked != _here || _frames % 16 == 0)
                if (_paths.Look(_map.Zones[_here], x, y + 4, Game.Memory.link_is_on_lower_level != 0 ? 1 : 0, i => Game.Memory.dung_bg2_attr_table[i]))
                    _walked = _here;
        }
        for (int i = 0; i < _open.Length; i++)
            _open[i] = IsUnlocked(_map.Doorways[i]) && !_bars.Shut(i, _here, x, y, inDoorway);
    }

    private void Reveal()
    {
        if (_here < 0)
            return;
        _progress.Revealed.Add(_map.Zones[_here].Id);
        int x = Game.Link.X + 8 - _ox, y = Game.Link.Y + 12 - _oy;
        for (int i = 0; i < _open.Length; i++)
        {
            var way = _map.Doorways[i];
            int other = way.Other(_here);
            if (other < 0 || !_open[i] || IsAround(i, _here))
                continue;
            int dx = way.X - x, dy = way.Y - y;
            if (Light.Peeks(way.Vertical ? dx : dy, way.Vertical ? dy : dx) && _progress.Revealed.Add(_map.Zones[other].Id))
                _log($"revealed {_map.Zones[other].Room:x} section {_map.Zones[other].Section}");
        }
    }

    // An open way to a zone whose door is closed, when he cannot walk to it from the zone before.
    private bool IsAround(int index, int from)
    {
        if (!_paths.IsCut(index, from) || _inDoorway && _map.Doorways[index].IsNear(Game.Link.X + 8 - _ox, Game.Link.Y + 12 - _oy))
            return false;
        int other = _map.Doorways[index].Other(from);
        for (int i = 0; i < _open.Length; i++)
            if (i != index && !_open[i] && _map.Doorways[i].Other(from) == other)
                return true;
        return false;
    }

    // Link has gone from a zone into the next.
    private void Come()
    {
        if (_here < 0 || _here == _from)
            return;
        int x = Game.Link.X + 8 - _ox, y = Game.Link.Y + 12 - _oy;
        int way = _map.Doorways.FindIndex(w => w.Other(_here) == _from && w.IsNear(x, y));
        if (_from >= 0 && way >= 0)
            _paths.Came(way, _here);
        _from = _here;
    }

    // What Link's place leads to through revealed rooms and open ways: closed doors shield the rest.
    private void Reach()
    {
        if (_here < 0)
            return;
        Array.Clear(_reached);
        _reached[_here] = true;
        for (bool more = true; more;)
        {
            more = false;
            for (int i = 0; i < _open.Length; i++)
            {
                var way = _map.Doorways[i];
                if (!_open[i] || _reached[way.A] == _reached[way.B])
                    continue;
                int next = _reached[way.A] ? way.B : way.A;
                if (!IsAround(i, way.Other(next)) && _progress.Revealed.Contains(_map.Zones[next].Id))
                    more = _reached[next] = true;
            }
        }
    }

    // The middles of the fires and torches that burn in the dark, on the floor.
    private (int X, int Y)[] Fires() => _map.Zones.Where((z, i) => _dark[i] > 0 && _shown[i] > 0).Select(z => z.Room).Distinct()
        .SelectMany(r => (_lit.TryGetValue(r, out var lit) ? _map.Fires[r].Concat(lit) : _map.Fires[r]).Select(t => (_map.RoomX(r) + t.X * 8 + 8, _map.RoomY(r) + t.Y * 8 + 8)))
        .ToArray();

    // What is under a floor is in sight: water seen through itself waits in the dark until it is not.
    private bool _under;

    private void Layer()
    {
        const byte Under = 0x20, Through = 0x62;
        if (_map.Background != RoomBackground.Translucent)
        {
            _under = false;
            return;
        }
        var v = Game.World.View;
        _under = _fit.IsUnder(_map, _here, (x0, y0, x1, y1) => x1 > v.X - _ox && x0 < v.X - _ox + v.Width && y1 > v.Y - _oy && y0 < v.Y - _oy + v.Height
            && _map.ZoneAt((x0 + x1) / 2, (y0 + y1) / 2) is >= 0 and var z && _shown[z] > 0);
        Game.Memory.CGADSUB_copy = _under ? Under : Through;
    }

    private void Fade()
    {
        bool boss = _here >= 0 && _map.Zones[_here].Boss;
        const float step = 1f / FadeFrames;
        for (int i = 0; i < _shown.Length; i++)
        {
            var z = _map.Zones[i];
            bool show = (_reached[i] || !_options.Hidden) && (!boss || i == _here) && !(_under && i != _here && _fit.IsThrough(z));
            // What Link comes into from outside is there from the start.
            _shown[i] = show ? _frames == 0 ? 1 : Math.Min(1, _shown[i] + step)
                             : Math.Max(0, _shown[i] - (boss ? 1f / BossFade : step));
            float dark = z.Dark ? _options.Darkness / 100f * Light.Dark(Math.Min(MostTorches, _map.Burning[z.Room] + (_lit.TryGetValue(z.Room, out var lit) ? lit.Length : 0))) : 0;
            _dark[i] = _frames == 0 ? dark : _dark[i] + Math.Clamp(dark - _dark[i], -0.03f, 0.03f);
        }
        for (int i = 0; i < _ways.Length; i++)
            _ways[i] = _open[i] && _options.DoorLight ? _frames == 0 ? 1 : Math.Min(1, _ways[i] + step) : Math.Max(0, _ways[i] - step);
    }
}
