using Triforge.Api;

namespace OpenInteriors;

/// <summary>Who waits in a room Link is not in: the ones of its list that are alive, at their places, as the game would draw them.</summary>
public sealed class Dwellers
{
    /// <summary>The light one gives, from one or more points of the room. <paramref name="Step"/>: where it has got to, the same light each time it is there.</summary>
    public readonly record struct Fire(int Index, Glow Of, int Step, (float X, float Y)[] At);

    /// <summary>One of them to draw: a picture, where its place is in it, and its place in the room. Flames burn by themselves.</summary>
    public readonly record struct Piece(ModImage Image, int OriginX, int OriginY, float X, float Y, bool Flame);

    private const int GuardedBy = 0x800, KeyDrop = 0xe4, Unseen = 0xe0, Switch = 0x1e, Beetle = 0x26;
    private const int BarLength = 4, BarStep = 16, BarTurn = 256, BarSteps = 64, IcePalace = 18;

    // Which of its pictures one shows where it waits, which way it looks, and for how many frames each. (Those that hide, or are in a
    // wall, show nothing.)
    private static readonly Dictionary<int, (int[] Frames, int Direction, int Each)> Looks = new()
    {
        [0x15] = (new[] { 0, 1, 2, 3 }, 0, 4), [0x23] = (new[] { 0, 1 }, 0, 16), [0x24] = (new[] { 0, 1 }, 0, 16),
        [0x81] = (new[] { 0, 1 }, 0, 16), [0x88] = (new[] { 0, 1, 2, 1 }, 0, 8), [0x8e] = (new[] { 0, 1 }, 0, 16),
        [0xe3] = (new[] { 0, 1 }, 0, 8), [0xa2] = (new[] { 0, 1, 2, 3 }, 0, 16),
    };
    private static readonly HashSet<int> Hidden = new() { 0x8f, 0x91, 0x95, 0x96, 0x97, 0x98, 0x9a, 0x9d, 0xa3, 0xa4 };
    private static readonly HashSet<int> Flames = new() { 0x15, 0x5b, 0x5c, 0x7e, 0x7f, 0x80 };

    private readonly Func<int, int, bool> _isDead;
    private static readonly Dictionary<ModImage, ModImage> s_blue = new();
    private int _clock;

    private readonly Options _options;

    /// <summary><paramref name="isDead"/>: whether the one at a place in a room's list is.</summary>
    public Dwellers(Options options, Func<int, int, bool> isDead) => (_options, _isDead) = (options, isDead);

    public void Step() => _clock++;

    /// <summary>Has their pictures made, all of them.</summary>
    public void Ready(int room)
    {
        foreach (int type in Floors.Now(room).Sprites.Where(p => !p.IsKeyDrop && p.B1 < Unseen).Select(p => (int)p.Type).Distinct().Where(t => !Hidden.Contains(t)))
            if (Looks.TryGetValue(type, out var look))
                foreach (int frame in look.Frames)
                    Game.Sprites[(SpriteId)type].Pictures.Frame(frame, look.Direction);
            else
                Game.Sprites[(SpriteId)type].Pictures.Frame(0, 2);
    }

    /// <summary>Those of a room, the furthest up first. <paramref name="kept"/>: what is kept of the room.</summary>
    public IEnumerable<Piece> In(int room, int kept) => All(room, kept).OrderBy(p => p.Y);

    // Those of its list that are there and show.
    private IEnumerable<(int Index, RoomSprite Sprite)> There(int room, int kept)
    {
        if ((kept & GuardedBy) != 0)   // its boss is beaten: the game sets nobody up
            yield break;
        int index = -1;
        foreach (var p in Floors.Now(room).Sprites)
        {
            if (p.IsKeyDrop || p.Type != KeyDrop && p.B1 >= Unseen)
                continue;
            index++;
            if (!Hidden.Contains(p.Type) && !_isDead(room, index))
                yield return (index, p);
        }
    }

    // The turn a fire bar is at.
    private double Angle(int type, int steps)
    {
        int turn = Game.Memory.cur_palace_index_x2 == IcePalace ? BarTurn * 2 : BarTurn;
        return (int)((long)(_clock % turn) * steps / turn) * Math.Tau / steps * (type == 0x7e ? 1 : -1);
    }

    private static (float X, float Y) OnBar(double angle, int i, int x, int y) => (x + 8 + (float)Math.Cos(angle) * i * BarStep, y + 8 + (float)Math.Sin(angle) * i * BarStep);

    /// <summary>The lights they give, as those Link is among do (<see cref="Sparks"/>).</summary>
    public IEnumerable<Fire> Fires(int room, int kept)
    {
        foreach (var (index, p) in There(room, kept))
        {
            var (of, effect) = p.Type switch
            {
                0x7e or 0x7f or 0x80 => (Glow.Fire, Effect.EnemyFire),
                0x15 or 0x82 => (Glow.Red, Effect.Antifairies),
                0xe3 => (Glow.Fairy, Effect.Fairies),
                _ => ((Glow)0, Effect.EnemyFire),
            };
            if (of == 0 || !_options.Lights(effect))
                continue;
            int x = p.X * 16, y = p.Y * 16;
            if (p.Type is not (0x7e or 0x7f))
            {
                yield return new Fire(index, of, 0, new[] { (x + 8f, y + 8f) });
                continue;
            }
            double angle = Angle(p.Type, BarSteps);
            yield return new Fire(index, of, (int)Math.Round(angle / Math.Tau * BarSteps), Enumerable.Range(1, BarLength).Select(i => OnBar(angle, i, x, y)).ToArray());
        }
    }

    private IEnumerable<Piece> All(int room, int kept)
    {
        foreach (var (_, p) in There(room, kept))
        {
            int x = p.X * 16, y = p.Y * 16;
            var (frames, direction, each) = Looks.TryGetValue(p.Type, out var look) ? look : (new[] { 0 }, 2, 1);
            var frame = Game.Sprites[(SpriteId)p.Type].Pictures.Frame(frames[_clock / each % frames.Length], direction);
            if (frame == null)
                continue;
            // (A beetle is red or blue by its column.)
            bool blue = p.Type == Switch ? Game.Memory.orange_blue_barrier_state != 0 : p.Type == Beetle && p.X % 2 != 0;
            var image = blue ? Blue(frame.Image) : frame.Image;
            bool flame = Flames.Contains(p.Type);
            if (p.Type is 0x7e or 0x7f)
            {
                // (Its picture is the whole of it: each flame is one of it, a picture of its own for the game's motion smoothing.)
                double angle = Angle(p.Type, BarTurn * 2);
                for (int i = BarLength; i > 0; i--)
                {
                    var at = OnBar(angle, i, x, y);
                    yield return new Piece(One(image, i), BarStep / 2, BarStep / 2, at.X, at.Y, flame);
                }
            }
            else
                yield return new Piece(image, frame.OriginX, frame.OriginY, x, y, flame);
        }
    }

    /// <summary>Has the game make the pictures of the crystal switches, which takes it a while the first time.</summary>
    public static void Blue()
    {
        if (Game.Sprites[(SpriteId)Switch].Pictures.Frame(0, 2) is { } frame)
            Blue(frame.Image);
    }

    public static bool HasSwitches(int room) => SwitchesOf(room).Any();

    private static IEnumerable<RoomSprite> SwitchesOf(int room) => Floors.Now(room).Sprites.Where(p => p.Type == Switch && !p.IsKeyDrop && p.B1 < Unseen);

    /// <summary>A room's crystal switches, red or blue as they are now, and where they are in a picture of it (a room a side).</summary>
    public static List<(uint[] Pixels, int Width, int X, int Y)> Switches(int room)
    {
        var there = new List<(uint[], int, int, int)>();
        foreach (var p in SwitchesOf(room))
        {
            if (Game.Sprites[(SpriteId)Switch].Pictures.Frame(0, 2) is not { } frame)
                break;
            var image = Game.Memory.orange_blue_barrier_state != 0 ? Blue(frame.Image) : frame.Image;
            there.Add((image.GetPixels(), image.Width, p.X * 16 - frame.OriginX, p.Y * 16 - frame.OriginY));
        }
        return there;
    }

    /// <summary>Puts one into such a picture.</summary>
    public static void Put(uint[] picture, (uint[] Pixels, int Width, int X, int Y) one)
    {
        const int Side = Sight.Side;
        for (int i = 0; i < one.Pixels.Length; i++)
        {
            int x = one.X + i % one.Width, y = one.Y + i / one.Width;
            if (one.Pixels[i] >> 24 >= 128 && x is >= 0 and < Side && y is >= 0 and < Side)
                picture[y * Side + x] = one.Pixels[i] | 0xff000000;
        }
    }

    private ModImage One(ModImage bar, int i) => _flames[i - 1] ??= bar.Crop(0, bar.Height - i * BarStep, BarStep, BarStep);
    private readonly ModImage[] _flames = new ModImage[BarLength];

    // What is red in it, not orange, is blue.
    private static ModImage Blue(ModImage red) => s_blue.TryGetValue(red, out var blue) ? blue
        : s_blue[red] = red.Recolor(c => (c & 0xff) > (c >> 16 & 0xff) && (c >> 16 & 0xff) >= (c >> 8 & 0xff) ? c & 0xff00ff00 | (c & 0xff) << 16 | c >> 16 & 0xff : c);
}
