using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The Randomizer beside this mod. It knows the game's places by their rooms' numbers and puts what a seed changes in the game's
/// own rooms, and a joined room is a copy with a number of its own. So its events are told the game's number, and the copies are
/// made again from the rooms as the seed has them. Without it, none of this does anything.
/// </summary>
public sealed class Randomized
{
    private const string Other = "Randomizer";
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>An event of a copy is being told once more, as the game's room's.</summary>
    public static bool Again { get; private set; }

    private readonly Builder _builder;
    private readonly List<FloorMap> _maps;
    private readonly Progress _progress;
    private readonly Director _director;
    private readonly Action<string> _log;
    private readonly Wardrobe _wardrobe;
    // What the copies were last made from.
    private readonly Dictionary<int, long> _made = new();
    private bool _looked, _on, _check;
    /// <summary>The Randomizer is there: items are not where the game has them.</summary>
    public bool IsOn => _on;
    // The copy's number, while the others are told the game's.
    private int _depth, _copy = -1, _told;

    // (The API lets no mod write these two: found by name, and done without if they are not there.)
    private static readonly PropertyInfo Source = typeof(ItemGivingArgs).GetProperty("Source", Hidden), PickedIn = typeof(PickingUpArgs).GetProperty("Room", Hidden);
    private static readonly MethodInfo Raise = typeof(GameEvent<RoomArgs>).GetMethod("Raise", Hidden, new[] { typeof(RoomArgs) });

    public Randomized(Builder builder, List<FloorMap> maps, Progress progress, Director director, Action<string> log) =>
        (_builder, _maps, _progress, _director, _log, _wardrobe) = (builder, maps, progress, director, log, new Wardrobe(log));

    /// <summary>From the mod's loading, before the Randomizer's: these come ahead of its own. Once all mods are there, what comes after them.</summary>
    public void Listen()
    {
        if (_maps.Count == 0)
            return;
        var events = Game.Events;
        events.Frame.Starting.Subscribe(_ => { Look(); Step(); Tell(); });
        events.Frame.Ended.Subscribe(_ => { if (_on) _wardrobe.Step(_director.Floor); Tell(); });
        events.Text.Showing.Subscribe(_ => Tell());
        events.Player.ItemGiving.Subscribe(a =>
        {
            if (_on && a.Source.Room is { } room && Named(room, a.Source.Sprite) is { } game)
                Write(Source, a, a.Source with { Room = game });
            Tell();
        });
        events.Sprites.PickingUp.Subscribe(a =>
        {
            if (_on && a.Room is { } room && Named(room, a.Sprite) is { } game)
                Write(PickedIn, a, game);
            Tell();
        });
        events.World.RoomDrawn.Subscribe(a => TellAgain(events.World.RoomDrawn, a));
        events.World.RoomEntered.Subscribe(a => TellAgain(events.World.RoomEntered, a));
        events.Program.WhilePaused.Subscribe(_ => _check = true);   // a seed is chosen on a screen of its own
    }

    private void Look()
    {
        if (_looked)
            return;
        _looked = true;
        if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == Other))
            return;
        if (Source?.SetMethod == null || PickedIn?.SetMethod == null || Raise == null)
            _log("this version of Triforge does not let a room be named for the Randomizer: its items will not all be found");
        var events = Game.Events;
        events.Frame.Starting.Subscribe(_ => Untell());
        events.Frame.Ended.Subscribe(_ => Untell());
        events.Text.Showing.Subscribe(_ => Untell());
        events.Player.ItemGiving.Subscribe(_ => Untell());
        events.Sprites.PickingUp.Subscribe(_ => Untell());
        events.Game.FileStarted.Subscribe(_ => Check());
        events.Game.StateLoaded.Subscribe(_ => Check());
        Floors.Live = true;
        _rooms = _maps.SelectMany(m => m.Plan.Rooms).ToArray();
        foreach (int room in _rooms)
            _made[room] = Sum(Game.World.Rooms[(RoomId)room].Original);
        // (On from the next event on: those above are not called for this one.)
        _on = _check = _first = true;
        _log("made to go with the Randomizer");
    }

    private bool _first;
    private int[] _rooms;
    private int _next;

    private void Step()
    {
        if (!_on)
            return;
        // (And one room a frame, should it change them at another moment.)
        _next = (_next + 1) % _rooms.Length;
        if (_check || Sum(Game.World.Rooms[(RoomId)_rooms[_next]].Definition) != _made[_rooms[_next]])
            Check();
        if (Game.Memory.main_module_index > 5)
            _progress.Match();
        Wrap();
    }

    // ---- The game's number told ----

    /// <summary>The game's room a place in a joined one is in: the one under <paramref name="sprite"/>, or Link's.</summary>
    private Room Named(Room room, Sprite sprite)
    {
        int id = (int)room.Id;
        if (_director.Original(id) == id)
            return null;
        if (sprite != null)
        {
            int under = id & 0xff00 | (sprite.Y >> 9 & 15) << 4 | sprite.X >> 9 & 15;
            if (_director.Original(under) != under)
                id = under;
        }
        return Game.World.Rooms[(RoomId)_director.Original(id)];
    }

    private void Tell()
    {
        if (!_on || _first)
        {
            _first = false;
            return;
        }
        if (_depth++ > 0 || Game.Memory.player_is_indoors == 0)
            return;
        int room = Game.Memory.dungeon_room_index, game = _director.Original(room);
        if (game == room)
            return;
        (_copy, _told) = (room, game);
        Game.Memory.dungeon_room_index = (ushort)game;
    }

    private void Untell()
    {
        if (_depth == 0 || --_depth > 0 || _copy < 0)
            return;
        if (Game.Memory.dungeon_room_index == _told)
            Game.Memory.dungeon_room_index = (ushort)_copy;
        _copy = -1;
    }

    private void TellAgain(GameEvent<RoomArgs> what, RoomArgs a)
    {
        if (!_on || Again || Raise == null || Named(a.Room, null) is not { } game)
            return;
        Again = true;
        try { Raise.Invoke(what, new object[] { new RoomArgs(game) }); }
        finally { Again = false; }
    }

    private static void Write(PropertyInfo what, object on, object value)
    {
        if (what?.SetMethod != null)
            what.SetValue(on, value);
    }

    // ---- What it is asked by a room ----

    private readonly Asked<Func<ItemSource, ReceiptId, ModImage>> _picture = new();
    private readonly Asked<Func<ItemSource, ReceiptId, ReceiptId?>> _standing = new();
    private readonly Asked<Func<ShopPlace, ShopWare>> _wares = new();
    private readonly Asked<Func<RoomId, AreaId, bool>> _hidden = new(), _silent = new();
    private readonly Asked<Func<RoomId, AreaId, bool?>> _dark = new();

    // It sets them anew with each seed.
    private void Wrap()
    {
        var looks = Game.Items.Looks;
        if (_picture.Over(looks.StandingPicture, (lies, item) => _picture.Ask(f => f(Lying(lies), item))) is { } picture)
            looks.StandingPicture = picture;
        if (_standing.Over(looks.Standing, (lies, item) => _standing.Ask(f => f(Lying(lies), item))) is { } standing)
            looks.Standing = standing;
        var shops = Game.Shops;
        if (_wares.Over(shops.Wares, place => _wares.Ask(f => f(place with { Room = InGame(place.Room) }))) is { } wares)
            shops.Wares = wares;
        if (_hidden.Over(shops.KeeperHidden, (room, area) => _hidden.Ask(f => f(InGame(room), area))) is { } hidden)
            shops.KeeperHidden = hidden;
        if (_silent.Over(shops.KeeperSilent, (room, area) => _silent.Ask(f => f(InGame(room), area))) is { } silent)
            shops.KeeperSilent = silent;
        if (_dark.Over(shops.KeeperDark, (room, area) => _dark.Ask(f => f(InGame(room), area))) is { } dark)
            shops.KeeperDark = dark;
    }

    private RoomId InGame(RoomId room) => (RoomId)_director.Original((int)room);
    private ItemSource Lying(ItemSource s) => s.Room is { } room && Named(room, s.Sprite) is { } game ? s with { Room = game } : s;

    // ---- What a seed puts in the rooms ----

    private void Check()
    {
        _check = false;
        Floors.MakeSets();
        int renewed = 0;
        foreach (var map in _maps)
        {
            bool changed = false;
            foreach (int room in map.Plan.Rooms)
            {
                long sum = Sum(Game.World.Rooms[(RoomId)room].Definition);
                changed |= _made[room] != sum;
                _made[room] = sum;
            }
            if (!changed)
                continue;
            _builder.Renew(map);
            renewed++;
        }
        _wardrobe.Paint(_maps);
        if (renewed > 0)
            _log($"{renewed} floors made again with what the Randomizer changed in them");
    }

    // (Ways lead to the copies in ours and not in its: left out.)
    private static long Sum(RoomDefinition d)
    {
        long sum = 17;
        void Add(long v) => sum = sum * 1000003 + v;
        Add(d.SpriteGraphics);
        foreach (int set in Game.Graphics.SpriteSets.Get(64 + (d.SpriteGraphics & 63)).Select(s => (int)(s ?? 0)))
            Add(set);
        Add(d.SortsSpritesByFloor ? 1 : 0);
        foreach (var s in d.Sprites)
            Add(s.B0 | s.B1 << 8 | s.Type << 16);
        Add(-1);
        foreach (var s in d.Secrets)
            Add(s.Position | s.Data << 16);
        Add(-2);
        foreach (var c in d.Chests)
            Add((int)c.Item * 2 + (c.IsBig ? 1 : 0));
        foreach (var l in d.Doors)
        {
            Add(-3);
            foreach (var x in l)
                Add(x.Lo | x.Type << 8);
        }
        foreach (var l in d.Objects)
        {
            Add(-4);
            foreach (var o in l)
                Add(o.GetHashCode());
        }
        return sum;
    }
}
