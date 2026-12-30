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
    private readonly Sight _sight;
    private MapArt _art;
    private MapPictures _pictures;
    private Buttons _taken;

    public MapButton(Options options, Director director, Footsteps steps, Func<int, int> copy, Func<bool> keysMoved, Action<string> log) =>
        (_options, _director, _steps, _copy, _keysMoved, _log, _sight) = (options, director, steps, copy, keysMoved, log, new Sight(options));

    public void Listen()
    {
        Game.Events.Input.Read.Subscribe(Read);
        Game.Events.Game.FileStarted.Subscribe(_ => _art = null);
        Game.Events.Frame.Ended.Subscribe(_ => Step());
        Trial.Listen(WholeMap, _log);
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
        var button = Game.Memory.Byte(ItemOnX) != 0 && (Game.Memory.Byte(Features) & ItemButtons) != 0 ? Buttons.Select : Buttons.X;
        if (!_options.HdMap || (input.Pressed & button) == 0 || (input.Held & Buttons.Start) != 0 || !CanOpen() || Now() is not { } map)
            return;
        _taken = button;
        input.Held &= ~button;
        Game.Ui.Screens.Open(new MapScreen(map, _pictures, _options.SwapMap));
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
        if (Game.Memory.main_module_index != 7 || Game.Memory.submodule_index != 0)
            return;
        var (room, x, y, part) = Link();
        _steps.Step(room, x, y, part);
    }

    /// <summary>What is kept of a room, with what has changed since Link came in.</summary>
    private int Kept(int room, int here)
    {
        const int Rest = 0xff0, Doors = 0xf000;
        var m = Game.Memory;
        return Sight.Kept(room, _copy(room)) | (room == here ? m.dung_savegame_state_bits >> 4 & Rest | m.dung_door_opened & Doors : 0);
    }

    /// <summary>The map of the dungeon he is in, null when there is none.</summary>
    public DungeonMap Now() => Now(_steps.In);

    /// <summary>For the benchmark: with every room seen and nothing drawn yet, so it has as much to do on every run.</summary>
    private MapScreen WholeMap()
    {
        _art = null;
        return _options.HdMap && CanOpen() && Now(_ => 0xf) is { } map ? new MapScreen(map, _pictures, _options.SwapMap) : null;
    }

    private DungeonMap Now(Func<int, int> been)
    {
        int dungeon = Game.Memory.cur_palace_index_x2 >> 1;
        if (MapPlan.Of(dungeon, _log) is not { } plan)
            return null;
        _art ??= new MapArt(_options);
        _pictures = new MapPictures(_sight);
        int here = _director.Original(Game.Memory.dungeon_room_index);
        var (room, x, y, _) = Link();
        var keys = !_keysMoved() ? DungeonMap.KeyCount.Places
            : _options.MovedKeys && !Game.World.Dungeons.UseUniversalKeys ? DungeonMap.KeyCount.Held : DungeonMap.KeyCount.Hidden;
        var keysOf = dungeon is Sewers or Castle ? new[] { Sewers, Castle }.Select(d => MapPlan.Of(d, _log)).Where(p => p != null).ToArray() : new[] { plan };
        return new DungeonMap(plan, _art, _pictures, r => Kept(r, here), been, (room, x, y), keys, keysOf);
    }
}
