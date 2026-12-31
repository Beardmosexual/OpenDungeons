using System;
using Triforge.Api;

namespace Beardmo.EasterEggs;

/// <summary>
/// An easter egg: one death in five, Link lands in a pose from a well-known cartoon instead of the game's own.
/// Every mod of ours may hold this file. Whichever copy hears of a death first decides for all of them, so the chance
/// stays one in five however many of the mods are on. One in four of those, one death in twenty,
/// brings <see cref="DeathMob"/> along.
/// Only pictures and sounds change, nothing in how the game goes on.
/// </summary>
internal sealed class DeathPose
{
    // Shared by all copies: the death (its frame) that one of them has already decided.
    private const string Decided = "Beardmo.DeathPose";
    private const int Lying = 5, Falling = 12, GameOver = 0x12, Swooning = 4, Menu = 9;
    private const int LinkColors = 0xf0;

    private readonly int _oneIn, _mobOneIn;
    private bool _chosen, _hides, _decidedNow;
    private DeathMob _mob;
    private bool _mobComes;
    private ModImage _picture;
    private uint[] _colors;

    private DeathPose(int oneIn, int mobOneIn) => (_oneIn, _mobOneIn) = (oneIn, mobOneIn);

    /// <summary>Call once, from the mod's Load.</summary>
    public static void Add(int oneIn = 5, int mobOneIn = 4)
    {
        var pose = new DeathPose(oneIn, mobOneIn);
        Game.Events.Player.Died.Subscribe(e => pose.Died(e.Frame));
        Game.Events.Frame.Starting.Subscribe(_ => pose.Before());
        Game.Events.Frame.Ended.Subscribe(_ => pose.After());
        Game.Events.Game.StateLoaded.Subscribe(_ => pose.Stop());
        Game.Events.Game.Reset.Subscribe(_ => pose.Stop());
    }

    private void Died(long frame)
    {
        Stop();
        if (AppDomain.CurrentDomain.GetData(Decided) is long decided && decided == frame)
            return;
        AppDomain.CurrentDomain.SetData(Decided, frame);
        _decidedNow = true;
        uint roll = Roll(frame);
        _chosen = roll % (uint)_oneIn == 0;
        _mobComes = _chosen && DeathMob.IsPossible && roll / (uint)_oneIn % (uint)_mobOneIn == 0;
    }

    // From the game's state, not from the game's own dice: those stay untouched, and a recording shows the same again.
    private static uint Roll(long frame)
    {
        var m = Game.Memory;
        ulong n = (ulong)frame << 32 ^ (ulong)m.link_x_coord << 16 ^ m.link_y_coord;
        n = (n ^ n >> 30) * 0xbf58476d1ce4e5b9;
        n = (n ^ n >> 27) * 0x94d049bb133111eb;
        return (uint)((n ^ n >> 31) >> 32);
    }

    // The game picks Link's picture while the frame runs, so he is hidden just before he lies down.
    private void Before()
    {
        if (!_chosen)
            return;
        var m = Game.Memory;
        bool lands = m.submodule_index == Swooning && m.link_var30d == Falling && m.some_animation_timer == 0;
        Hide(IsLinkHimself && (IsLying || lands));
    }

    private void After()
    {
        if (_decidedNow)
        {
            AppDomain.CurrentDomain.SetData(Decided, null);
            _decidedNow = false;
        }
        if (!_chosen)
            return;
        if (Game.Memory.main_module_index != GameOver)
            Stop();
        else if (_hides && (_mobComes || Game.Memory.submodule_index != Menu))   // (the game shows no Link beside its menu)
            Draw();
    }

    private static bool IsLying => Game.Memory.main_module_index == GameOver && (Game.Memory.player_unk1 & 1) != 0
        && Game.Memory.some_animation_timer_steps == Lying;

    // Not with another character's pictures, nor as the bunny.
    private static bool IsLinkHimself => !Game.Graphics.Link.IsChanged && Game.Memory.link_is_bunny == 0;

    // (Hidden already: another mod draws him, and goes on doing so.)
    private void Hide(bool hide)
    {
        if (hide == _hides || hide && Game.Link.IsHidden)
            return;
        Game.Link.IsHidden = _hides = hide;
    }

    private void Stop()
    {
        Hide(false);
        _chosen = _mobComes = false;
        _mob = null;
    }

    private void Draw()
    {
        var link = Game.Link;
        if (_mobComes)
        {
            var picture = Picture();
            _mob ??= new DeathMob(link.X + OffsetX + Width / 2 - Game.Memory.BG2HOFS_copy2, link.Y + OffsetY + picture.Height - Game.Memory.BG2VOFS_copy2);
            _mob.Draw(picture);
            return;
        }
        Game.Graphics.DrawWorld(Picture(), 0, link.X + OffsetX, link.Y - link.Z + OffsetY,
            Game.Memory.link_is_on_lower_level != 0 ? 1 : 2);
    }

    // In the colors Link wears: his tunic's, whichever it is.
    private ModImage Picture()
    {
        var colors = new uint[16];
        for (int i = 1; i < colors.Length; i++)
            colors[i] = Game.Graphics.ScreenColors[LinkColors + i] | 0xff000000;
        if (_picture != null && colors.AsSpan().SequenceEqual(_colors))
            return _picture;
        byte[] sheet = Game.Graphics.Link.Original.Sheet;
        var pixels = new uint[Width * Rows.Length];
        for (int y = 0; y < Rows.Length; y++)
            for (int x = 0; x < Width; x++)
                if (Rows[y][x] != '.')
                    pixels[y * Width + x] = colors[Rows[y][x] == '-' ? Theirs(sheet, x, y) : Convert.ToInt32(Rows[y][x].ToString(), 16)];
        _colors = colors;
        return _picture = new ModImage(Width, Rows.Length, pixels);
    }

    // The game's lying Link in the sheet of his pictures (tiles of 8 x 8, 16 in a row, 32 bytes each). Only his head is taken
    // from there; it lies 8 dots further right in this drawing.
    private static int Theirs(byte[] sheet, int x, int y)
    {
        x += 104 - 8;
        y += 144 - 4;
        int row = (y / 8 * 16 + x / 8) * 32 + y % 8 * 2, bit = 7 - x % 8;
        return sheet[row] >> bit & 1 | (sheet[row + 1] >> bit & 1) << 1 | (sheet[row + 16] >> bit & 1) << 2 | (sheet[row + 17] >> bit & 1) << 3;
    }

    private const int OffsetX = -8, OffsetY = 4;
    private static int Width => Rows[0].Length;

    // The drawing, made from the game's own lying Link: each sign is one of the colors of Link's palette, a dot is
    // empty. A dash is the game's own dot, read from the player's own game: none of the game's art is in this file.
    private static readonly string[] Rows =
    {
        "................................",
        "............5555................",
        "...........5eeee5...............",
        "..........5eeeeee5..............",
        "..........5eee5eee55............",
        ".......5295eee5a5ee5.-----......",
        "......5295eee5aa5595--------....",
        "......5295ddd5aaa9955--------...",
        ".555555295dddd5aaa955---------..",
        "5777544295d5dd5aaa95----------..",
        "576754429a5a55aaaa95-----------.",
        "5777533299aaaaaaa995-----------.",
        ".55555552999aaaa9995-----------.",
        "...57777552999999955------------",
        "..577677755299999555------------",
        "..5776777555555555555----------.",
        "..57777755ddeeeeeee5-----------.",
        "...555555ddddeeeeeeee---------..",
        ".....5555555d5555555--------....",
        ".........55555555555----........",
    };
}
