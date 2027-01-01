namespace OpenInteriors;

/// <summary>Light as numbers, 0 none to 1 full. No game in it: distances in pixels.</summary>
public static class Light
{
    public const int Reach = 128;
    /// <summary>How far off a doorway's middle Link still sees through it.</summary>
    private const int InLine = 14;
    public const float Half = 12;
    private const float Spread = 0.45f;

    /// <summary>
    /// Light through a doorway: <paramref name="across"/> from the middle of the opening, <paramref name="depth"/> into
    /// the dark from the line between the zones. It comes up between the door's back and its mouth, and spreads from there.
    /// </summary>
    public static float Beam(float across, float depth, float back, float mouth)
    {
        across = Math.Abs(across);
        float t = depth - mouth;
        if (depth <= back || t >= Reach)
            return 0;
        float width = Half + Math.Max(t, 0) * Spread, edge = 4 + Math.Max(t, 0) * 0.25f;
        float side = Step(0, 1, (width + edge - across) / edge);
        if (t < 0)
            return side * Step(back, mouth, depth);
        float far = 1 - t / Reach;
        return side * far * (2 - far);
    }

    /// <summary>
    /// How dark the shadow of something low is <paramref name="behind"/> pixels past it, <paramref name="far"/> from the light. The
    /// light is not much higher: the nearer to it, the shorter the shadow. <paramref name="low"/>: the light is no higher, a flame.
    /// </summary>
    public static float Shadow(float far, float behind, bool low = false)
    {
        float length = low ? 90 : Math.Clamp(far * 0.9f, 20, 90);
        return (low ? 0.92f : 0.75f) * Fade(behind - length * 0.3f, length * 0.7f);
    }

    /// <summary>
    /// Link looks in by a doorway: in line with its opening, and near. <paramref name="across"/>, <paramref name="depth"/>: his
    /// place from its middle, along the wall and away from it.
    /// </summary>
    public static bool Peeks(int across, int depth) => Math.Abs(across) <= InLine && Math.Abs(depth) <= Reach;

    /// <summary>How far the lamp lights, by the game's option "Lamp's reach" (from Triforge 1.15.0 on).</summary>
    public static int LampLength { get; private set; } = UsualLamp;
    private const int UsualLamp = 88;
    // (Not in the modding API. The game keeps it from a quarter to three times.)
    private static readonly Func<float> LampReach = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.Presentation.Hd.HdScene")).FirstOrDefault(t => t != null)
        ?.GetProperty("LampReach", typeof(float))?.GetMethod?.CreateDelegate<Func<float>>();

    /// <summary>Once a frame: the player may have changed it.</summary>
    public static void Look() => LampLength = LampReach == null ? UsualLamp : (int)MathF.Round(UsualLamp * Math.Clamp(LampReach(), 0.25f, 3));

    private const float Ambient = 0.06f, PerTorch = 0.22f, RoomAmbient = 0.58f, RoomPerTorch = 0.08f;

    /// <summary>
    /// The lamp's light as Triforge draws it in a dark room (its HD lights, HdPrep.fx LampCone): a cone from Link the way he
    /// faces and a little light at his feet. <paramref name="dx"/>, <paramref name="dy"/>: the place from Link.
    /// </summary>
    public static float Lamp(float dx, float dy, int faceX, int faceY, float flicker)
    {
        float cone = Cone(dx, dy, faceX, faceY);
        if (cone <= 0)
            return 0;
        float dark = Seen(Ambient);
        return (Seen(Math.Min(Ambient + cone * flicker, 1)) - dark) / (Seen(1) - dark);
    }

    /// <summary>The cone alone.</summary>
    public static float Cone(float dx, float dy, int faceX, int faceY)
    {
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist >= LampLength)
            return 0;
        float fall = 1 - Step(LampLength * 0.35f, LampLength, dist);
        float way = dist < 1 ? 1 : Step(0.45f, 0.80f, (dx * faceX + dy * faceY) / dist);
        return Math.Max(fall * way, (1 - Step(4, 14, dist)) * 0.6f);
    }

    /// <summary>How far a fire of the room keeps the dark off itself.</summary>
    public const int FireLength = 26;

    /// <summary>A brazier or a lit torch is never in the dark: all of it is seen, and the floor by it less and less.</summary>
    public static float Fire(float dx, float dy) => Fade(MathF.Sqrt(dx * dx + dy * dy) - 10, FireLength - 10);

    /// <summary>How far a fireball lights.</summary>
    public const int SparkLength = 44;
    /// <summary>The furthest an explosion does.</summary>
    public const int BlastLength = 84;

    /// <summary>A fireball's light: less and less from its middle, with no edge to be seen.</summary>
    public static float Spark(float dx, float dy, float reach)
    {
        float left = 1 - (dx * dx + dy * dy) / (reach * reach);
        return left <= 0 ? 0 : left * left * left;
    }

    /// <summary>The game's own round lights, in the rooms it lights itself.</summary>
    public static float Round(float dx, float dy, float reach)
    {
        dy *= 1.15f;
        float square = dx * dx + dy * dy;
        return square >= reach * reach ? 0 : 1 - Step(reach * 0.3f, reach, MathF.Sqrt(square));
    }

    /// <summary>How bright the game keeps a dark room, by the torches lit.</summary>
    public static float Dusk(int torches) => Math.Min(Ambient + PerTorch * torches, 0.95f);

    /// <summary>The lamp's flicker at a frame, the game's.</summary>
    public static float Flicker(int frame) => 1 + 0.04f * MathF.Sin(frame * 0.21f) + 0.03f * MathF.Sin(frame * 0.123f + 1.7f);

    /// <summary>How dark a dark room is with some torches lit, beside how it looks as a lit one: 1 with none, less with each.</summary>
    public static float Dark(int torches)
    {
        static float Left(int n) => Math.Min(1, Seen(Math.Min(Ambient + PerTorch * n, 0.95f)) / Seen(Math.Min(RoomAmbient + RoomPerTorch * n, 0.95f)));
        return (1 - Left(torches)) / (1 - Left(0));
    }

    // A light level with the tint the game gives it (cold when low), by its brightness.
    public static float Seen(float light) => light * (0.574f + 0.419f * Math.Min(1, light * 1.3f));

    /// <summary>A fade from 1 at an edge to 0 at <paramref name="width"/> from it.</summary>
    public static float Fade(float distance, float width) => 1 - Step(0, width, distance);

    private static float Step(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Two lights at one place.</summary>
    public static float Add(float a, float b) => 1 - (1 - a) * (1 - b);
}
