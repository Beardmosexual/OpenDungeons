using System;
using System.Reflection;
using Triforge.Api;

namespace Beardmo.EasterEggs;

/// <summary>
/// The rarer part of <see cref="DeathPose"/>: three villagers sprint in and kick Link while he lies there. They knock him
/// below the game over menu and go on until the player has chosen; a fairy sees to them (<see cref="DeathFairy"/>). Needs pictures that turn
/// (Triforge 1.0.7), looked up by name so that a mod built for an older one can hold this file too.
/// </summary>
internal sealed class DeathMob
{
    private const int Menu = 9, MenuTime = 185;
    private const int RunSpeed = 5, Cycle = 30, Strikes = 10, Hits = 13, Recovers = 21, EveryBigKick = 7, Outside = 18, OutOfReach = 9;
    // In a wide picture they come from farther away: a little later, and a little faster.
    private const double Gravity = 0.24, Hurry = 7.5;
    // Where he ends up, on the screen: in the middle, under the menu's last line.
    private const int RestX = 128, RestY = 211;

    // Who, where they stand beside him, when they get there. They face him.
    private static readonly (PersonId Who, int Side, int X, int Y, int Arrives)[] Mob =
    {
        (PersonId.YoungLady, 0, 1, -9, 50),
        (PersonId.RunningMan, 1, -25, 1, 32),
        (PersonId.OldLady, -1, 25, 1, 41),
    };

    private static readonly Type Style = typeof(Look).Assembly.GetType("Triforge.Api.PictureStyle");
    private static readonly MethodInfo DrawStyled = Style == null ? null : typeof(GraphicsRegistry).GetMethod("DrawScreen",
        new[] { typeof(ModImage), typeof(int), typeof(double), typeof(double), Style });

    private readonly bool _staysPut;
    private readonly int[] _struck = new int[Mob.Length];
    private readonly double[] _speed = new double[Mob.Length];
    private readonly int[] _arrives = new int[Mob.Length];
    private int _time, _hits;
    private DeathFairy _fairy;
    private double _x, _y, _height, _rise, _aside, _drift, _angle, _turn, _spin;

    /// <summary>How much of the picture there is on either side of the console's 256 pixels (none in a Triforge that does not say).</summary>
    internal static int Side => Game.World.GetType().GetProperty("View")?.GetValue(Game.World) is ValueTuple<int, int, int, int> view ? Math.Max(0, (view.Item3 - 256) / 2) : 0;

    /// <summary>How many frames later they arrive in this picture.</summary>
    internal static int Later => (int)Math.Ceiling(Side / Hurry);

    /// <summary>Whether this Triforge can turn pictures.</summary>
    public static bool IsPossible => DrawStyled != null;

    /// <summary>Link's feet, on the screen.</summary>
    public DeathMob(int x, int y)
    {
        (_x, _y) = (x, y);
        // (With a fairy he gets up again, so he must still be where he fell.)
        _staysPut = DeathFairy.Bottle() >= 0;
        if (_staysPut)
            _fairy = new DeathFairy(DeathFairy.Bottle());
        // They start outside the picture, however wide: with a long way to go, they run faster.
        int more = Side, later = Later;
        for (int i = 0; i < Mob.Length; i++)
        {
            int place = x + Mob[i].X, way = more + Outside + (Mob[i].Side > 0 ? place : 256 - place);
            _arrives[i] = Mob[i].Arrives + later;
            _speed[i] = Math.Max(RunSpeed, (double)way / _arrives[i]);
        }
    }

    /// <summary>Once a frame: all of them, Link too.</summary>
    public void Draw(ModImage link)
    {
        _time++;
        _fairy?.Step(_x, _y);
        Fall();
        for (int i = 0; i < Mob.Length; i++)
            if (Phase(i) == Hits && _height < OutOfReach)
            {
                _struck[i] = _time;
                Hit(Mob[i].Side);
            }
        if (_hits > 0 && !_staysPut)
        {
            double left = Math.Max(1, MenuTime - _time);
            _x += (RestX - _x) / left;
            _y += (RestY - _y) / left;
        }

        Villager(0);
        Turned(link, _x + _aside - link.Width / 2.0, _y - _height - link.Height, _angle + _spin, link.Width / 2.0, link.Height * 0.6);
        Villager(1);
        Villager(2);
        _fairy?.Draw();
        for (int i = 0; i < Mob.Length; i++)
            if (_struck[i] > 0 && _time - _struck[i] < 6)
                Turned(Star, _x + _aside - 11 * Mob[i].Side - 4, _y - (Mob[i].Side == 0 ? 20 : 12), 20 * (_time - _struck[i]), 4.5, 4.5);
    }

    // Where a villager is in the kick, or -1 while running.
    private int Phase(int i) => _fairy is { IsNoticed: true } || _time < _arrives[i] ? -1 : (_time - _arrives[i]) % Cycle;

    private void Hit(int side)
    {
        _hits++;
        bool big = _hits % EveryBigKick == 0;
        int way = side != 0 ? side : _hits % 2 == 0 ? 1 : -1;
        // (Just fast enough for a hop this high, wherever in the air he is hit.)
        _rise = Math.Sqrt(2 * Gravity * Math.Max(0, (big ? 26 : 6) - _height));
        _drift = way * (big ? 1.2 : 0.8);
        _turn = way * 5;
        if (big)
            _spin = -360 * way;
        Game.Sound.PlayEffect(big ? SoundEffect.Thud : SoundEffect.EnemyHit);
    }

    // Up in the air, down again, and back to lying flat between them.
    private void Fall()
    {
        _height += _rise;
        _rise -= Gravity;
        if (_height <= 0)
            (_height, _rise) = (0, 0);
        _aside = (_aside + _drift) * 0.93;
        _drift *= 0.9;
        _angle = (_angle + _turn) * 0.86;
        _turn *= 0.8;
        _spin = _spin > 0 ? Math.Max(0, _spin - 13) : Math.Min(0, _spin + 13);
    }

    private void Villager(int i)
    {
        var (who, side, atX, atY, _) = Mob[i];
        double x = _x + atX, y = _y + atY;
        if (_fairy is { IsNoticed: true })
        {
            _fairy.Villager(who, side, x, y);
            return;
        }
        int phase = Phase(i), from = side != 0 ? -side : 1;
        if (phase < 0)
        {
            Runs(who, x + from * (_arrives[i] - _time) * _speed[i], y, from < 0, _time);
            return;
        }

        // Leans back, throws the body behind the kick, and straightens up.
        double lean = phase < Strikes ? -20.0 * phase / Strikes
            : phase < Hits ? -20 + 40.0 * (phase - Strikes + 1) / (Hits - Strikes + 1)
            : phase < Recovers ? 20 - 20.0 * (phase - Hits) / (Recovers - Hits) : 0;
        double lunge = Math.Max(0, lean) / 5;
        var picture = Game.Graphics.PersonPicture(who, side > 0 ? Facing.Right : side < 0 ? Facing.Left : Facing.Down, phase < Recovers ? 1 : 0);
        double hipX = x + side * (lunge + 1), hipY = y + (side == 0 ? lunge : 0) - 6;
        // The kicking leg swings from behind to straight ahead (or toward us).
        double leg = side == 0 ? 90 : side * (100 - (lean + 20) * 2.6);
        bool kicks = phase is >= 3 and < Recovers;
        if (kicks && side != 0 && lean < 0)
            Leg(i, hipX, hipY, side, leg);
        Turned(picture.Image, x + side * lunge - 8, y + (side == 0 ? lunge : 0) - 24, side == 0 ? lean / 3 : side * lean, 8, 23);
        if (kicks && lean >= 0)
            Leg(i, hipX, hipY, side, leg);
    }

    private static void Leg(int i, double x, double y, int side, double angle) =>
        Turned(side < 0 ? Legs[i].Left : Legs[i].Right, side < 0 ? x - 9 : x + 2, y - 2, angle, side < 0 ? 9 : -2, 2);

    internal static void Runs(PersonId who, double x, double y, bool right, int time) =>
        Turned(Game.Graphics.PersonPicture(who, right ? Facing.Right : Facing.Left, time / 3 % 4).Image, x - 8, y - 24 - time / 3 % 2,
            right ? 14 : -14, 8, 23);

    internal static void Turned(ModImage image, double x, double y, double angle, double pivotX, double pivotY)
    {
        object style = Activator.CreateInstance(Style);
        Style.GetProperty("Angle").SetValue(style, angle);
        Style.GetProperty("PivotX").SetValue(style, (double?)pivotX);
        Style.GetProperty("PivotY").SetValue(style, (double?)pivotY);
        Style.GetProperty("InFront").SetValue(style, true);
        DrawStyled.Invoke(Game.Graphics, new[] { image, 0, x, y, style });
    }

    // A short leg and the shoe each of them wears, in the order of Mob.
    private static readonly (ModImage Right, ModImage Left)[] Legs =
    {
        Leg(0xff6ba5f7, 0xff1031ce),   // bare, red shoes
        Leg(0xff2118c6, 0xff216bbd),   // red trousers, brown shoes
        Leg(0xff6ba5f7, 0xff6363de),   // bare, pink shoes
    };

    private static (ModImage, ModImage) Leg(uint cloth, uint shoe)
    {
        string[] rows = { "....555", "5555ss5", "5lllss5", "5555555" };
        return (Drawing(false, cloth, shoe, rows), Drawing(true, cloth, shoe, rows));
    }

    internal static readonly ModImage Star = Drawing(false, 0, 0,
        "....y....",
        ".y..y..y.",
        "..y.w.y..",
        "...www...",
        "yywwwwwyy",
        "...www...",
        "..y.w.y..",
        ".y..y..y.",
        "....y....");

    private static ModImage Drawing(bool mirrored, uint cloth, uint shoe, params string[] rows)
    {
        int width = rows[0].Length;
        var pixels = new uint[width * rows.Length];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = rows[i / width][mirrored ? width - 1 - i % width : i % width] switch
            {
                '5' => 0xff292929, 'l' => cloth, 's' => shoe, 'w' => 0xffffffff, 'y' => 0xff41def6, _ => 0,
            };
        return new ModImage(width, rows.Length, pixels);
    }
}
