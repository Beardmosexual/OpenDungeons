using System;
using Triforge.Api;

namespace Beardmo.EasterEggs;

/// <summary>
/// The fairy of a bottle, when she finds villagers kicking Link (<see cref="DeathMob"/>): she knocks the two women off the
/// screen, chases the man out on the left and back in, and gets him as he stops to look back. Only then does she see to Link.
/// The game is held where it finds the bottle meanwhile, and finds it (again) afterwards: a state loaded in between goes on well.
/// </summary>
internal sealed class DeathFairy
{
    private const int FindsBottle = 5, FairyInBottle = 6, Revival = 10;
    // The first of her two pictures in the game's sprites, their palette.
    private const int Wings = 0x4b, Colors = 2;
    // When what happens, in frames.
    private const int Risen = 34, Angry = 66, FirstBonk = 82, SecondBonk = 108, Flees = 112, Follows = 124;
    private const int Gap = 22, LooksBack = 34, Strike = 14, Calms = 34, Returns = 34;
    // How fast they run in the console's own picture, and how much picture more makes it once more as fast.
    private const double Pace = 4.5, Twice = 300;

    // Where the picture ends on the left, and with it how far everybody has to go.
    private readonly double _out = -20 - DeathMob.Side, _wide = 1 + DeathMob.Side / Twice;
    private double Run => Pace * _wide;

    private readonly int _bottle;
    private int _time = -1, _leaves, _back, _stops, _hit, _end;
    private bool _done;
    private double _x, _y, _fairyX, _fairyY, _fromX, _fromY, _stopX, _tilt;
    private ModImage[] _pictures;

    public DeathFairy(int bottle) => _bottle = bottle;

    /// <summary>The first bottle with a fairy, -1 for none.</summary>
    public static int Bottle()
    {
        for (int i = 0; i < 4; i++)
            if (Game.Memory.Get_link_bottle_info(i) == FairyInBottle)
                return i;
        return -1;
    }

    /// <summary>The villagers have seen her, or are gone: <see cref="Villager"/> draws them.</summary>
    public bool IsNoticed => _done || _time > Risen;

    /// <summary>Once a frame, with Link's feet on the screen.</summary>
    public void Step(double x, double y)
    {
        var m = Game.Memory;
        if (_done || _time < 0 && m.submodule_index != Revival)
            return;
        if (_time < 0)
        {
            (_x, _y, _fairyX, _fairyY) = (x, y, x, y - 12);
            m.Set_link_bottle_info(_bottle, FairyInBottle);
            m.submodule_index = FindsBottle;
            Plan();
            Game.Sound.PlayEffect(SoundEffect.Fairy);
        }
        m.some_menu_ctr = 2;   // (the game counts this down before it goes on)
        _time++;
        Fly();
        if (_time >= _end)
        {
            _done = true;
            m.some_menu_ctr = 0;
        }
    }

    // How long the man runs depends on where Link lies.
    private void Plan()
    {
        _stopX = _x > 180 ? _x - 50 : 212;
        _leaves = Flees + (int)Math.Ceiling((ManX - _out) / Run);
        _back = _leaves + Gap;
        _stops = _back + (int)Math.Ceiling((_stopX - _out) / Run);
        _hit = _stops + LooksBack;
        _end = _hit + Calms + Returns;
    }

    private double ManX => _x - 25;
    private double Above => _y - 46;

    private void Fly()
    {
        int t = _time;
        double bob = 2 * Math.Sin(t * 0.25);
        _tilt = 0;
        if (t <= Risen)
            (_fairyX, _fairyY) = (_x, _y - 12 + (Above - _y + 12) * Ease(t, 0, Risen));
        else if (t <= Angry)   // (shakes with anger)
            (_fairyX, _fairyY) = (_x + (t / 2 % 2 * 2 - 1) * Math.Min(3, (t - Risen) / 6.0), Above);
        else if (t <= FirstBonk)
            Dive(Angry, FirstBonk, _x, Above, _x + 1, _y - 9 - 22, 20);
        else if (t <= SecondBonk)
            Dive(FirstBonk, SecondBonk, _x + 1, _y - 31, _x + 25, _y - 22, 38);
        else if (t <= Follows)
            (_fairyX, _fairyY) = (_x + 25 - 6 * Ease(t, SecondBonk, Follows), _y - 22 - 14 * Ease(t, SecondBonk, Follows));
        else if (t <= _hit - Strike)   // (behind him to the left, and unseen until he looks back)
        {
            (_fairyX, _fairyY) = (Math.Max(_out - 10, _x + 19 - (t - Follows) * (Run + 1)), _y - 24 + bob);
            _tilt = -20;
            (_fromX, _fromY) = (_fairyX, _fairyY);
        }
        else if (t <= _hit)
        {
            double part = (double)(t - _hit + Strike) / Strike;
            (_fairyX, _fairyY) = (_fromX + (_stopX - 4 - _fromX) * part, _fromY + (_y - 18 - _fromY) * part);
            _tilt = 25;
        }
        else if (t <= _hit + Calms)
            (_fairyX, _fairyY) = (_stopX - 4, _y - 18 - 16 * Ease(t, _hit, _hit + 16) + bob);
        else
        {
            double part = Ease(t, _hit + Calms, _end);
            (_fairyX, _fairyY) = (_stopX - 4 + (_x - _stopX + 4) * part, _y - 34 + 22 * part - 14 * Math.Sin(part * Math.PI));
        }

        if (t == Angry || t == FirstBonk + 8 || t == _hit - Strike)
            Game.Sound.PlayEffect(SoundEffect.Swish);
        if (t == FirstBonk || t == SecondBonk)
            Game.Sound.PlayEffect(SoundEffect.EnemyHit);
        if (t == _hit)
            Game.Sound.PlayEffect(SoundEffect.Thud);
        if (t % 8 == 0 && (t > Flees && t < _leaves || t > _back && t < _stops))
            Game.Sound.PlayEffect(SoundEffect.DashStep);
    }

    // Up in a curve first, then down on a head, faster and faster.
    private void Dive(int from, int to, double x0, double y0, double x1, double y1, double up)
    {
        double part = (double)(_time - from) / (to - from), fast = part * part;
        (_fairyX, _fairyY) = (x0 + (x1 - x0) * fast, y0 + (y1 - y0) * fast - up * Math.Sin(part * Math.PI));
        _tilt = part > 0.5 ? 30 : -20;
    }

    private double Ease(int time, int from, int to)
    {
        double part = Math.Clamp((double)(time - from) / (to - from), 0, 1);
        return part * part * (3 - 2 * part);
    }

    /// <summary>One of them, who stood at this place beside Link.</summary>
    public void Villager(PersonId who, int side, double x, double y)
    {
        if (_done)
            return;
        int t = _time;
        if (side <= 0)
        {
            int bonk = side == 0 ? FirstBonk : SecondBonk;
            if (t >= bonk)
                Flung(who, x, y, t - bonk, side == 0 ? -1 : 1, 3.2);
            else
                Stands(who, t < Angry ? Facing.Down : side == 0 ? Facing.Down : Facing.Left, x, y, bonk - t < 14);
        }
        else if (t < Flees)
            Stands(who, t < FirstBonk ? Facing.Down : Facing.Right, x, y, t > FirstBonk);
        else if (t < _leaves)
            DeathMob.Runs(who, x - (t - Flees) * Run, y, false, t);
        else if (t >= _back && t < _stops)
            DeathMob.Runs(who, _out + (t - _back) * Run, y + 7, true, t);
        else if (t >= _stops && t < _hit)
            Stands(who, t < _stops + 6 ? Facing.Right : Facing.Left, _stopX, y + 7, t > _hit - Strike);
        else if (t >= _hit)
            Flung(who, _stopX, y + 7, t - _hit, 1, 5);
    }

    private void Stands(PersonId who, Facing facing, double x, double y, bool trembles) =>
        DeathMob.Turned(Game.Graphics.PersonPicture(who, facing, 0).Image, x - 8 + (trembles ? _time / 2 % 2 : 0), y - 24, 0, 8, 23);

    private void Flung(PersonId who, double x, double y, int time, int way, double speed)
    {
        double height = 3.6 * time - 0.05 * time * time;
        DeathMob.Turned(Game.Graphics.PersonPicture(who, Facing.Down, 1).Image, x - 8 + way * speed * _wide * time, y - 24 - height, way * 24 * time, 8, 12);
        if (time < 7)
            DeathMob.Turned(DeathMob.Star, x - 4, y - 28, 20 * time, 4.5, 4.5);
    }

    /// <summary>Herself.</summary>
    public void Draw()
    {
        if (_done || _time < 0)
            return;
        _pictures ??= new[] { Game.Graphics.SpriteChars(Wings, 16, Colors, true), Game.Graphics.SpriteChars(Wings + 2, 16, Colors, true) };
        DeathMob.Turned(_pictures[_time / (IsNoticed ? 2 : 4) % 2], _fairyX - 8, _fairyY - 8, _tilt, 8, 8);
    }
}
