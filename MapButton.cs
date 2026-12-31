using Triforge.Api;

namespace OpenInteriors;

/// <summary>Opens this mod's dungeon map in place of the game's: the button is taken before the game sees it.</summary>
public sealed class MapButton
{
    private const int NoDungeon = 0xff, Sewers = 0, Castle = 1, GameDungeons = 28, ItemOnX = 0x656, Features = 0x64c, ItemButtons = 2;

    private readonly Options _options;
    private readonly Director _director;
    private readonly Footsteps _steps;
    private readonly Func<int, int> _copy;
    private readonly Func<bool> _keysMoved;
    private readonly Action<string> _log;
    private readonly Action<Triforge.Presentation.Ui.UiPainter> _under;
    private MapArt _art;
    private MapPictures _pictures;
    private int _next, _changed, _away;
    private MapKey _last;
    private Buttons _taken;

    private static readonly Func<InputArgs, Buttons> OpensMap =
        typeof(InputArgs).GetProperty("MapButton") is { } it && it.PropertyType == typeof(Buttons) ? it.GetMethod.CreateDelegate<Func<InputArgs, Buttons>>() : null;

    public MapButton(Options options, Director director, Footsteps steps, Func<int, int> copy, Func<bool> keysMoved, Action<string> log,
        Action<Triforge.Presentation.Ui.UiPainter> under) =>
        (_options, _director, _steps, _copy, _keysMoved, _log, _under) = (options, director, steps, copy, keysMoved, log, under);

    public void Listen()
    {
        Game.Events.Input.Read.Subscribe(Read);
        Game.Events.Game.FileStarted.Subscribe(_ => Forget());
        Game.Events.Frame.Ended.Subscribe(_ => Step());
        Trial.Listen(WholeMap, _log);
        HudPictures.AddFixed(MapScreen.See);
        Task.Run(MakeReady);
    }

    // The runtime puts a method together when it is first called, which would make the first steps in a dungeon and the first opening
    // slow ones: it is done beside the game while that starts.
    private static void MakeReady()
    {
        const System.Reflection.BindingFlags All = System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var types = new Queue<Type>(new[] { typeof(MapArt), typeof(Sketch), typeof(RoomWords), typeof(RoomTiles), typeof(Sight), typeof(MapTile), typeof(MapShape), typeof(MapFacts),
            typeof(MapPictures), typeof(DungeonMap), typeof(MapScene), typeof(MapScreen), typeof(Boards), typeof(MapButton), typeof(LiveMap) });
        while (types.TryDequeue(out var type))
        {
            foreach (var nested in type.GetNestedTypes(All))
                types.Enqueue(nested);
            if (type.ContainsGenericParameters)
                continue;
            foreach (var method in type.GetMethods(All).Concat<System.Reflection.MethodBase>(type.GetConstructors(All)))
                if (!method.IsAbstract && !method.ContainsGenericParameters)
                    try
                    {
                        System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);
                    }
                    catch (Exception)
                    {
                        // (Then it is done when it is called.)
                    }
        }
    }

    private void Read(InputArgs input)
    {
        // (Until it is let go: the game would take it for pressed as the map closes.)
        if (_taken != Buttons.None && (input.Held & _taken) != 0)
        {
            input.Held &= ~_taken;
            return;
        }
        _taken = Buttons.None;
        // With an item on X, the map is on Select.
        // (Triforge 1.13.0 tells it itself: the player may have given the item on X a button of its own.)
        var button = OpensMap?.Invoke(input) ?? (Game.Memory.Byte(ItemOnX) != 0 && (Game.Memory.Byte(Features) & ItemButtons) != 0 ? Buttons.Select : Buttons.X);
        if (!_options.HdMap || (input.Pressed & button) == 0 || (input.Held & Buttons.Start) != 0 || !CanOpen() || Now() is not { } map)
            return;
        _taken = button;
        input.Held &= ~button;
        Game.Ui.Screens.Open(new MapScreen(map, _pictures, _options.SwapMap, _under));
    }

    /// <summary>Link is in one of the game's dungeons, whatever he does there, and the player has this mod's map on.</summary>
    public bool IsInDungeon
    {
        get
        {
            const int Playing = 7, Ending = 0x19, Title = 0x14;
            var m = Game.Memory;
            return _options.HdMap && m.main_module_index is >= Playing and < Ending and not Title && m.player_is_indoors != 0
                && (byte)m.cur_palace_index_x2 != NoDungeon && m.cur_palace_index_x2 < GameDungeons;
        }
    }

    /// <summary>He is played, on no stairs and in no door: what the game knows of the room is whole.</summary>
    public bool IsStill => Game.Memory.main_module_index == 7 && Game.Memory.submodule_index == 0 && (Game.Memory.dungeon_room_index & 0xff) != 0;

    /// <summary>The game's room, also on the way from one to the next.</summary>
    public int RoomNow => _director.Original(Game.Memory.dungeon_room_index);

    /// <summary>The game waits under a screen.</summary>
    public bool IsPaused => Environment.TickCount64 - _stepped > 200;
    private long _stepped;

    public MapPictures Pictures => _pictures;

    /// <summary>A number that is another one as soon as the map is: another room, something opened, found or beaten.</summary>
    public int State()
    {
        const int Pyramid = 0x5b;
        var m = Game.Memory;
        var hash = new HashCode();
        int here = _director.Original(m.dungeon_room_index);
        hash.Add(m.cur_palace_index_x2);
        hash.Add(Link().Room);
        hash.Add((m.link_dungeon_map, m.link_compass, m.link_bigkey, m.link_num_keys));
        hash.Add((m.sram_progress_indicator, m.Get_save_ow_event_info(Pyramid), _keysMoved(), _options.MovedKeys));
        if (MapPlan.Of(m.cur_palace_index_x2 >> 1, _log) is { } plan)
            foreach (var floor in plan.Floors)
                foreach (var room in floor.Rooms)
                    hash.Add((Kept(room.Room, here), _steps.In(room.Room)));
        return hash.ToHashCode();
    }

    private static bool CanOpen()
    {
        var m = Game.Memory;
        return m.main_module_index == 7 && m.submodule_index == 0 && (m.flag_custom_spell_anim_active | m.flag_is_link_immobilized | m.flag_block_link_menu) == 0
            && (m.dungeon_room_index & 0xff) != 0 && (byte)m.cur_palace_index_x2 != NoDungeon && m.cur_palace_index_x2 < GameDungeons;
    }

    /// <summary>The game's room Link is in, his place in it, and the walled part of it he is in.</summary>
    public (int Room, int X, int Y, (int X0, int Y0, int X1, int Y1) Part) Link()
    {
        const int Side = MapShape.Side;
        int x = Game.Link.X + 8, y = Game.Link.Y + 12;
        if (_director.Floor is { } floor && floor.ZoneAt(x - _director.Corner.X, y - _director.Corner.Y) is var at and >= 0)
        {
            var zone = floor.Zones[at];
            int left = floor.RoomX(zone.Room), top = floor.RoomY(zone.Room);
            return (zone.Room, x - _director.Corner.X - left, y - _director.Corner.Y - top, (zone.X0 - left, zone.Y0 - top, zone.X1 - left, zone.Y1 - top));
        }
        return (_director.Original(Game.Memory.dungeon_room_index), x & Side - 1, y & Side - 1, (0, 0, Side, Side));
    }

    /// <summary>After a frame: remembers where he is.</summary>
    private void Step()
    {
        const int Playing = 6, Outside = 9, Long = 1800;
        _stepped = Environment.TickCount64;
        if (Game.Memory.main_module_index < Playing)
            MakeReadyMore();
        // (Outdoors the rooms are kept for a while: he may have gone out by a wrong door.)
        if (Game.Memory.main_module_index == Outside && ++_away == Long)
            _art?.Keep(null);
        if (Game.Memory.main_module_index != 7 || Game.Memory.submodule_index != 0)
            return;
        _away = 0;
        var (room, x, y, part) = Link();
        _steps.Step(room, x, y, part);
        Prepare(room);
    }

    /// <summary>Gets the map ready while he plays, a small step a frame and the rest beside the game: from his floor on, and again what
    /// changes. (The room he is in only once it stays as it is: its doors go up and down.)</summary>
    private void Prepare(int here)
    {
        const int Still = 3;
        if (!_options.HdMap || (byte)Game.Memory.cur_palace_index_x2 == NoDungeon || Game.Memory.cur_palace_index_x2 >= GameDungeons
            || MapPlan.Of(Game.Memory.cur_palace_index_x2 >> 1, _log) is not { } plan)
            return;
        var art = Art(plan);
        if (art.GoParts())
            return;
        int own = Math.Max(0, plan.FloorOf(plan.Shown(here))), at = _next;
        for (int i = 0; i < plan.Floors.Count; i++)
        {
            int floor = (own + i) % plan.Floors.Count;
            var rooms = plan.Floors[floor].Rooms;
            if (at >= rooms.Count)
            {
                at -= rooms.Count;
                continue;
            }
            var room = rooms[at];
            var key = DungeonMap.KeyOf(plan, art, floor, room, Kept(room.Room, _director.Original(Game.Memory.dungeon_room_index)), _steps.In(room.Room));
            if (room.Room == here)
            {
                _changed = key == _last ? _changed + 1 : 0;
                _last = key;
                if (_changed < Still)
                {
                    // (Looked at again and again, but not in the way of the others.)
                    _next++;
                    return;
                }
            }
            if (!art.Go(room, key, 1))
                _next++;
            return;
        }
        _next = 0;
    }

    private void Forget()
    {
        _art?.Keep(null);
        _plan = null;
    }

    // What the first map takes from the game, once: while the title and the files are shown a frame that comes late is not seen.
    private int _ready;
    private void MakeReadyMore()
    {
        const int Dungeons = GameDungeons / 2;
        if (!_options.HdMap || _ready > Dungeons + 1)
            return;
        if (_ready < Dungeons)
            MapPlan.Of(_ready++, _log);
        else if (_ready == Dungeons)
        {
            Dwellers.Blue();
            _ready++;
        }
        else if (!(_art ??= new MapArt(_options, _log)).GoParts() && _art.HasParts)
        {
            var parts = _art.Parts();
            _ = new MapPictures(parts);
            MapScreen.RehearseLetters();
            _art.Rehearse(() => MapScreen.Rehearse(parts[0]));
            _ready++;
        }
    }

    private MapPlan _plan;
    private MapArt Art(MapPlan plan)
    {
        _art ??= new MapArt(_options, _log);
        if (_plan != plan)
            _art.Keep(_plan = plan);
        return _art;
    }

    /// <summary>What is kept of a room, with what has changed since Link came in.</summary>
    private int Kept(int room, int here)
    {
        const int Rest = 0xff0, Doors = 0xf000;
        var m = Game.Memory;
        return Sight.Kept(room, _copy(room)) | (room == here ? m.dung_savegame_state_bits >> 4 & Rest | m.dung_door_opened & Doors : 0);
    }

    /// <summary>The map of the dungeon he is in, null when there is none.</summary>
    public DungeonMap Now() => Now(_steps.In, null);

    /// <summary>For the benchmark: with every room seen and nothing drawn yet, so it has as much to do on every run.</summary>
    private MapScreen WholeMap()
    {
        return _options.HdMap && CanOpen() && Now(_ => 0xf, new MapArt(_options, _log)) is { } map ? new MapScreen(map, _pictures, _options.SwapMap, _under) : null;
    }

    private DungeonMap Now(Func<int, int> been, MapArt art)
    {
        int dungeon = Game.Memory.cur_palace_index_x2 >> 1;
        if (MapPlan.Of(dungeon, _log) is not { } plan)
            return null;
        art ??= Art(plan);
        _pictures = new MapPictures(art.Parts());
        int here = _director.Original(Game.Memory.dungeon_room_index);
        var (room, x, y, _) = Link();
        var keys = !_keysMoved() ? DungeonMap.KeyCount.Places
            : _options.MovedKeys && !Game.World.Dungeons.UseUniversalKeys ? DungeonMap.KeyCount.Held : DungeonMap.KeyCount.Hidden;
        var keysOf = dungeon is Sewers or Castle ? new[] { Sewers, Castle }.Select(d => MapPlan.Of(d, _log)).Where(p => p != null).ToArray() : new[] { plan };
        return new DungeonMap(plan, art, _pictures, r => Kept(r, here), been, (room, x, y), keys, keysOf);
    }
}
