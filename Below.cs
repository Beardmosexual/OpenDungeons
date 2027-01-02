using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Pits the game shows a patterned floor in: the room Link falls into is seen there instead, as it is now and with who is in it,
/// smaller and darker as it is further down, and it goes by slower than the floor he is on.
/// </summary>
public sealed class Below
{
    private const int GameRooms = 0x128, Side = Sight.Side, Small = 349, HalfWidth = 128, HalfHeight = 112, Pit = 0x20, Cracked = 0x62, Depth = 8, Liquid = 11;
    private const int FirstColor = 32, Colors = 128, Levels = 16;
    private const float Light = 0.6f;
    private const int Behind = -0x10000, FireReach = 60;

    private sealed class View
    {
        public int Kept;
        public uint[] Picture;
        // The light of its lamps, for each pixel of it.
        public float[] Lamps;
        // The parts of it that a fire down there lights, by the fire, where it has got to, and how far the colors have faded in.
        public readonly Dictionary<(int, int, int), (ModImage Image, int X, int Y)> Fires = new();
        // By how far the screen's colors have faded in.
        public readonly Dictionary<int, ModImage> Shades = new();
    }

    private readonly Options _options;
    private readonly Func<int, int> _original, _now;
    private readonly Loaded _loaded;
    private readonly Sight _sight;
    private readonly Dwellers _dwellers;
    // The room below each of the game's rooms that has such pits.
    private readonly Dictionary<int, int> _rooms = new();
    // Those drawn with their pattern, as this was off.
    private readonly HashSet<int> _plain = new();
    // Rooms as they are with the crystal switches one way and the other.
    private readonly Dictionary<(int Room, bool Turned), View> _views = new();
    // Where the pits over a room are, by its tiles.
    private readonly Dictionary<int, bool[]> _pits = new();
    private readonly Dictionary<int, bool> _pegs = new();
    private readonly Dictionary<int, HashSet<ushort>> _patterns = new();
    // Who is down there, by picture and how bright.
    private readonly Dictionary<(ModImage, int), ModImage> _figures = new();
    private readonly ModImage _black = new(Side, Side, Enumerable.Repeat(0xff000000u, Side * Side).ToArray());

    /// <summary><paramref name="original"/>: the game's room a number stands for; <paramref name="now"/>: the other way round.</summary>
    public Below(Options options, Func<int, int> original, Func<int, int> now, Loaded loaded, Dwellers dwellers)
    {
        (_options, _original, _now, _loaded, _dwellers, _sight) = (options, original, now, loaded, dwellers, new Sight(options));
        for (int r = 0; r < GameRooms; r++)
        {
            var d = Game.World.Rooms[(RoomId)r].Original;
            int to = (int)d.HoleDestination;
            to = to > 0xff ? to : r & 0x100 | to;
            if (d.Background == RoomBackground.Parallax && !d.PitsHurt && IsDark(d) && (to & 0xff) != 0 && to < GameRooms
                && Game.World.Rooms[(RoomId)to].Original.Background != RoomBackground.Dark)
                _rooms[r] = to;
        }
        Game.Events.World.RoomDrawn.Subscribe(e => Drawn((int)e.Room.Id));
    }

    // Its pattern stands for the dark of a pit. Lava and water do not, nor what else a hack has under its floors (red floors seen in a flash).
    private static bool IsDark(RoomDefinition d) => (int)d.Floor2 != Liquid && (!Hack.On || (int)d.Floor2 == Depth);

    // Its pattern is left out as the game draws it.
    private void Drawn(int id)
    {
        if (Randomized.Again)
            return;
        int room = _original(id);
        if (!_rooms.TryGetValue(room, out int to))
            return;
        if (!_options.FloorBelow)
        {
            _plain.Add(room);
            return;
        }
        _plain.Remove(room);
        var m = Game.Memory;
        var kinds = Enumerable.Range(0, Painter.Level).Select(i => Painter.Behavior(m.Get_dung_bg2(i))).ToArray();
        if (!kinds.Any(k => k is Pit or Cracked))
            return;
        _pits.TryAdd(to, kinds.Select(k => k == Pit).ToArray());
        var pattern = PatternOf(room);
        // (What else is on that level goes by with it, at another speed than the floor: in a joined room it stays in its place.)
        bool alone = id == room;
        for (int i = 0; i < Painter.Level; i++)
            if (alone || pattern.Contains(m.Get_dung_bg1(i)))
                m.Set_dung_bg1(i, Painter.Nothing);
    }

    private HashSet<ushort> PatternOf(int room) => _patterns.TryGetValue(room, out var known) ? known : _patterns[room] = Sight.PatternOf(room);

    /// <summary>After a game frame. <paramref name="map"/>: the joined floor he is on, its top left in the world with it.</summary>
    public void After(FloorMap map, int originX, int originY)
    {
        var m = Game.Memory;
        // As he dies the game puts red, then its text, in the room's place, until a fairy brings him back.
        const int Dying = 0x12, RoomGone = 4, RoomBack = 13;
        if (m.player_is_indoors == 0 || !Game.Graphics.IsHudShown
            || m.main_module_index == Dying && m.submodule_index is >= RoomGone and < RoomBack)
            return;
        _dwellers.Step();
        int here = _original(_loaded.Room), x = m.BG2HOFS_copy2, y = m.BG2VOFS_copy2;
        bool turned = m.orange_blue_barrier_state != 0;
        bool Has(int room) => _rooms.ContainsKey(room) && !_plain.Contains(room);
        // (A state from before may have it.)
        if (Has(here) && PatternOf(here) is var pattern && (pattern.Contains(m.Get_dung_bg1(0)) || pattern.Contains(m.Get_dung_bg1(Painter.Level - 1))))
            _plain.Add(here);
        var rooms = map != null ? map.Plan.Rooms.Select(r => (Room: r, X: originX + map.RoomX(r), Y: originY + map.RoomY(r)))
            : new[] { (Room: here, X: x + HalfWidth & ~(Side - 1), Y: y + HalfHeight & ~(Side - 1)) };
        var seen = rooms.Where(r => Math.Abs(r.X + Side / 2 - x - HalfWidth) < Side && Math.Abs(r.Y + Side / 2 - y - HalfHeight) < Side).ToList();
        // Made as the rooms come in, not as Link walks up to them.
        foreach (var r in rooms)
            if (Has(r.Room) && _pits.ContainsKey(_rooms[r.Room]))
            {
                int to = _rooms[r.Room];
                Known(to, turned);
                if (_pegs.TryGetValue(to, out bool pegs) ? pegs : _pegs[to] = Sight.HasPegs(to))
                    Known(to, !turned);
            }
        var with = seen.Where(r => Has(r.Room)).ToList();
        if (with.Count == 0)
        {
            foreach (var view in _views.Values)
            {
                view.Shades.Clear();
                view.Fires.Clear();
            }
            _figures.Clear();
            return;
        }
        int level = Faded();
        foreach (var r in with)
        {
            int to = _rooms[r.Room], left = HalfWidth + Down(r.X - x - HalfWidth), top = HalfHeight + Down(r.Y - y - HalfHeight);
            var view = Known(to, turned);
            if (!view.Shades.TryGetValue(level, out var shade))
                view.Shades[level] = shade = new ModImage(Small, Small, Part(view, 0, 0, Small, Small, level, default));
            Game.Graphics.DrawBackdrop(shade, 0, left, top);
            foreach (var f in _dwellers.Fires(to, view.Kept))
            {
                if (!view.Fires.TryGetValue((f.Index, f.Step, level), out var part))
                    view.Fires[(f.Index, f.Step, level)] = part = Around(view, f, level);
                Game.Graphics.DrawBackdrop(part.Image, 0, left + part.X, top + part.Y);
            }
            foreach (var p in _dwellers.In(to, view.Kept))
            {
                int px = left + Near(p.X - p.OriginX), py = top + Near(p.Y - p.OriginY);
                var figure = Figure(p, level);
                if (!p.Flame)
                    Game.Graphics.DrawBackdrop(figure, 0, px, py);
                // A sprite behind all there is of this floor: the game lights nothing by it.
                else if (px + figure.Width / 2 + x - r.X is >= 0 and < Side && py + figure.Height / 2 + y - r.Y is >= 0 and < Side)
                    Game.Graphics.DrawWorldStanding(figure, 0, px + x, py + y, footY: Behind, priority: 0);
            }
        }
        // Nothing of it in other rooms.
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                foreach (var r in with)
                    if (!with.Any(w => w.X == r.X + dx * Side && w.Y == r.Y + dy * Side))
                        Game.Graphics.DrawBackdrop(_black, 0, r.X + dx * Side - x, r.Y + dy * Side - y);
        Circle(x);
    }

    // As the circle opens around Link past a door or closes on him, the game hides only its own layers outside it: what is behind
    // them would show there, so it is made black. Near him the circle has the game's size. Farther out it grows faster, to reach
    // the sides of a wide picture. Its rim here is a pixel inside the game's.
    private static void Circle(int cameraX)
    {
        const int Walking = 7, Opens = 0x0f, Closing = 0x0f, Near = 35, Largest = 126, Screen = 256;
        var m = Game.Memory;
        if (!(m.main_module_index == Walking && m.submodule_index == Opens || m.main_module_index == Closing))
            return;
        var view = Game.World.View;
        int top = (short)m.spotlight_y_lower, size = (short)(m.spotlight_y_upper - m.spotlight_y_lower) / 2, middleX = (short)m.spotlight_var3, middleY = top + size;
        int left = view.X - cameraX, upper = view.Y - m.BG2VOFS_copy2;
        double high = size;
        if (size > Near && view.Width > Screen)
            high = Near + (size - Near) * (Math.Max(Largest, Math.Max(middleX - left, left + view.Width - middleX) / 2.0 + 2) - Near) / (Largest - Near);
        var black = new uint[view.Width * view.Height];
        for (int row = 0; row < view.Height; row++)
        {
            double far = upper + row - middleY;
            int half = Math.Abs(far) < high ? (int)(2 * Math.Sqrt(high * high - far * far)) - 1 : -1, from = middleX - left - half, to = middleX - left + half;
            for (int column = 0; column < view.Width; column++)
                if (half < 0 || column < from || column > to)
                    black[row * view.Width + column] = 0xff000000;
        }
        Game.Graphics.DrawBackdrop(new ModImage(view.Width, view.Height, black), 0, left, upper);
    }

    private static int Down(int distance) => (int)Math.Floor(distance * (Small / (float)Side));
    private static int Near(float distance) => (int)MathF.Round(distance * Small / Side);

    /// <summary>How much of its light the room has, 0 to 1, while the game fades it.</summary>
    public static float Fade => Faded() / (float)Levels;

    // How much of its colors the room has: the game fades them from one to the next.
    private static int Faded()
    {
        int now = 0, whole = 0;
        for (int i = FirstColor; i < Colors; i++)
        {
            now += Sum(Game.Memory.Get_main_palette_buffer(i));
            whole += Sum(Game.Memory.Get_aux_palette_buffer(i));
        }
        return whole == 0 ? Levels : Math.Clamp((now * Levels + whole / 2) / whole, 0, Levels);
    }

    private static int Sum(int c) => (c & 31) + (c >> 5 & 31) + (c >> 10 & 31);

    private View Known(int room, bool turned)
    {
        int kept = Sight.Kept(room, _now(room));
        if (_views.TryGetValue((room, turned), out var view) && view.Kept == kept)
            return view;
        _dwellers.Ready(room);
        var whole = _sight.Of(room, kept, turned, _pits.GetValueOrDefault(room));
        var cells = Glimmer.Lamps(room, whole);
        var lamps = new float[Small * Small];
        for (int i = 0; i < lamps.Length; i++)
            lamps[i] = Glimmer.At(cells, (i % Small + 0.5f) * Side / Small, (i / Small + 0.5f) * Side / Small);
        return _views[(room, turned)] = new View { Kept = kept, Picture = Smaller(whole, Side, Side).Pixels, Lamps = lamps };
    }

    // A part of the room in the light there is, a fire's with it.
    private static uint[] Part(View view, int left, int top, int width, int height, int level, Dwellers.Fire fire)
    {
        var px = new uint[width * height];
        var color = Shade.ColorOf(fire.Of);
        var from = fire.At?.Select(p => (X: p.X * Small / Side, Y: p.Y * Small / Side)).ToArray();
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float near = 0;
                if (from != null)
                    foreach (var p in from)
                        near = Math.Max(near, OpenInteriors.Light.Spark(left + x + 0.5f - p.X, top + y + 0.5f - p.Y, FireReach * Small / Side));
                int at = (top + y) * Small + left + x;
                px[y * width + x] = Glimmer.Lit(view.Picture[at], Light * level / Levels, view.Lamps[at], near, color);
            }
        return px;
    }

    private static (ModImage, int, int) Around(View view, Dwellers.Fire fire, int level)
    {
        int Edge(float at, int way) => Math.Clamp((int)((at + way * FireReach) * Small / Side) + (way > 0 ? 1 : 0), 0, Small);
        int left = Math.Min(Edge(fire.At.Min(p => p.X), -1), Small - 1), top = Math.Min(Edge(fire.At.Min(p => p.Y), -1), Small - 1);
        int width = Math.Max(1, Edge(fire.At.Max(p => p.X), 1) - left), height = Math.Max(1, Edge(fire.At.Max(p => p.Y), 1) - top);
        return (new ModImage(width, height, Part(view, left, top, width, height, level, fire)), left, top);
    }

    private ModImage Figure(Dwellers.Piece p, int level)
    {
        int key = p.Flame ? level + Levels + 1 : level;
        if (_figures.TryGetValue((p.Image, key), out var known))
            return known;
        var (pixels, width, height) = Smaller(p.Image.GetPixels(), p.Image.Width, p.Image.Height);
        return _figures[(p.Image, key)] = new ModImage(width, height, Lit(pixels, (p.Flame ? 1 : Light) * level / Levels));
    }

    private static uint[] Lit(uint[] picture, float light) => Array.ConvertAll(picture, c =>
        c & 0xff000000 | (uint)((c & 0xff) * light) | (uint)((c >> 8 & 0xff) * light) << 8 | (uint)((c >> 16 & 0xff) * light) << 16);

    // Each pixel is the mean of what it covers, or nothing where most of that is.
    private static (uint[] Pixels, int Width, int Height) Smaller(uint[] whole, int wide, int high)
    {
        const int Most = (Side + Small - 1) / Small + 1;
        int width = (wide * Small + Side - 1) / Side, height = (high * Small + Side - 1) / Side;
        var px = new uint[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int r = 0, g = 0, b = 0, there = 0, all = 0, left = x * Side / Small, top = y * Side / Small;
                for (int j = top; j < top + Most; j++)
                    for (int i = left; i < left + Most; i++)
                    {
                        int w = Cover(x, i) * Cover(y, j);
                        all += w;
                        uint c = i < wide && j < high ? whole[j * wide + i] : 0;
                        if (c >> 24 != 0)
                            (r, g, b, there) = (r + w * (int)(c & 0xff), g + w * (int)(c >> 8 & 0xff), b + w * (int)(c >> 16 & 0xff), there + w);
                    }
                if (there * 2 >= all)
                    px[y * width + x] = 0xff000000u | (uint)(b / there) << 16 | (uint)(g / there) << 8 | (uint)(r / there);
            }
        return (px, width, height);
    }

    // How much of a pixel is in one of the smaller picture.
    private static int Cover(int small, int at) => Math.Max(0, Math.Min((small + 1) * Side, (at + 1) * Small) - Math.Max(small * Side, at * Small)) / 4;
}
