using Triforge.Api;

namespace OpenInteriors;

/// <summary>What the game does as a room is loaded, for one Link walks into: its music, who waits there, enemies' pictures, floors only torches show.</summary>
public sealed class Scenes
{
    private const int Play = 7, Copies = 0x200;
    // The way from the castle to the Sanctuary, and those in it.
    private const int Sewer = 0x02, Sanctuary = 0x12, Priest = 0x73, Zelda = 0x76, Led = 1, Priestly = 1, Curtain = 2, Greeting = 1, Out = 84, Patience = 12, MovingPlatform = 0xed, Pond = 0x72;
    private const byte SewerMusic = 0x10, SanctuaryMusic = 0x14, Rain = 3, NoRain = 5;
    // Who is led out of the cell sees no more of the attic.
    private const int Attic = 0x64;
    // From here on a place across is that of a maker of sprites.
    private const int Unseen = 0xe0;
    private const byte Maiden = 6;
    // Two of the walls' last colors are the floor torches show.
    private const int FloorColor = 0x7b;
    private const ushort Light = 0x2940, Lighter = 0x4e60;
    // What a floor that goes along by itself has got to.
    private const int Rolled = 0x41a, RolledLength = 12, Effect = 0xad;
    // A room whose enemies need a sheet of pictures its neighbors have another in the place of: these go by the nearest.
    private const int Statues = 0x1b, FirstRoomSet = 64, FirstSlot = 0x5000, Near = 256, Tiles = 64, TileBytes = 24;

    private readonly Painter _painter;
    private int _room = -1, _stood = -1;
    private bool? _dressed;
    private FloorMap _map;
    private readonly byte[] _rolled = new byte[RolledLength];
    private bool _rolls, _met;
    private readonly Usher _usher = new();
    // Where Zelda set out for the priest.
    private int? _from;

    public Scenes(Painter painter, Func<int, int> original)
    {
        _painter = painter;
        Game.Sprites[(SpriteId)MovingPlatform].Behavior = new ByNumber(original, 0x24);
        Game.Sprites[(SpriteId)Pond].Behavior = new ByNumber(original, 0x115);
        Game.Sprites[(SpriteId)Priest].Behavior = _usher;
    }

    public void Clear()
    {
        (_room, _stood, _dressed, _map, _rolls, _met) = (-1, -1, null, null, false, false);
    }

    /// <summary>Before a game frame of play on a joined floor. <paramref name="room"/>: the one the game has loaded; <paramref name="x"/>, <paramref name="y"/>:
    /// Link, from the floor's top left; <paramref name="zone"/>: his part of it.</summary>
    public void Before(FloorMap map, int room, int x, int y, int zone)
    {
        var m = Game.Memory;
        _map = map;
        if (m.follower_indicator == Maiden && room == Attic && !Hack.On)
            m.follower_indicator = 0;
        if (HasChurch(map))
            Church(map, zone < 0 ? room : map.Zones[zone].Room, y - map.RoomY(Sanctuary));
        if (map.Rules.Values.Any(r => r.Unseen))
            Show(map, room);
        if (map.Plan.Rooms.Contains(Statues) && !Hack.On)
            Dress(map, x, y, zone);
        Roll(map, room);
        _room = room;
    }

    // ---- The Sanctuary ----

    // (A hack can have it in the same room, with the priest and her: Parallel Worlds does.)
    private static bool HasChurch(FloorMap map) => map.Plan.Rooms.Contains(Sanctuary)
        && (!Hack.On || new[] { Priest, Zelda }.All(kind => map.Sprites[Sanctuary].Any(p => p.Type == kind && !p.IsKeyDrop && p.B1 < Unseen)));

    // (By where Link is: setting them up makes the game take the Sanctuary for the loaded room for a frame.)
    private void Church(FloorMap map, int room, int inside)
    {
        var m = Game.Memory;
        int before = _stood;
        _stood = room;
        if (before >= 0 && room != before)
            m.music_control = room == Sanctuary ? SanctuaryMusic : SewerMusic;
        if (room == Sewer && m.sound_effect_ambient == Rain)
            m.sound_effect_ambient = NoRain;
        // The curtain before the way in is drawn aside for Link as he comes through, not before.
        if (room != Sanctuary || before == Sewer)
            foreach (var s in Game.Actors.Sprites)
                if ((int)s.GameType == Priest && s.VarE == Curtain && s.AiState == 0)
                    s.VarC = room == Sanctuary ? 1 : 0;
        // The game takes Link through the curtain and on into the hall as the room changes, and has the priest speak soon after. Here
        // he walks: the priest speaks as they come out from behind it, before he can go about in there.
        if (m.follower_indicator == Led)
            foreach (var s in Game.Actors.Sprites)
                if ((int)s.GameType == Priest && s.VarE == Priestly && s.Subtype2 == Greeting && s.AiState == 0 && s.State == SpriteState.Active)
                    s.Timer = room != Sanctuary || inside < Out ? Math.Max(s.Timer, Patience) : Math.Min(s.Timer, Patience);
        Escort((Sanctuary >> 4) * 512);
        // The game brings its own two in during the first frame: these take their place after it.
        if (before < 0)
            return;
        if (_met && !(room == Sanctuary && room != before && m.follower_indicator == Led))
            return;
        _met = true;
        int left = (Sanctuary & 15) * 512, top = (Sanctuary >> 4) * 512;
        foreach (var s in Game.Actors.Sprites.ToList())
            if ((int)s.GameType is Priest or Zelda && s.X >= left - 32 && s.X < left + 512 && s.Y >= top - 32 && s.Y < top + 512)
                s.State = SpriteState.Inactive;
        // Not there yet, the two of them are not to be met: the game would have her rescued by this alone, and in a wide picture
        // the priest would come to speak with Link still a room away. They are set up again as he comes in.
        _usher.IsEarly = room != Sanctuary && m.follower_indicator == Led;
        // (As long as she is led she is not rescued. Since Triforge 1.0.6 the game's own two set themselves up by their own room, wherever Link is.)
        if (m.follower_indicator == Led)
            Usher.Unmark();
        // First the one that says which room it is, then her: she looks whether he has come yet.
        if (Game.Sprites[(SpriteId)Priest].Spawn(left, top) is not { } first)
            return;
        first.State = SpriteState.Active;
        _usher.Slot = first.Slot;
        foreach (int kind in new[] { Zelda, Priest })
            foreach (var p in map.Sprites[Sanctuary].Where(p => p.Type == kind))
                if (Game.Sprites[(SpriteId)kind].Spawn(left + (p.B1 << 4 & 0x1ff), top + (p.B0 << 4 & 0x1ff)) is { } s)
                    (s.Floor, s.State) = (p.B0 >> 7, (SpriteState)8);
    }

    // Zelda goes to the priest from Link's side by steps that are counted out from where the game stops him, in the doorway. Here he is
    // further in when the priest speaks: each part of her way down the hall ends sooner, or she would come to stand below them.
    private void Escort(int top)
    {
        const int Doorway = 56, Far = 128, Way = 46, First = 21, Going = 1;
        var her = Game.Actors.Sprites.FirstOrDefault(s => (int)s.GameType == Zelda && s.State == SpriteState.Active && s.Subtype2 == Going && s.AiState == 0);
        if (her == null)
        {
            _from = null;
            return;
        }
        _from ??= her.Y;
        int late = _from.Value - top - Doorway;
        if (late is <= 0 or > Far - Doorway || her.VelocityY <= 0)
            return;
        int left = Math.Max(0, Way - late);
        if (her.Y >= _from + (her.VarA <= 1 ? left * First / Way : left))
            her.Timer = Math.Min(her.Timer, 1);
    }

    /// <summary>A state was loaded: they are there as they were.</summary>
    public void Keep() => _met = true;

    // The game sets people up by the number of the room it has loaded, one after the other. This one, the first, gives it theirs for
    // the rest of the frame.
    private sealed class Usher : Behavior
    {
        // The save's marks of her rescue: that it happened, and what it does to the castle's grounds.
        private const int CastleGrounds = 0x1b, Rescued = 4, Changed = 0x20, Stands = 2, Raised = 9;

        public int Slot = -1, Room = -1;
        /// <summary>Link leads her there, and is not in yet.</summary>
        public bool IsEarly;
        private byte _progress, _grounds, _held;

        /// <summary>Takes the marks of her rescue off the save.</summary>
        public static void Unmark()
        {
            var m = Game.Memory;
            m.sram_progress_flags = (byte)(m.sram_progress_flags & ~Rescued);
            m.Set_save_ow_event_info(CastleGrounds, (byte)(m.Get_save_ow_event_info(CastleGrounds) & ~Changed));
        }

        public override void Update(Actor actor)
        {
            if (Slot < 0 || (actor as Sprite)?.Slot != Slot)
            {
                actor.RunOriginal();
                return;
            }
            Slot = -1;
            ((Sprite)actor).State = SpriteState.Inactive;
            Room = Game.Memory.dungeon_room_index;
            (_progress, _grounds) = (Game.Memory.sram_progress_flags, Game.Memory.Get_save_ow_event_info(CastleGrounds));
            _held = Game.Memory.flag_is_link_immobilized;
            Game.Memory.dungeon_room_index = Sanctuary;
        }

        /// <summary>After the frame.</summary>
        public void Back()
        {
            if (Room < 0)
                return;
            Game.Memory.dungeon_room_index = (ushort)Room;
            Room = -1;
            if (!IsEarly)
                return;
            IsEarly = false;
            Game.Memory.sram_progress_flags = _progress;
            Game.Memory.Set_save_ow_event_info(CastleGrounds, _grounds);
            foreach (var s in Game.Actors.Sprites.ToList())
                if ((int)s.GameType == Zelda)
                    s.State = SpriteState.Inactive;
                else if ((int)s.GameType == Priest && s.VarE == Priestly && s.Subtype2 == Greeting)
                    (s.Subtype2, s.Timer, s.Y) = (Stands, 0, s.Y + Raised);
                // The curtain can have had its turn already, and hold Link while it opens.
                else if ((int)s.GameType == Priest && s.VarE == Curtain && s.AiState != 0)
                {
                    (s.VarC, s.AiState, s.Timer) = (0, 0, 0);
                    Game.Memory.flag_is_link_immobilized = _held;
                }
        }
    }

    // ---- Floors only torches show ----

    private void Show(FloorMap map, int room)
    {
        var m = Game.Memory;
        bool there = m.Get_aux_palette_buffer(FloorColor) == Light;
        if (room >= 0 && map.Rules[room].Unseen)
            there = Game.World.Lights.InvisibleFloorsShown || Enumerable.Range(0, 16).Any(i => (m.Get_dung_object_tilemap_pos(i) & 0x8000) != 0);
        else if (_room < 0)
            there = false;
        ushort a = there ? Light : (ushort)0, b = there ? Lighter : (ushort)0;
        if (m.Get_aux_palette_buffer(FloorColor) == a && m.Get_aux_palette_buffer(FloorColor + 1) == b)
            return;
        m.Set_main_palette_buffer(FloorColor, a);
        m.Set_aux_palette_buffer(FloorColor, a);
        m.Set_main_palette_buffer(FloorColor + 1, b);
        m.Set_aux_palette_buffer(FloorColor + 1, b);
        m.flag_update_cgram_in_nmi = 1;
    }

    // ---- Enemies' pictures ----

    private void Dress(FloorMap map, int x, int y, int zone)
    {
        int x0 = map.RoomX(Statues), y0 = map.RoomY(Statues);
        int far = Math.Max(Math.Max(x0 - x, x - x0 - 511), Math.Max(y0 - y, y - y0 - 511));
        bool by = zone >= 0 && (map.Zones[zone].Room == Statues || map.WaysOf(zone).Any(i => map.Zones[map.Doorways[i].Other(zone)].Room == Statues));
        if (map.Mixed)
            return;
        int own = Floors.Now(Statues).SpriteGraphics, shared = Floors.Shared(map.Plan.Rooms.Select(r => (int)Floors.Now(r).SpriteGraphics));
        _dressed ??= false;
        bool now = by && far < Near;
        if (now == _dressed)
            return;
        _dressed = now;
        var (theirs, others) = (Game.Graphics.SpriteSets.Get(FirstRoomSet + own), Game.Graphics.SpriteSets.Get(FirstRoomSet + shared));
        for (int slot = 0; slot < theirs.Length; slot++)
            if (theirs[slot] is { } a && others[slot] is { } b && a != b)
                Wear(slot, now ? a : b);
    }

    private void Wear(int slot, SpriteSheetId sheet)
    {
        // Three bits a dot in the game's file, four on the screen.
        var raw = Game.Graphics.SpriteSheets[sheet].Raw;
        var words = new ushort[Tiles * 16];
        for (int t = 0; t < Tiles; t++)
            for (int r = 0; r < 8; r++)
            {
                words[t * 16 + r] = (ushort)(raw[t * TileBytes + r * 2] | raw[t * TileBytes + r * 2 + 1] << 8);
                words[t * 16 + 8 + r] = raw[t * TileBytes + 16 + r];
            }
        const int Part = 256;
        for (int i = 0; i < words.Length; i += Part)
            _painter.Picture(FirstSlot + slot * words.Length + i, words[i..(i + Part)]);
    }

    // ---- A floor that goes along by itself ----

    // It goes on while Link is in the room next to it, from where it was.
    private void Roll(FloorMap map, int room)
    {
        if (room < 0 || !map.Rules.Values.Any(r => r.Rolls))
            return;
        var m = Game.Memory;
        if (_rolls && room != _room)
            for (int i = 0; i < RolledLength; i++)
                m.SetByte(Rolled + i, _rolled[i]);
        m.SetByte(Effect, (byte)RoomEffect.MovingFloor);
        m.dung_hdr_collision_2_mirror = (byte)RoomEffect.MovingFloor;
    }

    /// <summary>After it, first of all.</summary>
    public void Back()
    {
        _usher.Back();
        // As the priest speaks she steps out from behind Link, on the floor the game's first sprite is on: here that is one of any room.
        if (_stood != Sanctuary || Game.Memory.follower_indicator == Led)
            return;
        foreach (var s in Game.Actors.Sprites)
            if ((int)s.GameType == Zelda && s.Subtype2 == Priestly)
                s.Floor = 0;
    }

    /// <summary>After it.</summary>
    public void After(int room)
    {
        if (_map == null || room != _room)
            return;
        _rolls = true;
        for (int i = 0; i < RolledLength; i++)
            _rolled[i] = Game.Memory.Byte(Rolled + i);
    }

    // What does otherwise in one room, that the game knows by its number: platforms that do not take Link along the way the others do,
    // and the pond that takes rupees (the Pond of Happiness), not things thrown in.
    private sealed class ByNumber : Behavior
    {
        private readonly Func<int, int> _original;
        private readonly int _room;
        public ByNumber(Func<int, int> original, int room) => (_original, _room) = (original, room);

        public override void Update(Actor actor)
        {
            var m = Game.Memory;
            ushort room = m.dungeon_room_index;
            if (room < Copies || m.main_module_index != Play || _original(room) != _room)
            {
                actor.RunOriginal();
                return;
            }
            m.dungeon_room_index = (ushort)_room;
            try
            {
                actor.RunOriginal();
            }
            finally
            {
                m.dungeon_room_index = room;
            }
        }
    }
}
