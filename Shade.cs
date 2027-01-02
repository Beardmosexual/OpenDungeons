using Microsoft.Xna.Framework;
using Triforge.Api;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>Link's lamp: his place on the floor, the way he faces, how bright it is now (0: he has none), the level he is on, how much it shows
/// where it is not dark (when he has it in hand).</summary>
public readonly record struct Lamp(int X, int Y, int FaceX, int FaceY, float Flicker, int Level, float InHand);

/// <summary>
/// What hides the rooms: black over those not revealed, a fade as one comes out, the dark of unlit rooms with the light
/// that gets into them. Plain black goes in the game's own picture, under the HUD; anything in between is drawn in HD over
/// it, around the HUD's own pixels.
/// </summary>
public sealed class Shade
{
    // Black, or a light's color put on what is there.
    private readonly record struct Patch(int X, int Y, int W, int H, float Alpha, Glow Of = 0, Color? Paint = null);

    // The lamp's light by day, and what fire and magic add to what is around them.
    public static (int Red, int Green, int Blue) ColorOf(Glow of) => of switch
    {
        Glow.Fire => (92, 48, 14),
        Glow.Ice => (22, 54, 92),
        Glow.Beam => (36, 66, 116),
        Glow.Bolt => (76, 84, 92),
        Glow.Ether => (124, 152, 186),
        Glow.Fairy => (116, 50, 84),
        Glow.Blast => (112, 82, 40),
        // (Of the sword he holds: tempered, golden, or the Master Sword.)
        Glow.Sword => Sparks.SwordColor ?? ColorOf(Glow.Beam),
        Glow.Blade => Sparks.SwordColor ?? Game.Memory.link_sword_type switch { 3 => (108, 48, 20), 4 => (100, 82, 30), _ => (44, 72, 108) },
        Glow.Star => (26, 44, 112),
        Glow.Red => (112, 16, 16),
        Glow.Shot => (150, 34, 56),
        Glow.Gold => (96, 74, 18),
        _ => (66, 46, 18),
    };
    private static readonly Glow[] Colors = { Glow.Fire, Glow.Ice, Glow.Beam, Glow.Bolt, Glow.Ether, Glow.Fairy, Glow.Blast, Glow.Blade, Glow.Star, Glow.Red, Glow.Gold, Glow.Shot, Glow.Sword };
    // How much of that there is left in the full dark, where they make things seen as well.
    private const float InDark = 0.45f;
    // A black tile, on a grid fixed on the floor: the game's motion smoothing takes two of one picture less than 33 pixels
    // apart in two frames for one that moved, and would slide it. Margin: the picture between two frames is a little behind.
    private const int Tile = 64, Margin = 32;
    // How far black fades into a room in sight, at each of its edges with nothing in sight past it.
    private const int Edge = 6, Over = 8;
    private readonly ModImage _black;
    private readonly List<Patch> _patches = new();
    private readonly HudShape _hud = new();
    // The picture's place in the world, and what the shade in _patches was made for.
    private (int X, int Y, int Width, int Height) _view;
    private ((int, int, int, int) View, (int, int) Link, int Moved) _made;
    private bool _on, _new;
    private int _hudDown;

    // Where the HUD's 256 wide picture starts in the view.
    private int HudX => (_view.Width - 256) / 2;

    // This frame's floor.
    private FloorMap _map;
    private float[] _shown, _dark, _ways;
    private Beams _beams;
    private Tops _tops;
    private float _topDark;
    private readonly Options _options;
    private LampReach _reach = new();
    // What is in the way at a point, and a number that changes with it.
    private Func<int, float, float, byte> _at;
    private int _changes;
    // The torches and braziers that burn, by their middles: no light throws their shadow, theirs is there.
    private (int X, int Y)[] _burning = Array.Empty<(int, int)>();
    private Func<int, float, float, byte> _things;

    private void StandIn(Func<int, float, float, byte> things, int changes, (int X, int Y)[] burning)
    {
        (_things, _burning, _at) = (things, burning, burning.Length == 0 ? things : PastFires);
        _changes = burning.Length == 0 ? changes : HashCode.Combine(changes, burning.Aggregate(0, (sum, f) => HashCode.Combine(sum, f.X, f.Y)));
    }

    private byte PastFires(int level, float x, float y)
    {
        const int Half = 8;
        byte kind = _things(level, x, y);
        if (kind == Solids.Low)
            foreach (var (fx, fy) in _burning)
                if (x >= fx - Half && x < fx + Half && y >= fy - Half && y < fy + Half)
                    return Solids.Free;
        return kind;
    }
    // The fire and the magic: in the frame, in the picture, how much of each one's light gets around, who stands near.
    private Spark[] _flying = Array.Empty<Spark>(), _sparks = Array.Empty<Spark>();
    private readonly LampReach[] _reaches = Enumerable.Range(0, Sparks.Most).Select(_ => new LampReach(true)).ToArray();
    // Each one's light on the ground in this picture, and one more: 0 not worked out yet.
    private readonly float[][] _fields = new float[Sparks.Most][];
    private readonly Body[][] _by = new Body[Sparks.Most][];
    private readonly (int, int, int, int, bool, int, int, int, bool, object)[] _kept = new (int, int, int, int, bool, int, int, int, bool, object)[Sparks.Most];
    private readonly Flames _flames = new();
    // What the game's own light around flames gives, in a dark room it lights itself.
    private readonly Pools _pools = new();
    // Link's own pixels are being lit: he is not in his own shadow.
    private bool _self;
    private Body[] _standing = Array.Empty<Body>(), _bodies = Array.Empty<Body>(), _near = Array.Empty<Body>();
    // Off the joined floors: the rooms whose wall tops show and their places, how bright a room is that the game itself keeps dark (0: it does not).
    private List<(int Room, int X, int Y)> _rooms = new();
    private float _dusk;
    // Link's lamp in the frame, and in the picture.
    private Lamp _still, _lamp;
    private int _ox, _oy;


    public Shade(Options options)
    {
        _options = options;
        const uint black = 0xff000000;
        _black = new ModImage(Tile, Tile, Enumerable.Repeat(black, Tile * Tile).ToArray());
        HudPictures.AddFirst(Paint);
    }

    public void Clear()
    {
        _on = false;
        _pools.Clear();
    }

    /// <summary>
    /// After a game frame. <paramref name="shown"/>: how far each zone is revealed; <paramref name="dark"/>: how dark each
    /// is; <paramref name="ways"/>: how much light each doorway lets through; <paramref name="hudDown"/>: how far down the
    /// item menu has pushed the HUD.
    /// <paramref name="tops"/>: the walls' tops, <paramref name="shadeTops"/>: they are dark.
    /// </summary>
    public void Draw(FloorMap map, int originX, int originY, float[] shown, float[] dark, float[] ways, Beams beams, Tops tops, bool shadeTops,
                     Body[] bodies, Lamp lamp, Spark[] sparks, List<(int Room, int X, int Y)> rooms, (int X, int Y)? gone = null, float goneDark = 0)
    {
        _rooms = rooms;
        (_gone, _goneDark) = (gone, goneDark);
        (_map, _ox, _oy, _shown, _dark, _ways, _still) = (map, originX, originY, shown, dark, ways, lamp);
        (_on, _new) = (true, true);
        _hudDown = HudDown();
        (_lamp, _beams, _tops, _topDark) = (lamp, beams, tops, shadeTops ? _options.Darkness / 100f : 0);
        Stand(bodies);
        _flying = sparks;
        StandIn(beams.WithLevels, beams.Changes, Fires);
        _flames.Look(sparks, bodies, originX, originY);
        _link = Figure.OfLink();
        beams.Walk(_bodies);
        _view = Game.World.View;
        int x0 = _view.X - originX, y0 = _view.Y - originY, x1 = x0 + _view.Width, y1 = y0 + _view.Height;
        for (int qy = Math.Max(y0 - Margin, 0) >> 8; qy < map.Height * 2 && qy * 256 < y1 + Margin; qy++)
            for (int qx = Math.Max(x0 - Margin, 0) >> 8; qx < map.Width * 2 && qx * 256 < x1 + Margin; qx++)
                if (IsBlack(map.ZoneAt(qx * 256, qy * 256)) && !IsGone(qx, qy))
                    Black(qx * 256, qy * 256, x0 - Margin, y0 - Margin, x1 + Margin, y1 + Margin);
        // The part of the room he comes from that he has not seen.
        if (_gone is var (goneX, goneY))
            foreach (var q in Beside)
                if (q.Shown <= 0 && q.X is >= 0 and < 512 && q.Y is >= 0 and < 512)
                    Black(goneX - originX + q.X, goneY - originY + q.Y, x0 - Margin, y0 - Margin, x1 + Margin, y1 + Margin);
    }

    /// <summary>
    /// After a game frame, off the joined floors: places are the world's. <paramref name="rooms"/>: those whose walls' tops show;
    /// <paramref name="dusk"/>: how bright a room is that the game keeps dark and lights by the lamp itself, 0 anywhere else.
    /// </summary>
    public void DrawPlain(Tops tops, (int Room, int X, int Y)? here, List<(int Room, int X, int Y)> rooms, float dusk, Func<int, float, float, byte> at, int changes, bool pegs, Body[] bodies, Lamp lamp, Spark[] sparks, Func<int, int, int> over, (int X, int Y)[] torches)
    {
        (_map, _ox, _oy, _still, _over) = (null, 0, 0, lamp, over);
        (_on, _new) = (true, true);
        _hudDown = HudDown();
        (_lamp, _tops, _topDark, _plain, _rooms, _dusk) = (lamp, tops, _options.Darkness / 100f, here, rooms, dusk);
        (_across, _byLamp) = (here == null ? (int.MinValue, int.MaxValue) : Shown.Across(), dusk > 0 && Shown.OnlyByLamp());
        Stand(bodies);
        _flying = sparks;
        StandIn(at, changes * 4 + Solids.State(pegs), torches);
        _flames.Look(sparks, bodies, 0, 0);
        _link = sparks.Length > 0 ? Figure.OfLink() : null;
        var sees = Game.World.View;
        foreach (var q in Beside)
            if (q.Shown <= 0)
            {
                Black(q.X, q.Y, sees.X - Margin, sees.Y - Margin, sees.X + sees.Width + Margin, sees.Y + sees.Height + Margin);
                // (The game's picture stands a line higher as it slides.)
                for (int x = q.X; x < q.X + 256; x += Tile)
                    if (x < sees.X + sees.Width + Margin && x + Tile > sees.X - Margin && q.Y >= sees.Y - Margin && q.Y < sees.Y + sees.Height + Margin)
                        Game.Graphics.DrawWorldInFront(_black, 0, x, q.Y - 1, priority: 3);
            }
        // Where the game keeps it dark and does the lighting, it is told of them.
        if (dusk <= 0)
            _pools.Clear();
        else
        {
            var view = Game.World.View;
            _pools.Step(here?.Room ?? 0, view.X, view.Y, view.Width, view.Height, torches, _flames.Burning(sparks));
            _mine.Clear();
            foreach (var s in sparks.Where(s => s.Much > 0))
            {
                Game.World.Lights.Glow(s.X, s.Y, s.Reach, strength: Math.Min(1, s.Much));
                _mine.Add((s.X, s.Y, s.Reach));
            }
        }
    }

    // What is drawn over Link outdoors (Outside.Over), none indoors.
    private Func<int, int, int> _over;
    // The room he is in off the joined floors, and its place.
    private (int Room, int X, int Y)? _plain;
    // What shows of it from left to right, and whether only the lamp shows it.
    private (int Left, int Right) _across;
    private bool _byLamp;

    // What stands in the way of light, as the player has it. Each is lit by itself, on the side the light is on.
    private void Stand(Body[] bodies)
    {
        Solids.Beat();
        _frames++;
        Light.Look();
        if (_reach.Length < Light.LampLength)
            _reach = new LampReach(length: Light.LampLength);
        (Solids.Block, _living) = (_options.SolidBlocks, _options.LivingBlocks);
        _standing = _bodies = Array.FindAll(bodies, b => b.Living ? _living : Solids.Block);
    }

    private bool _living;
    private int _frames;

    // The item menu comes down over the picture's middle, the HUD under it.
    private static int HudDown() => Math.Max(0, -(short)Game.Memory.BG3VOFS_copy2);

    // The HD shade for the picture being shown, which can be between two frames.
    private bool Make()
    {
        var v = Game.World.View;
        var (cx, cy) = Between.Camera;
        var link = Between.Link;
        _view = (v.X + cx, v.Y + cy, v.Width, v.Height);
        int moved = 0;
        foreach (var b in _standing)
        {
            var (bx, by) = Between.Sprite(b.Slot);
            moved = moved * 31 + bx * 64 + by;
        }
        foreach (var s in _flying)
        {
            var (bx, by) = Between.Thing(s.Thing);
            moved = moved * 31 + bx * 64 + by;
        }
        if (!_new && _made == (_view, link, moved))
            return false;
        if (_new)
            _hud.Read(_hudDown, -HudX, _view.Width);
        (_new, _made) = (false, (_view, link, moved));
        _lamp = _still with { X = _still.X + link.X, Y = _still.Y + link.Y };
        if (moved != 0 || _bodies != _standing)
            _bodies = _standing.Select(b => Between.Sprite(b.Slot) is var (bx, by) ? b with { X = b.X + bx, Y = b.Y + by } : b).ToArray();
        _sparks = _flying.Length == 0 ? _flying : Array.ConvertAll(_flying, s => Between.Thing(s.Thing) is var (bx, by) ? s with { X = s.X + bx, Y = s.Y + by } : s);
        _hollow = AppContext.GetData("ImmersiveHyrule.IsHollow") as Func<int, int, bool>;
        _flames.Move(_sparks, _view.X - _ox, _view.Y - _oy, _view.Width, _view.Height, (level, x, y) => Hidden(level, x, y) || _map == null && _over != null && _over(x, y) > 0);
        for (int i = 0; i < _sparks.Length; i++)
        {
            var s = _sparks[i];
            _by[i] = Array.FindAll(_bodies, b => b.Level == s.Level && Math.Abs(b.X - s.X) < s.Reach + 20 && Math.Abs(b.Y - s.Y) < s.Reach + 20);
            // What gets there is kept for as long as nothing in the way has moved, and neither has it.
            bool his = _living && s.Level == _lamp.Level && Math.Abs(_lamp.X - s.X) < s.Reach + 20 && Math.Abs(_lamp.Y - s.Y) < s.Reach + 20;
            var kept = (s.X + _ox, s.Y + _oy, s.Level, s.Reach, s.Shot > 0, _changes, his ? _lamp.X : int.MinValue, his ? _lamp.Y : 0, his && _link != null, (object)_map ?? _over);
            if (_fields[i] != null && (_by[i].Length > 0 || _over != null || !kept.Equals(_kept[i])))
                Array.Clear(_fields[i]);
            _kept[i] = _by[i].Length > 0 ? default : kept;
        }
        _patches.Clear();
        _others = (_map == null ? _dusk > 0 : _dark.Any(d => d > 0)) ? OtherLights.InView(_view, _ox, _oy, _frames, _map == null ? _mine : null) : Array.Empty<OtherLight>();
        if (_map == null)
        {
            Plain();
            return true;
        }
        (_beams.Link, _beams.LinkSeen, _beams.NoLink) = ((_lamp.X, _lamp.Y + 2), _link != null, !_living);
        _beams.Walk(_bodies);
        _near = Array.FindAll(_bodies, b => b.Level == _lamp.Level && Math.Abs(b.X - _lamp.X) < Light.LampLength + 20 && Math.Abs(b.Y - _lamp.Y) < Light.LampLength + 20);
        LightFaces();
        // The room he comes from, while the view goes over.
        foreach (var (room, x, y) in _rooms)
            for (int q = 0; q < 4 && _tops != null; q++)
                TopsOf(room, q, x + (q & 1) * 256 - _ox, y + (q >> 1) * 256 - _oy, _goneDark);
        int x0 = _view.X - _ox, y0 = _view.Y - _oy, x1 = x0 + _view.Width, y1 = y0 + _view.Height;
        for (int qy = Math.Max(y0, 0) >> 8; qy < _map.Height * 2 && qy * 256 < y1 && _tops != null; qy++)
            for (int qx = Math.Max(x0, 0) >> 8; qx < _map.Width * 2 && qx * 256 < x1; qx++)
                if (_map.ZoneAt(qx * 256, qy * 256) is var z && !IsBlack(z))
                    TopsOf(_map.Zones[z].Room, (qx & 1) | (qy & 1) << 1, qx * 256, qy * 256, _dark[z]);
        Bare();
        if (_gone is var (goneX, goneY) && _goneDark > 0)
        {
            int l = Math.Max(goneX - _ox, x0 & ~7), t = Math.Max(goneY - _oy, y0 & ~7), r = Math.Min(goneX - _ox + 512, x1 + 7 & ~7), b = Math.Min(goneY - _oy + 512, y1 + 7 & ~7);
            if (r > l && b > t)
                _patches.Add(new Patch(l, t, r - l, b - t, _goneDark));
        }
        for (int qy = Math.Max(y0, 0) >> 8; qy < _map.Height * 2 && qy * 256 < y1; qy++)
            for (int qx = Math.Max(x0, 0) >> 8; qx < _map.Width * 2 && qx * 256 < x1; qx++)
            {
                int zone = _map.ZoneAt(qx * 256, qy * 256);
                int left = Math.Max(qx * 256, x0 & ~7), top = Math.Max(qy * 256, y0 & ~7);
                int right = Math.Min(qx * 256 + 256, x1 + 7 & ~7), bottom = Math.Min(qy * 256 + 256, y1 + 7 & ~7);
                if (IsBlack(zone))
                    continue;
                if (_lamp.InHand > 0 && _dark[zone] < 1)
                    InHand(left, top, right, bottom, _shown[zone] * (1 - _dark[zone]));
                if (_dark[zone] > 0)
                    Dark(zone, left, top, right, bottom);
                else if (_shown[zone] < 1)
                    _patches.Add(new Patch(left, top, right - left, bottom - top, 1 - _shown[zone]));
                Glows(left, top, right, bottom, _shown[zone] * (1 - _dark[zone] * (1 - InDark)));
                Edges(qx, qy, x0 - Over, y0 - Over, x1 + Over, y1 + Over);
            }
        return true;
    }

    // ---- Link's lamp, and what stands in the light ----

    private float LampAt(float x, float y, int skip = -1)
    {
        float light = _lamp.Flicker <= 0 ? 0 : Light.Lamp(x - _lamp.X, y - _lamp.Y, _lamp.FaceX, _lamp.FaceY, _lamp.Flicker);
        return light <= 0 || Hidden(_lamp.Level, x, y) ? 0 : light * _reach.At(_lamp, x, y, _at, _changes, _near, skip);
    }

    // How much of his lamp's light a dark room takes: all of it, but with the lamp's light switched off only where no fire
    // burns. The game too lights the lamp only in a room without one. (Told by how dark it is, so that it goes as gently.)
    private float LampIn(int zone)
    {
        if (_options.Lantern || _dark[zone] <= 0)
            return 1;
        float one = Light.Dark(1);
        return Math.Clamp((_dark[zone] / (_options.Darkness / 100f) - one) / (1 - one), 0, 1);
    }

    // One spark's light at a point.
    private float SparkAt(int index, float x, float y)
    {
        // The ground's is worked out once, in cells of two, a shot's by the pixel: its light is small.
        const int Half = Light.BlastLength / 2 + 1, Across = Half * 2;
        if (_self)
            return Reaching(index, x, y, -1);
        ref readonly var s = ref _sparks[index];
        int by = s.Shot > 0 ? 0 : 1;
        int cx = ((int)MathF.Floor(x) - s.X >> by) + Half, cy = ((int)MathF.Floor(y) - s.Y >> by) + Half;
        if ((uint)cx >= Across || (uint)cy >= Across)
            return 0;
        // (Asked at the cell's own middle, whichever of its pixels is wanted: it is the same from picture to picture.)
        float dx = (cx - Half << by) + by * 0.5f, dy = (cy - Half << by) + by * 0.5f;
        float light = Light.Spark(dx, dy, s.Reach);
        if (light <= 0)
            return 0;
        ref float known = ref (_fields[index] ??= new float[Across * Across])[cy * Across + cx];
        if (known <= 0)
            known = 1 + (IsPit(s.Level, s.X + dx, s.Y + dy) ? 0 : Passing(index, s.X + dx, s.Y + dy, -1));
        return Math.Min(1, s.Much * light) * (known - 1);
    }

    // Beardmo's Immersive Hyrule breaks the edge of a floor away beside a pit, and says where one sees into the pit there: it is
    // lit no more than the pit is.
    private Func<int, int, bool> _hollow;

    private bool IsHollow(int x, int y) => _hollow != null && _hollow(x + _ox, y + _oy);

    // Whether some floor can have broken away in a rectangle: a pit is in it, or beside it.
    private bool MayBreak(int left, int top, int right, int bottom)
    {
        if (_hollow == null)
            return false;
        for (int y = top - Tile; y < bottom + Tile * 2; y += Tile)
            for (int x = left - Tile; x < right + Tile * 2; x += Tile)
                if (IsPit(0, x, y) || IsPit(1, x, y))
                    return true;
        return false;
    }

    // Nothing is lit in the black of a pit.
    private bool IsPit(int level, float x, float y)
    {
        byte kind = _at(level, x, y);
        return kind == Solids.Pit || kind == Solids.Below && _at(1, x, y) == Solids.Pit;
    }

    private float Reaching(int index, float x, float y, int skip)
    {
        var s = _sparks[index];
        float light = Math.Min(1, s.Much * Light.Spark(x - s.X, y - s.Y, s.Reach));
        return light <= 0 ? 0 : light * Passing(index, x, y, skip);
    }

    // How much of it nothing stops.
    private float Passing(int index, float x, float y, int skip)
    {
        var s = _sparks[index];
        if (Hidden(s.Level, x, y))
            return 0;
        float light = _reaches[index].At(new Lamp(s.X, s.Y - LampReach.Feet, 0, 0, 1, s.Level, 0), x, y, _at, _changes, _by[index], skip);
        return light <= 0 || !_living || _self || s.Level != _lamp.Level ? light : light * Solids.PastOne(_lamp.X, _lamp.Y + 2, 7, s.X, s.Y, x, y, 0, _link != null, true);
    }

    private float SparksAt(float x, float y, Glow of)
    {
        if (IsHollow((int)x, (int)y))
            return 0;
        float light = 0, beam = 0;
        for (int n = 0; n < _nears; n++)
        {
            int i = _nearby[n];
            ref readonly var s = ref _sparks[i];
            if ((s.Of & of) == 0)
                continue;
            if (s.Shot > 0)
            {
                // Those of one shot run into each other, two shots add up.
                if (_leads[n])
                    light = Light.Add(light, ShotAt(n, x, y));
                continue;
            }
            float one = Math.Min(1, SparkAt(i, x, y));
            if (one <= 0)
                continue;
            if (s.Bead)
                beam = Math.Max(beam, one);
            else
                light = Light.Add(light, one);
        }
        return Light.Add(light, beam);
    }

    // The lights that get to the rectangle being laid, for no other is asked there: which of the sparks, and those that are the
    // first of their shot's among them; the fires; the ways in; and whether his lamp does.
    private readonly int[] _nearby = new int[Sparks.Most];
    private readonly bool[] _leads = new bool[Sparks.Most];
    private int _nears;
    private readonly List<(int X, int Y)> _nearFires = new();
    private readonly List<int> _nearWays = new();
    private readonly List<int> _nearOthers = new();
    private bool _nearLamp;

    private static bool Meets((int L, int T, int R, int B) a, int l, int t, int r, int b) => a.L < r && a.R > l && a.T < b && a.B > t;

    private void Around(int l, int t, int r, int b, int zone)
    {
        _nears = 0;
        for (int i = 0; i < _sparks.Length; i++)
        {
            var s = _sparks[i];
            if (s.Much <= 0 || !Meets((s.X - s.Reach, s.Y - s.Reach, s.X + s.Reach + 1, s.Y + s.Reach + 1), l, t, r, b))
                continue;
            _leads[_nears] = s.Shot > 0;
            for (int n = 0; n < _nears && _leads[_nears]; n++)
                _leads[_nears] = _sparks[_nearby[n]].Shot != s.Shot;
            _nearby[_nears++] = i;
        }
        _nearLamp = _lamp.Flicker > 0 && Meets(Around(), l, t, r, b);
        _nearFires.Clear();
        foreach (var (x, y) in Fires)
            if (Meets((x - Light.FireLength, y - Light.FireLength, x + Light.FireLength, y + Light.FireLength), l, t, r, b))
                _nearFires.Add((x, y));
        _nearOthers.Clear();
        for (int i = 0; i < _others.Length; i++)
            if (Meets(Place(_others[i]), l, t, r, b))
                _nearOthers.Add(i);
        _nearWays.Clear();
        if (zone < 0)
            return;
        foreach (int i in _map.WaysOf(zone))
            if (_ways[i] > 0 && _dark[_map.Doorways[i].Other(zone)] <= 0 && _beams.Place(i, zone) is var p && Meets((p.L - Tile, p.T - Tile, p.R + Tile, p.B + Tile), l, t, r, b))
                _nearWays.Add(i);
    }

    // A shot's light with that of the balls behind it: the strongest there, with no edge where one becomes the next.
    private float ShotAt(int first, float x, float y)
    {
        const float Hard = 6;
        float most = 0, sum = 0;
        for (int n = first; n < _nears; n++)
            if (_nearby[n] is var i && _sparks[i].Shot == _sparks[_nearby[first]].Shot && Math.Min(1, SparkAt(i, x, y)) is > 0 and var one)
            {
                most = Math.Max(most, one);
                sum += MathF.Pow(one, Hard);
            }
        return most <= 0 ? 0 : Math.Min(1, MathF.Pow(sum, 1 / Hard));
    }

    // Takes the shade of a wall's top off the flames in front of it.
    private void Bare()
    {
        foreach (var (l, t, right, level) in _flames.Rows())
            if (Enumerable.Range(0, right - l).Any(x => (x % 4 == 0 || x == right - l - 1) && UnderTop(l + x, t) > 0) && !Hidden(level, l, t))
                Cut(l, t, right, t + 1);
    }

    // The color each kind of them puts on what is around it.
    private void Glows(int left, int top, int right, int bottom, float much, Func<int, int, float> seen = null)
    {
        if (much <= 0 || right <= left)
            return;
        foreach (var of in Colors)
        {
            var lit = AroundSparks(of);
            if (lit.Count > 0)
                Lay(left, top, right, bottom, lit, (x, y) => SparksAt(x, y, of) is > 0 and var light ? much * light * (1 - UnderTop(x, y)) * (seen?.Invoke(x, y) ?? 1) : 0,
                    (x, y, light) => much * light * (seen?.Invoke(x, y) ?? 1), null, of, of);
        }
    }

    private List<(int L, int T, int R, int B)> AroundSparks(Glow of) =>
        _sparks.Where(s => (s.Of & of) != 0 && s.Much > 0).Select(s => (s.X - s.Reach, s.Y - s.Reach, s.X + s.Reach, s.Y + s.Reach)).ToList();

    // Link's own outline.
    private Figure _link;

    // The sprite drawn at a point.
    private (Figure Figure, int X, int Y)? FaceAt(int x, int y)
    {
        foreach (var b in _bodies)
            if (b.Figure is { } face && face.Has(x - (int)b.X - face.Left, y - (int)b.Y - face.Top))
                return (face, x - (int)b.X - face.Left, y - (int)b.Y - face.Top);
        return null;
    }

    // The lights on each sprite, as strong as on the ground it stands on.
    private void LightFaces()
    {
        foreach (var b in _bodies)
        {
            if (b.Figure is not { } face)
                continue;
            face.Lights.Clear();
            int zone = _map?.ZoneAt((int)b.X, (int)b.Y) ?? -1;
            float much = zone < 0 ? 1 : LampIn(zone);
            if (b.Level >= _lamp.Level && much > 0)
                Shine(b, face, _lamp.X, _lamp.Y, x => much * LampAt(x, b.Y, b.Slot), Glow.Lamp);
            for (int i = 0; i < _sparks.Length; i++)
                if (b.Level >= _sparks[i].Level && Math.Abs(b.X - _sparks[i].X) < _sparks[i].Reach + 20 && Math.Abs(b.Y - _sparks[i].Y) < _sparks[i].Reach + 20)
                {
                    int index = i;
                    if (_sparks[i].Shot > 0 && Outshone(i, b))
                        continue;
                    foreach (var of in Colors)
                        if ((_sparks[i].Of & of) != 0)
                            Shine(b, face, _sparks[i].X, _sparks[i].Y, x => Reaching(index, x, b.Y, b.Slot), of);
                }
            if (zone < 0 || _dark[zone] <= 0)
                continue;
            foreach (int i in _map.WaysOf(zone))
                if (_ways[i] > 0 && _dark[_map.Doorways[i].Other(zone)] <= 0 && b.Level >= _beams.LevelOf(i, zone))
                {
                    var (x, y) = _beams.Source(i, zone);
                    Shine(b, face, x, y, px => _ways[i] * _beams.At(i, zone, px, b.Y, b.Slot), Glow.Door);
                }
        }
    }

    // Of a shot and the balls behind it only the strongest lights a body.
    private bool Outshone(int index, Body b)
    {
        float own = Reaching(index, b.X, b.Y, b.Slot);
        for (int i = 0; i < _sparks.Length; i++)
            if (i != index && _sparks[i].Shot == _sparks[index].Shot && Reaching(i, b.X, b.Y, b.Slot) is var other && (other > own || other == own && i < index))
                return true;
        return false;
    }

    // Closer than this to a body, a fireball is on it.
    private const int OnIt = 6;

    private static void Shine(Body b, Figure face, float x, float y, Func<float, float> strength, Glow of)
    {
        var line = new float[face.Width];
        for (int i = 0; i < line.Length; i++)
            line[i] = strength((int)b.X + face.Left + i + 0.5f);
        float dx = x - b.X, dy = y - b.Y, length = Math.Max(1, MathF.Sqrt(dx * dx + dy * dy));
        if (line.Any(l => l > 0.004f))
            face.Lights.Add(length < b.Radius + OnIt && of is not (Glow.Lamp or Glow.Door) ? (0, 0, line, of) : (dx / length, dy / length, line, of));
    }

    // The lamp in his hand where it is not dark: its light is put on what is there.
    private void InHand(int left, int top, int right, int bottom, float much)
    {
        if (_lamp.Flicker <= 0)
            return;
        Lay(left, top, right, bottom, new() { Around() }, (x, y) => LampAt(x, y) is > 0 and var light ? _lamp.InHand * much * light * (1 - UnderTop(x, y)) : 0, (_, _, light) => _lamp.InHand * much * light, null, Glow.Lamp, Glow.Lamp, true);
    }

    private (int L, int T, int R, int B) Around() =>
        (_lamp.X - Light.LampLength, _lamp.Y - Light.LampLength, _lamp.X + Light.LampLength, _lamp.Y + Light.LampLength);

    // ---- The walls' tops ----

    // A quarter's, on what is not as dark already.
    private void TopsOf(int room, int quarter, int x, int y, float dark)
    {
        if (quarter == 2 && _tops.HasRound(room) && _topDark > 0)
            RoundTower(x, y - 256);
        if (dark >= _topDark || _tops.Of(room, quarter) is not { } pieces)
            return;
        float much = (_topDark - dark) / (1 - dark);
        int x0 = _view.X - _ox, y0 = _view.Y - _oy, x1 = x0 + _view.Width, y1 = y0 + _view.Height;
        foreach (var p in pieces)
            if (x + p.X < x1 && x + p.X + p.W > x0 && y + p.Y < y1 && y + p.Y + p.H > y0)
                _patches.Add(new Patch(x + p.X, y + p.Y, p.W, p.H, Tops.Shade(p.Alpha, p.Even, much)));
    }

    // The dark round a tower's highest room, as bright as the screen is.
    private void RoundTower(int x, int y)
    {
        const int Full = 15;
        float lit = Math.Min(1, (Game.Memory.INIDISP_copy & Full) / (float)Full) * Below.Fade;
        foreach (var (p, light) in Tops.Round())
            _patches.Add(new Patch(x + p.X, y + p.Y, p.W, p.H, 1, 0, new Color((int)(Tops.Red * light * lit), (int)(Tops.Green * light * lit), (int)(Tops.Blue * light * lit))));
    }

    // Under a bridge or a ledge: what is lit on the lower level is not seen there. Nor is the way under a roof outdoors.
    private bool Hidden(int level, float x, float y)
    {
        if (_map == null && _over != null)
            return _over((int)MathF.Floor(x), (int)MathF.Floor(y)) == 2;
        if (level == 0 || _tops == null)
            return false;
        int px = (int)MathF.Floor(x), py = (int)MathF.Floor(y);
        if (_map == null)
            return _plain is var (r, left, top) && px >= left && py >= top && px < left + 512 && py < top + 512 && _tops.Covers(r, px - left, py - top);
        int zone = _map.ZoneAt(px, py);
        if (zone < 0)
            return false;
        int room = _map.Zones[zone].Room;
        return _tops.Covers(room, px - _map.RoomX(room), py - _map.RoomY(room));
    }

    // Under a wall's top there is no light: the ways between two rooms go through there.
    private float UnderTop(int x, int y)
    {
        if (_map == null)
            return _plain is var (r, px, py) && x >= px && y >= py && x < px + 512 && y < py + 512 ? _tops.At(r, x - px, y - py) : 0;
        int zone = _map.ZoneAt(x, y);
        if (zone < 0)
            return 0;
        int room = _map.Zones[zone].Room;
        return _tops.At(room, x - _map.RoomX(room), y - _map.RoomY(room));
    }

    // ---- Off the joined floors ----

    // How much of the game's light around flames counts in a dark room: right by them, and wide around.
    private const float NearFlames = 1.6f, AroundFlames = 0.7f;

    /// <summary>The quarters of the floor he has just left that the view still sees.</summary>
    public List<Quarter> Beside { get; set; } = new();

    private void Plain()
    {
        int x0 = _view.X, y0 = _view.Y, x1 = x0 + _view.Width, y1 = y0 + _view.Height;
        foreach (var q in Beside)
            if (q.Shown > 0 && q.X < x1 && q.X + 256 > x0 && q.Y < y1 && q.Y + 256 > y0)
            {
                if (_rooms.Count > 0)
                    TopsOf(q.Room, (q.X >> 8 & 1) | (q.Y >> 8 & 1) << 1, q.X, q.Y, q.Dark);
                if (1 - q.Shown * (1 - q.Dark) is > 0 and var dark)
                    _patches.Add(new Patch(q.X, q.Y, 256, 256, dark));
            }
        foreach (var (room, x, y) in _rooms)
            for (int q = 0; q < 4; q++)
                TopsOf(room, q, x + (q & 1) * 256, y + (q >> 1) * 256, 0);
        Bare();
        bool lamp = _lamp.Flicker > 0 && (_dusk > 0 || _lamp.InHand > 0);
        if (!lamp && _sparks.Length == 0)
            return;
        _near = Array.FindAll(_bodies, b => b.Level == _lamp.Level);
        LightFaces();
        if (_dusk <= 0)
        {
            if (lamp)
                InHand(x0, y0, x1, y1, 1);
            Glows(Math.Max(x0, _across.Left), y0, Math.Min(x1, _across.Right), y1, 1);
            return;
        }
        // The game's own lights, less what does not get there. (What it spreads around flames gets everywhere: nothing is darker than by that.)
        var lit = AroundSparks(Glow.All);
        if (lamp)
            lit.Add(Around());
        Lay(x0, y0, x1, y1, lit,
            (x, y) => All(x, y) is > 0.004f and var all ? Less(Math.Max(Got(x, y) * (1 - UnderTop(x, y)), OthersRound(x, y)), all, _pools.At(x, y)) : 0,
            OfSprite, null, 0, Glow.All, lamp);
        // (What is not seen takes no color.)
        Glows(Math.Max(x0, _across.Left), y0, Math.Min(x1, _across.Right), y1, InDark, _byLamp ? Cone : null);

        float Cone(int x, int y) => lamp && _nearLamp ? Light.Cone(x - _lamp.X, y - _lamp.Y, _lamp.FaceX, _lamp.FaceY) * _lamp.Flicker : 0;
        // (Of its lights at one place it takes the strongest.)
        float All(int x, int y)
        {
            float all = Cone(x, y);
            for (int n = 0; n < _nears; n++)
                if (_sparks[_nearby[n]] is var s)
                    all = Math.Max(all, Math.Min(1, s.Much) * Light.Round(x - s.X, y - s.Y, s.Reach));
            // (Those of other mods it shows as they are: the lamp's shade takes nothing of them.)
            all = Math.Max(all, OthersRound(x, y));
            return all;
        }
        float Got(int x, int y)
        {
            float got = Cone(x, y);
            if (got > 0 && Hidden(_lamp.Level, x, y))
                got = 0;
            if (got > 0)
                got *= _reach.At(_lamp, x, y, _at, _changes, _near);
            for (int n = 0; n < _nears; n++)
                got = Math.Max(got, SparkAt(_nearby[n], x, y));
            return got;
        }
        float OfSprite(int x, int y, float light)
        {
            var pool = _pools.At(x, y);
            light = Math.Max(light, OthersRound(x, y));
            float none = Bright(0, pool);
            return Math.Max(0, 1 - (none + light * (Bright(1, pool) - none)) / Bright(All(x, y), pool));
        }
        float Less(float got, float all, (float, float) pool) => got >= all ? 0 : Math.Max(0, 1 - Bright(got, pool) / Bright(all, pool));
        float Bright(float light, (float Near, float Wide) pool) => Light.Seen(Math.Min(1, _dusk + light + pool.Near * NearFlames) + pool.Wide * AroundFlames);
    }

    // ---- The dark ----

    /// <summary>The middles of the braziers and lit torches in dark rooms.</summary>
    public (int X, int Y)[] Fires { get; set; } = Array.Empty<(int, int)>();

    private float DarkAt(int zone, int x, int y)
    {
        float dark = _dark[zone];
        if (dark <= 0)
            return 0;
        float light = _nearLamp ? LampAt(x, y) * LampIn(zone) : 0;
        foreach (var (fx, fy) in _nearFires)
            if (Math.Abs(x - fx) < Light.FireLength && Math.Abs(y - fy) < Light.FireLength)
                light = Math.Max(light, Light.Fire(x - fx, y - fy));
        if (_nears > 0)
            light = Light.Add(light, SparksAt(x, y, Glow.All));
        if (_nearOthers.Count > 0)
            light = Math.Max(light, OthersAt(x, y));
        foreach (int i in _nearWays)
        {
            if (!Hidden(_beams.LevelOf(i, zone), x, y))
                light = Light.Add(light, _ways[i] * _beams.At(i, zone, x, y));
        }
        return light <= 0 ? dark : dark * (1 - light * (1 - UnderTop(x, y)));
    }

    private void Dark(int zone, int left, int top, int right, int bottom)
    {
        var lit = AroundSparks(Glow.All);
        lit.AddRange(_others.Select(Place));
        lit.AddRange(Fires.Select(f => (f.X - Light.FireLength, f.Y - Light.FireLength, f.X + Light.FireLength, f.Y + Light.FireLength)));
        if (_lamp.Flicker > 0)
            lit.Add(Around());
        foreach (int i in _map.WaysOf(zone))
            if (_ways[i] > 0 && _dark[_map.Doorways[i].Other(zone)] <= 0)
                lit.Add(_beams.Place(i, zone));
        float shown = _shown[zone];
        Lay(left, top, right, bottom, lit, (x, y) => 1 - shown * (1 - DarkAt(zone, x, y)), (x, y, light) => 1 - shown * (1 - _dark[zone] * (1 - (_nearOthers.Count > 0 ? Math.Max(light, OthersAt(x, y)) : light))), 1 - shown * (1 - _dark[zone]), 0, Glow.All, true, zone);
    }

    // The lights of other mods in the picture, and what gets where of each.
    // (Those of this mod are among them where the game does the lighting.)
    private readonly List<(int X, int Y, int Reach)> _mine = new();
    private OtherLight[] _others = Array.Empty<OtherLight>();
    private readonly List<LampReach> _othersReach = new();

    private static (int L, int T, int R, int B) Place(OtherLight o) =>
        ((int)MathF.Floor(o.X - o.Reach), (int)MathF.Floor(o.Y - o.Reach), (int)MathF.Ceiling(o.X + o.Reach), (int)MathF.Ceiling(o.Y + o.Reach));

    // Theirs as the game shows them, through anything.
    private float OthersRound(int x, int y)
    {
        float light = 0;
        foreach (int i in _nearOthers)
            light = Math.Max(light, _others[i].Much * Light.Round(x - _others[i].X, y - _others[i].Y, _others[i].Reach));
        return light;
    }

    // As bright as in the game's own dark rooms, where the strongest counts; but here the walls stop them, as they do the lamp's. They
    // are on the level Link is on: the game gives them none.
    private float OthersAt(int x, int y)
    {
        float light = 0;
        if (IsHollow(x, y) || IsPit(_lamp.Level, x, y) || Hidden(_lamp.Level, x, y))
            return 0;
        foreach (int i in _nearOthers)
        {
            ref readonly var o = ref _others[i];
            float one = o.Much * Light.Round(x - o.X, y - o.Y, o.Reach);
            if (one <= light)
                continue;
            while (_othersReach.Count <= i)
                _othersReach.Add(null);
            if (_othersReach[i] == null || _othersReach[i].Length < o.Reach)
                _othersReach[i] = new LampReach(length: (int)o.Reach + 32);
            light = Math.Max(light, one * _othersReach[i].At(new Lamp((int)o.X, (int)o.Y - LampReach.Feet, 0, 0, 1, _lamp.Level, 0), x, y, _at, _changes, Array.Empty<Body>(), -1));
        }
        return light;
    }

    // Lays a shade on a rectangle: small cells where some light can be, a sprite's pixels one by one (sprite: its shade
    // by the light on it), one patch for the rest.
    private void Lay(int left, int top, int right, int bottom, List<(int L, int T, int R, int B)> lit, Func<int, int, float> shade, Func<int, int, float, float> sprite, float? rest, Glow light, Glow by, bool lamp = false, int zone = -1)
    {
        lit.RemoveAll(a => !Meets(a, left, top, right, bottom));
        var faces = new List<(int L, int T, int R, int B)>();
        foreach (var b in _bodies)
            if (sprite != null && b.Figure is { Lights.Count: > 0 } f)
            {
                var a = (L: (int)b.X + f.Left, T: (int)b.Y + f.Top, R: (int)b.X + f.Left + f.Width, B: (int)b.Y + f.Top + f.Height);
                a = (a.L & ~1, a.T & ~1, a.R + 1 & ~1, a.B + 1 & ~1);
                if (Meets(a, left, top, right, bottom))
                    faces.Add(a);
            }
        foreach (var f in _flames.Places())
        {
            var a = (L: f.L & ~1, T: f.T & ~1, R: f.R + 1 & ~1, B: f.B + 1 & ~1);
            if (Meets(a, left, top, right, bottom) && lit.Exists(l => Meets(a, l.L, l.T, l.R, l.B)))
                faces.Add(a);
        }
        if (sprite != null && _link is { } k)
        {
            var a = (L: _lamp.X + k.Left & ~1, T: _lamp.Y + k.Top & ~1, R: _lamp.X + k.Left + k.Width + 1 & ~1, B: _lamp.Y + k.Top + k.Height + 1 & ~1);
            if (Meets(a, left, top, right, bottom) && lit.Exists(l => Meets(a, l.L, l.T, l.R, l.B)))
                faces.Add(a);
        }
        List<int> Cuts(int from, int to, Func<(int L, int T, int R, int B), (int, int)> ends) =>
            lit.Concat(faces).SelectMany(a => { var (p, q) = ends(a); return new[] { p & ~1, q + 1 & ~1 }; }).Append(from).Append(to).Where(v => v >= from && v <= to).Distinct().Order().ToList();
        var xs = Cuts(left, right, a => (a.L, a.R));
        var ys = Cuts(top, bottom, a => (a.T, a.B));
        for (int j = 0; j + 1 < ys.Count; j++)
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                int l = xs[i], t = ys[j], r = xs[i + 1], b = ys[j + 1];
                bool face = faces.Exists(a => Meets(a, l, t, r, b));
                if (!face && !lit.Exists(a => Meets(a, l, t, r, b)))
                {
                    if (rest is > 0)
                        _patches.Add(new Patch(l, t, r - l, b - t, rest.Value, light));
                    continue;
                }
                Around(l, t, r, b, zone);
                bool his = lamp && _nearLamp;
                // (Where a fire's light meets his, neither may move with the other's cells: there it is done by the pixel.)
                bool both = his && (_nears > 0 || _nearFires.Count > 0);
                if (face)
                    Pixels(l, t, r, b, shade, sprite, light, by, his, both);
                else
                    Cells(l, t, r, b, shade, light, both, both || _nearby.Take(_nears).Any(i => _sparks[i].Shot > 0) || MayBreak(l, t, r, b) ? 1 : 2, his);
            }
    }

    // Around a sprite: its own pixels one by one, the ground's in cells of two.
    private void Pixels(int left, int top, int right, int bottom, Func<int, int, float> shade, Func<int, int, float, float> sprite, Glow light, Glow by, bool his, bool fine)
    {
        const int Fine = 40;
        int width = right - left;
        _above.Clear();
        var ground = new float[width / 2 + 2];
        for (int y = top; y < bottom; y++)
        {
            if (y == top || fine || ((y ^ (his ? _lamp.Y : 0)) & 1) == 0)
                Array.Fill(ground, -1);
            int start = left;
            _row.Clear();
            float run = -1;
            for (int x = left; x < right; x++)
            {
                float a;
                // (A flame has its own light, and takes no other's color. A charged blade glows with its own.)
                if (_sparks.Length > 0 && _flames.At(x, y))
                    a = light == Glow.Blade ? sprite(x, y, 1) : light != 0 ? 0 : Math.Max(0, sprite(x, y, 1));
                else if (FaceAt(x, y) is var (figure, px, py))
                    a = sprite(x, y, figure.At(px, py, by));
                else if (_link is { } link && link.Has(x - _lamp.X - link.Left, y - _lamp.Y - link.Top))
                {
                    _self = true;
                    if (_map != null)
                        _beams.NoLink = true;
                    a = shade(x, y);
                    _self = false;
                    if (_map != null)
                        _beams.NoLink = !_living;
                }
                else
                {
                    ref float known = ref ground[x - left + ((his ? _lamp.X : 0) + left & 1) >> 1];
                    if (known < 0 || fine)
                        known = shade(x, y);
                    a = IsHollow(x, y) ? shade(x, y) : known;
                }
                a = MathF.Round(a * Fine) / Fine;
                if (a == run)
                    continue;
                if (run > 0)
                    Put(start, y, x - start, 1, run, light);
                (start, run) = (x, a);
            }
            if (run > 0)
                Put(start, y, right - start, 1, run, light);
            (_above, _row) = (_row, _above);
        }
    }

    // In cells: laid out from Link where his lamp shines, so that its edge stays with him, else from the floor. (A fire's light
    // in his cells would move with every step he takes.)
    private void Cells(int left, int top, int right, int bottom, Func<int, int, float> shade, Glow light, bool both, int cell, bool his)
    {
        // By the pixel only where his lamp gets to: a tile at a time.
        int first = left >> 3;
        Span<bool> lit = stackalloc bool[(right - 1 >> 3) - first + 1];
        Span<float> ground = stackalloc float[(right - left >> 1) + 2];
        // (Where shots light it, that is by the pixel all over.)
        bool pairs = both && !_nearby.Take(_nears).Any(i => _sparks[i].Shot > 0) && !MayBreak(left, top, right, bottom);
        _above.Clear();
        int offX = his ? _lamp.X & 1 : 0, offY = his ? _lamp.Y & 1 : 0;
        int Next(int at, int off, int end) => Math.Min(end, at + cell - ((at - off) % cell + cell) % cell);
        for (int y = top, y1; y < bottom; y = y1)
        {
            y1 = Next(y, offY, bottom);
            int start = left;
            float run = -1;
            _row.Clear();
            if (pairs)
            {
                if (y == top || (y & 7) == 0)
                    for (int i = 0; i < lit.Length; i++)
                        lit[i] = LampOn((first + i) * 8 + 4, (y & ~7) + 4);
                if (y == top || (y & 1) == 0)
                    ground.Fill(-1);
            }
            for (int x = left, x1; x < right; x = x1)
            {
                x1 = Next(x, offX, right);
                float a;
                if (pairs && !lit[(x >> 3) - first])
                {
                    ref float known = ref ground[(x >> 1) - (left >> 1)];
                    a = known >= 0 ? known : known = MathF.Round(shade(x | 1, y | 1) * 96) / 96;
                }
                else
                    a = MathF.Round(shade(Math.Max(x, x1 - 1), Math.Max(y, y1 - 1)) * 96) / 96;
                if (a == run)
                    continue;
                if (run > 0)
                    Put(start, y, x - start, y1 - y, run, light);
                (start, run) = (x, a);
            }
            if (run > 0)
                Put(start, y, right - start, y1 - y, run, light);
            (_above, _row) = (_row, _above);
        }
    }

    // Whether his lamp can light some of the tile with this middle. (Its cone, a tile's half further out.)
    private bool LampOn(int x, int y)
    {
        const float Half = 6;
        float dx = x - _lamp.X, dy = y - _lamp.Y, dist = MathF.Sqrt(dx * dx + dy * dy);
        return dist < 14 + Half || dist < Light.LampLength + Half && dx * _lamp.FaceX + dy * _lamp.FaceY > 0.45f * dist - 1.45f * Half;
    }

    // The patches of a row, and of the one above: one that goes on below is the same patch.
    private List<int> _row = new(), _above = new();
    private int _below;

    private void Put(int x, int y, int w, int h, float alpha, Glow light)
    {
        if (_row.Count == 0)
            _below = 0;
        while (_below < _above.Count && _patches[_above[_below]].X < x)
            _below++;
        if (_below < _above.Count && _patches[_above[_below]] is var a && a.X == x && a.W == w && a.Alpha == alpha && a.Y + a.H == y)
        {
            _patches[_above[_below]] = a with { H = a.H + h };
            _row.Add(_above[_below]);
            return;
        }
        _row.Add(_patches.Count);
        _patches.Add(new Patch(x, y, w, h, alpha, light));
    }

    // The room he comes from while the view slides over: it stays in sight, as dark as it was.
    private (int X, int Y)? _gone;
    private float _goneDark;

    private bool IsGone(int qx, int qy) => _gone is var (x, y) && qx * 256 + _ox - x is >= 0 and < 512 && qy * 256 + _oy - y is >= 0 and < 512;

    private bool IsBlack(int zone) => zone < 0 || _shown[zone] <= 0;

    // A quarter of a room in plain black: its tiles in sight.
    private void Black(int left, int top, int x0, int y0, int x1, int y1)
    {
        for (int y = top; y < top + 256; y += Tile)
            for (int x = left; x < left + 256; x += Tile)
                if (x < x1 && x + Tile > x0 && y < y1 && y + Tile > y0)
                    Game.Graphics.DrawWorldInFront(_black, 0, x + _ox, y + _oy, priority: 3);
    }

    // How much of the fade there is between a quarter and one next to it: all of it when nothing shows there, a hidden room or
    // none at all, less as a room comes out. A dark room fades into a lit one the same way, by how dark it is.
    private float Ends(int qx, int qy, int nx, int ny)
    {
        int zone = _map.ZoneAt(qx * 256, qy * 256), next = _map.ZoneAt(nx * 256, ny * 256);
        float Seen(int z) => _shown[z] * (1 - _dark[z]);
        if (zone < 0 || zone == next || _shown[zone] <= 0)
            return 0;
        if (next < 0 || _shown[next] <= 0)
            return 1;
        // Dark walls' tops go on from one room to the next: a dark one needs no edge there.
        if (_topDark > 0)
            return Math.Max(0, 1 - _shown[next] / _shown[zone]);
        return Seen(zone) <= 0 ? 0 : Math.Max(0, 1 - Seen(next) / Seen(zone));
    }

    // The fade at a pixel of the floor.
    private float EdgeAt(int x, int y)
    {
        int qx = x >> 8, qy = y >> 8, px = x & 255, py = y & 255;
        int sx = px < Edge ? -1 : px >= 256 - Edge ? 1 : 0, sy = py < Edge ? -1 : py >= 256 - Edge ? 1 : 0;
        float dx = sx < 0 ? px + 0.5f : 255.5f - px, dy = sy < 0 ? py + 0.5f : 255.5f - py, a = 0;
        if (sx != 0)
            a = Light.Fade(dx, Edge) * Ends(qx, qy, qx + sx, qy);
        if (sy != 0)
            a = Light.Add(a, Light.Fade(dy, Edge) * Ends(qx, qy, qx, qy + sy));
        if (sx != 0 && sy != 0)
            a = Math.Max(a, Light.Fade(MathF.Sqrt(dx * dx + dy * dy), Edge) * Ends(qx, qy, qx + sx, qy + sy));
        return a;
    }

    // The fade at a quarter's four edges, in what is in sight, and on a little over the black past them: this shade is a step
    // ahead of a picture between two frames.
    private void Edges(int qx, int qy, int x0, int y0, int x1, int y1)
    {
        int left = qx * 256, top = qy * 256, right = left + 256, bottom = top + 256;
        void Put(int l, int t, int r, int b, float alpha)
        {
            (l, t, r, b) = (Math.Max(l, x0), Math.Max(t, y0), Math.Min(r, x1), Math.Min(b, y1));
            if (alpha > 0.004f && l < r && t < b)
                _patches.Add(new Patch(l, t, r - l, b - t, alpha));
        }
        for (int side = 0; side < 4; side++)
        {
            int nx = qx + (side == 0 ? -1 : side == 1 ? 1 : 0), ny = qy + (side == 2 ? -1 : side == 3 ? 1 : 0);
            float ends = Ends(qx, qy, nx, ny);
            if (ends <= 0)
                continue;
            for (int d = 0; d < Edge; d++)
            {
                float a = Light.Fade(d + 0.5f, Edge) * ends;
                if (side < 2) Put(side == 0 ? left + d : right - 1 - d, top + Edge, side == 0 ? left + d + 1 : right - d, bottom - Edge, a);
                else Put(left + Edge, side == 2 ? top + d : bottom - 1 - d, right - Edge, side == 2 ? top + d + 1 : bottom - d, a);
            }
            if (!IsBlack(_map.ZoneAt(nx * 256, ny * 256)))
                continue;
            if (side < 2) Put(side == 0 ? left - Over : right, top, side == 0 ? left : right + Over, bottom, 1);
            else Put(left, side == 2 ? top - Over : bottom, right, side == 2 ? top : bottom + Over, 1);
        }
        for (int corner = 0; corner < 4; corner++)
        {
            int cx = (corner & 1) == 0 ? left : right - Edge, cy = corner < 2 ? top : bottom - Edge;
            int nx = qx + ((corner & 1) == 0 ? -1 : 1), ny = qy + (corner < 2 ? -1 : 1);
            if (cx >= x1 || cx + Edge <= x0 || cy >= y1 || cy + Edge <= y0
                || Ends(qx, qy, nx, qy) <= 0 && Ends(qx, qy, qx, ny) <= 0 && Ends(qx, qy, nx, ny) <= 0)
                continue;
            for (int y = cy; y < cy + Edge; y++)
                for (int x = cx, end; x < cx + Edge; x = end)
                {
                    float a = MathF.Round(EdgeAt(x, y) * 64) / 64;
                    for (end = x + 1; end < cx + Edge && MathF.Round(EdgeAt(end, y) * 64) / 64 == a;)
                        end++;
                    Put(x, y, end, y + 1, a);
                }
        }
    }

    // Takes a rectangle out of the HD patches.
    private void Cut(int l, int t, int r, int b)
    {
        for (int i = _patches.Count - 1; i >= 0; i--)
        {
            var p = _patches[i];
            int pr = p.X + p.W, pb = p.Y + p.H;
            if (p.X >= r || pr <= l || p.Y >= b || pb <= t)
                continue;
            _patches.RemoveAt(i);
            int mt = Math.Max(p.Y, t), mb = Math.Min(pb, b);
            if (p.Y < t) _patches.Add(p with { H = t - p.Y });
            if (pb > b) _patches.Add(p with { Y = b, H = pb - b });
            if (p.X < l) _patches.Add(p with { Y = mt, W = l - p.X, H = mb - mt });
            if (pr > r) _patches.Add(p with { X = r, Y = mt, W = pr - r, H = mb - mt });
        }
    }

    /// <summary>Draws it over the game's picture. (With the HUD; the map does it itself while it is seen through.)</summary>
    public void Paint(UiPainter p)
    {
        // Another mod may hold the dark back while it shows a picture of its own, such as the room he has just left.
        float seen = AppContext.GetData("OpenDungeons.DarkShown") is float shown ? shown : 1;
        if (!_on || seen <= 0 || Trial.IsOver)
            return;
        bool made = Make();
        if (_patches.Count == 0)
            return;
        var to = p.GameView;
        float sx = to.Width / (float)_view.Width, sy = to.Height / (float)_view.Height;
        int vx = _view.X - _ox, vy = _view.Y - _oy;
        var zoom = Zoom.Shown;
        // All of it as one picture, a point of it for each of the game's: thousands of rectangles take the graphics card's
        // driver longer than a fast screen leaves for a picture.
        bool whole = zoom == null && Sheet.Works;
        if (whole && !made && _laid == (to, _view))
        {
            foreach (var (place, color) in _behind)
                p.Fill(place, color * seen);
            _sheet.Draw(p, to, seen);
            return;
        }
        _behind.Clear();
        _laid = whole ? (to, _view) : default;
        if (whole)
            _sheet.Clear(_view.Width, _view.Height);
        void Fill(int l, int t, int r, int b, Color c)
        {
            if (whole)
            {
                _sheet.Lay(l, t, r, b, c);
                return;
            }
            int px = to.X + (int)MathF.Round(l * sx), py = to.Y + (int)MathF.Round(t * sy);
            int w = to.X + (int)MathF.Round(r * sx) - px, h = to.Y + (int)MathF.Round(b * sy) - py;
            if (w > 0 && h > 0)
                p.Fill(new Rectangle(px, py, w, h), c * seen);
        }
        // The parts of one of the HUD's pixels that show what is behind it.
        void FillBehind(int x, int y, Color c, bool light)
        {
            for (int parts = _hud.Behind(x - HudX, y, light), i = 0; parts >> i != 0; i++)
                if ((parts >> i & 1) != 0 && Part(to.X + x * sx, to.Y + y * sy, sx, sy, i, light) is { Width: > 0, Height: > 0 } q)
                {
                    p.Fill(q, c * seen);
                    if (whole)
                        _behind.Add((q, c));
                }
        }
        foreach (var a in _patches)
        {
            int l = Math.Max(a.X - vx, 0), r = Math.Min(a.X + a.W - vx, _view.Width), t = Math.Max(a.Y - vy, 0), b = Math.Min(a.Y + a.H - vy, _view.Height);
            if (r <= l || b <= t)
                continue;
            // (No alpha: added to what is there.)
            var (red, green, blue) = ColorOf(a.Of);
            var c = a.Paint is { } paint ? paint : a.Of != 0 ? new Color((int)(a.Alpha * red), (int)(a.Alpha * green), (int)(a.Alpha * blue), 0) : new Color(0, 0, 0, (int)(a.Alpha * 255));
            if (zoom is { } part)
            {
                FillNear(p, to, part, l, t, r, b, c * seen);
                continue;
            }
            // Around the HUD's own pixels, row by row where it has some.
            for (int y = t, end; y < b; y = end)
            {
                bool hud = _hud.HasRow(y);
                for (end = y + 1; !hud && end < b && !_hud.HasRow(end);)
                    end++;
                if (!hud)
                {
                    Fill(l, y, r, end, c);
                    continue;
                }
                for (int x = l, stop; x < r; x = stop + 1)
                {
                    for (stop = x; stop < r && !_hud.Draws(stop - HudX, y);)
                        stop++;
                    if (stop > x)
                        Fill(x, y, stop, end, c);
                    if (stop < r)
                        FillBehind(stop, y, c, a.Of != 0);
                }
            }
        }
        if (whole)
            _sheet.Draw(p, to, seen);
    }

    private readonly Sheet _sheet = new();
    // What the sheet was laid for, and what is drawn behind the HUD's pixels beside it.
    private (Rectangle, (int, int, int, int)) _laid;
    private readonly List<(Rectangle, Color)> _behind = new();

    // One of the 3 x 3 parts of a pixel that begins there in the window and is this large. (A window's pixel with its middle just
    // on the line between two parts can be either's: the graphics card decides. So the dark takes it along, and light,
    // which would show twice on it, does not.)
    private static Rectangle Part(float x, float y, float wide, float high, int part, bool light)
    {
        const float Parts = HudFilter.Parts;
        int px = part % HudFilter.Parts, py = part / HudFilter.Parts;
        float close = light ? -0.02f : 0.02f;
        int l = (int)MathF.Ceiling(x + wide * px / Parts - 0.5f - close), t = (int)MathF.Ceiling(y + high * py / Parts - 0.5f - close);
        int r = (int)MathF.Floor(x + wide * (px + 1) / Parts + 0.5f + close), b = (int)MathF.Floor(y + high * (py + 1) / Parts + 0.5f + close);
        return new Rectangle(l, t, r - l, b - t);
    }

    // The same with the camera nearer or farther away: the HUD keeps its size, what is under it doesn't.
    // (It is drawn apart then, over the filtered picture: its pixels stay square.)
    private void FillNear(UiPainter p, Rectangle to, Vector4 part, int l, int t, int r, int b, Color c)
    {
        float scale = p.GameScale, hudX = (to.Width / scale - 256) / 2;
        float Across(int x) => (x / (float)_view.Width - part.X) / part.Z * to.Width;
        float Down(int y) => (y / (float)_view.Height - part.Y) / part.W * to.Height;
        // (As in a mirror, its left is on the right.)
        if (part.Z < 0)
            (l, r) = (r, l);
        int left = Math.Max((int)MathF.Round(Across(l)), 0), right = Math.Min((int)MathF.Round(Across(r)), to.Width);
        int top = Math.Max((int)MathF.Round(Down(t)), 0), bottom = Math.Min((int)MathF.Round(Down(b)), to.Height);
        if (right <= left)
            return;
        // Where one of the HUD's pixels begins in the window.
        int ToX(int x) => (int)MathF.Round((x + hudX) * scale);
        int ToY(int y) => (int)MathF.Round(y * scale);
        void Put(int x, int y, int x2, int y2)
        {
            if (x2 > x && y2 > y)
                p.Fill(new Rectangle(to.X + x, to.Y + y, x2 - x, y2 - y), c);
        }
        int row = (int)(top / scale);
        while (ToY(row + 1) <= top)
            row++;
        while (row > 0 && ToY(row) > top)
            row--;
        for (int y = top, end; y < bottom; y = end)
        {
            bool hud = _hud.HasRow(row);
            for (row++; !hud && ToY(row) < bottom && !_hud.HasRow(row);)
                row++;
            end = Math.Min(ToY(row), bottom);
            if (!hud)
            {
                Put(left, y, right, end);
                continue;
            }
            int from = left, x = (int)MathF.Floor(left / scale - hudX) - 1;
            for (; ToX(x) < right; x++)
                if (_hud.Draws(x, row - 1))
                {
                    Put(from, y, Math.Min(ToX(x), right), end);
                    from = Math.Max(from, ToX(x + 1));
                }
            Put(from, y, right, end);
        }
    }
}
