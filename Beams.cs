using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Light on a joined floor: a lit room's that gets into a dark one by an open doorway, out of the door's opening, and Link's lamp's.
/// </summary>
public sealed class Beams
{
    private const int Side = 64, Layer = Side * Side, Cell = 4;
    // How far off the opening's middle it gets.
    private const int Wide = 96;

    private sealed class Beam
    {
        public int X, Y, W, H, Seen = -1, Level, Into, Mouth;
        public Doorway Way;
        public float[] Light;
        public (float X, float Y)[] Sources;
        public Body[] Bodies = Array.Empty<Body>();
    }

    private readonly FloorMap _map;
    // What is in the way in a room, by its tile behaviors: known once the game has had it as the current room.
    private readonly Dictionary<int, byte[]> _solid = new();
    private readonly Dictionary<int, int> _changes = new();
    private readonly HashSet<int> _pegs = new();
    private readonly Dictionary<(int Way, int Zone), Beam> _beams = new();

    public Beams(FloorMap map) => _map = map;

    // ---- What is in the way ----

    /// <summary>What is known, for a state: a line for each dark room, two tiles a letter.</summary>
    public string[] Save() => _solid.Where(p => _map.Rules[p.Key].Dark).Select(p => p.Key + ":" + string.Concat(Enumerable.Range(0, Layer).Select(i => (char)('a' + Solids.Plain(p.Value[i * 2]) + Solids.Plain(p.Value[i * 2 + 1]) * 3)))).ToArray();

    public void Restore(string[] saved)
    {
        _looked = -1;
        foreach (string line in saved ?? Array.Empty<string>())
        {
            var parts = line.Split(':');
            if (parts.Length == 2 && parts[1].Length == Layer && parts[1].All(c => c is >= 'a' and <= 'i') && int.TryParse(parts[0], out int room) && _map.Plan.Rooms.Contains(room))
                Know(room, parts[1].SelectMany(c => new[] { (byte)((c - 'a') % 3), (byte)((c - 'a') / 3) }).ToArray());
        }
    }

    // The room looked at last, and its tiles then.
    private int _looked = -1;
    private byte[] _tiles;

    /// <summary>The room the game has loaded: looks at its tiles.</summary>
    public void Look(int room, Func<int, byte> tiles)
    {
        var now = new byte[Layer * 2];
        for (int i = 0; i < now.Length; i++)
            now[i] = tiles(i);
        // (Looked at often, and seldom another.)
        if (room == _looked && _solid.ContainsKey(room) && now.AsSpan().SequenceEqual(_tiles))
            return;
        var tiled = now.ToArray();
        (_looked, _tiles) = (room, tiled);
        for (int level = 0; level < 2; level++)
            Solids.Sort(now.AsSpan(level * Layer, Layer), Side);
        Solids.SortLevels(tiled, now, Side);
        Solids.FindPits(tiled, now, i => Painter.Get(i));
        Solids.FindRaised(now, Side, i => Painter.Get(i));
        if (!_solid.TryGetValue(room, out var before) || !now.AsSpan().SequenceEqual(before))
            Know(room, now);
    }

    public bool Knows(int room) => _solid.ContainsKey(room);

    private void Know(int room, byte[] solid)
    {
        _solid[room] = solid;
        if (Solids.HasPegs(solid))
            _pegs.Add(room);
        else
            _pegs.Remove(room);
        _changes[room] = _changes.GetValueOrDefault(room) + 1;
    }

    /// <summary>A number that changes with what is known.</summary>
    public int Changes => _changes.Values.Sum() * 4 + Solids.State(_pegs.Count > 0);

    /// <summary>What is in the way at a point of the floor. A room not known stops nothing.</summary>
    public byte At(int level, float x, float y) => Solids.Plain(WithLevels(level, x, y));

    /// <summary>The same, with the ways down to a lower floor.</summary>
    public byte WithLevels(int level, float x, float y)
    {
        int zone = _map.ZoneAt((int)x, (int)y);
        if (zone < 0 || !_solid.TryGetValue(_map.Zones[zone].Room, out var solid))
            return Solids.Free;
        int room = _map.Zones[zone].Room;
        return Solids.Within(solid[level * Layer + ((int)y - _map.RoomY(room) >> 3) * Side + ((int)x - _map.RoomX(room) >> 3)], (int)x, (int)y);
    }

    /// <summary>Before a picture: what walks about in the light.</summary>
    public void Walk(Body[] bodies)
    {
        _bodies = bodies;
        foreach (var beam in _beams.Values)
            Meet(beam);
    }

    // Those a doorway's light can fall on.
    private void Meet(Beam beam)
    {
        const int Near = 24;
        beam.Bodies = Array.FindAll(_bodies, b => b.Level == beam.Level && b.X > beam.X - Near && b.Y > beam.Y - Near && b.X < beam.X + beam.W * Cell + Near && b.Y < beam.Y + beam.H * Cell + Near);
    }

    private Body[] _bodies = Array.Empty<Body>();

    // ---- By a doorway ----

    /// <summary>Where the light of a way can be in a zone, on the floor.</summary>
    public (int L, int T, int R, int B) Place(int way, int zone)
    {
        var b = Of(way, zone);
        return (b.X, b.Y, b.X + b.W * Cell, b.Y + b.H * Cell);
    }

    /// <summary>The level it is on.</summary>
    public int LevelOf(int way, int zone) => Of(way, zone).Level;

    /// <summary>Where the light of a way comes from.</summary>
    public (float X, float Y) Source(int way, int zone) => Of(way, zone).Sources[1];

    /// <summary>The light of a way at a point of the zone it leads into; the body in slot <paramref name="skip"/> is not in the way.</summary>
    public float At(int way, int zone, float x, float y, int skip = -1)
    {
        var b = Of(way, zone);
        float fx = (x - b.X) / Cell - 0.5f, fy = (y - b.Y) / Cell - 0.5f;
        int ix = (int)MathF.Floor(fx), iy = (int)MathF.Floor(fy);
        if (ix < -1 || iy < -1 || ix >= b.W || iy >= b.H)
            return 0;
        (fx, fy) = (fx - ix, fy - iy);
        float P(int px, int py) => px < 0 || py < 0 || px >= b.W || py >= b.H ? 0 : b.Light[py * b.W + px];
        float light = (P(ix, iy) * (1 - fx) + P(ix + 1, iy) * fx) * (1 - fy) + (P(ix, iy + 1) * (1 - fx) + P(ix + 1, iy + 1) * fx) * fy;
        if (light <= 0.004f)
            return 0;
        if (!NoLink)
            light *= PastLink(b, x, y);
        if (b.Bodies.Length == 0)
            return light;
        float past = 0;
        foreach (var from in b.Sources)
            past += Solids.Past(b.Bodies, from, x, y, skip);
        return light * past / b.Sources.Length;
    }

    /// <summary>Where Link is in the picture.</summary>
    public (int X, int Y) Link { get; set; }
    /// <summary>His outline is known: his shadow starts right under him.</summary>
    public bool LinkSeen { get; set; }
    /// <summary>For his own pixels: he is not in his own shadow.</summary>
    public bool NoLink { get; set; }

    // Link's own shadow. In the doorway he has the light at his back, so there it comes from behind him, not from the door's mouth.
    private float PastLink(Beam b, float x, float y)
    {
        const int Behind = 20, Aside = 8, Tall = 100, Gone = 48;
        const float Radius = 7;
        int across = b.Way.Vertical ? Link.X - b.Way.X : Link.Y - b.Way.Y, depth = b.Into * (b.Way.Vertical ? Link.Y - b.Way.Y : Link.X - b.Way.X);
        if (depth < -Gone || depth > b.Mouth + Light.Reach || Math.Abs(across) > Wide)
            return 1;
        int from = Math.Min(b.Mouth, depth - Behind);
        float light = 0;
        for (int i = -1; i <= 1; i++)
            light += b.Way.Vertical ? Solids.PastOne(Link.X, Link.Y, Radius, b.Way.X + i * Aside, b.Way.Y + b.Into * from, x, y, Tall, LinkSeen)
                                    : Solids.PastOne(Link.X, Link.Y, Radius, b.Way.X + b.Into * from, b.Way.Y + i * Aside, x, y, Tall, LinkSeen);
        return light / 3;
    }

    private Beam Of(int index, int zone)
    {
        int change = _changes.GetValueOrDefault(_map.Zones[zone].Room) * 4 + Solids.State(_pegs.Contains(_map.Zones[zone].Room));
        if (!_beams.TryGetValue((index, zone), out var beam))
            _beams[(index, zone)] = beam = new Beam();
        if (beam.Seen != change)
        {
            beam.Seen = change;
            Cast(beam, _map.Doorways[index], _map.Zones[zone]);
            Meet(beam);
        }
        return beam;
    }

    private void Cast(Beam beam, Doorway way, Zone zone)
    {
        int into = zone.Index == way.A ? -1 : 1, rx = _map.RoomX(zone.Room), ry = _map.RoomY(zone.Room);
        var (back, mouth) = Doors.Opening(_map, way, zone);
        // The rectangle it can reach, in the room.
        int near = (way.Vertical ? way.Y : way.X) + into * back, far = near + into * (mouth - back + Light.Reach), mid = way.Vertical ? way.X : way.Y;
        int d0 = Math.Min(near, far), d1 = Math.Max(near, far);
        int l = Math.Max(way.Vertical ? mid - Wide : d0, rx), r = Math.Min(way.Vertical ? mid + Wide : d1, rx + Side * 8);
        int t = Math.Max(way.Vertical ? d0 : mid - Wide, ry), b = Math.Min(way.Vertical ? d1 : mid + Wide, ry + Side * 8);
        (beam.X, beam.Y, beam.W, beam.H) = (l, t, Math.Max(0, r - l) / Cell, Math.Max(0, b - t) / Cell);
        beam.Light = new float[beam.W * beam.H];
        (beam.Way, beam.Into, beam.Mouth) = (way, into, mouth);

        (float X, float Y) To(float across, float depth) => way.Vertical ? (way.X + across, way.Y + into * depth) : (way.X + into * depth, way.Y + across);
        bool Open(int level, (float X, float Y) p) => At(level, p.X, p.Y) == Solids.Free;
        // The door may be on either level: the one with ground in front of it.
        int Ground(int level) => Enumerable.Range(0, 4).Count(i => Open(level, To(i * 4 - 6, mouth + 6)));
        beam.Level = Ground(1) > Ground(0) ? 1 : 0;
        beam.Sources = new[] { -8, 0, 8 }.Select(i => To(i, mouth)).ToArray();
        var sources = Enumerable.Range(0, 9).Select(i => To((i - 4) * Light.Half / 4, mouth + 1)).Where(p => Open(beam.Level, p)).ToArray();

        for (int cy = 0; cy < beam.H; cy++)
            for (int cx = 0; cx < beam.W; cx++)
            {
                float x = l + (cx + 0.5f) * Cell, y = t + (cy + 0.5f) * Cell;
                float across = way.Vertical ? x - way.X : y - way.Y, depth = into * (way.Vertical ? y - way.Y : x - way.X);
                float light = Light.Beam(across, depth, back, mouth);
                if (light > 0.004f && depth > mouth && sources.Length != 0)
                    light *= sources.Average(s => Solids.Trace((px, py) => At(beam.Level, px, py), s, (x, y)));
                beam.Light[cy * beam.W + cx] = light;
            }
    }
}
