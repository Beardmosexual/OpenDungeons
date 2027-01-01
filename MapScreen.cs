using Microsoft.Xna.Framework;
using System.Diagnostics;
using Triforge.Api;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>The dungeon map's screen: the chosen floor in the middle, all floors on one side (left, or right if the player swaps them), what is found on the other.</summary>
public sealed class MapScreen : ModHdScreen
{
    // In the boards' large pixels, of which at least 640 x 360 fit the window.
    private const int LeastHigh = 360, SideCells = 150;
    private const float PanStep = 90, BeatsPerSecond = 15;
    private const float Most = 4.2f;
    private const double Budget = 12, SlowDraw = .012;

    private readonly DungeonMap _map;
    private readonly MapPictures _pictures;
    private readonly bool _swapped;
    private readonly List<(Rectangle Area, int Floor)> _rows = new();
    private int _chosen;
    private float _floor, _zoom = 1, _zoomTo = 1, _x, _y, _xTo, _yTo;
    private double _age;
    private bool _released;
    private Point? _held;

    private uint[] _picture;
    private (int, int, MapScene.View, int) _drawn;
    private int _wide, _high;
    private float _unit = 1;
    private double _took;
    private ModImage[] _small;
    private int _smallSide, _smallVersion = -1;

    // The dungeon is shown as in a mirror: its map too.
    private readonly bool _mirrored = OpenInteriors.Zoom.IsMirrored;

    private readonly Action<UiPainter> _under;

    /// <param name="under">What this mod draws over the game: the engine leaves it out as soon as a screen is open.</param>
    public MapScreen(DungeonMap map, MapPictures pictures, bool swapped, Action<UiPainter> under)
    {
        (_map, _pictures, _swapped, _under) = (map, pictures, swapped, under);
        _floor = _chosen = Math.Max(0, map.Here);
        _small = new ModImage[map.Plan.Floors.Count];
    }

    public override bool KeepsSound => true;

    public override void OnClose()
    {
        _keptBoards.Drop();
        _keptScene.Drop();
    }

    private float SceneWidth => _wide / _unit;
    private float SceneHeight => _high / _unit;
    private bool IsNear => _zoomTo > 1;

    public override void Update(UiInput input)
    {
        double passed = Math.Min(.1, Age - _age);
        _age = Age;
        _map.Step(_chosen, Budget);

        // The game's X, as the player has it (the screen's own keys are others).
        bool held = Game.Controls.IsHeld(Buttons.X);
        if (input.Back || input.PageDown || input.Select || held && _released)
        {
            Close();
            return;
        }
        _released |= !held;

        // (Triforge makes a finger's way up or down into the wheel's, and two fingers' into the wheel's and the keys': where it tells of them, they are taken as they are.)
        var finger = Fingers.AreTold && !input.MouseDown ? input.PressedAt : null;
        if (finger != null)
            _fingerAt = Age;
        var two = Fingers.On(input);
        int wheel = Age - _fingerAt < AfterFinger ? 0 : input.Wheel;
        if (input.NextTab || wheel > 0)
            Zoom(1.6f);
        if (input.PrevTab || wheel < 0)
            Zoom(1 / 1.6f);
        if (IsNear && two == null)
        {
            _xTo += ((input.Left ? 1 : 0) - (input.Right ? 1 : 0)) * (_mirrored ? -PanStep : PanStep);
            _yTo += ((input.Up ? 1 : 0) - (input.Down ? 1 : 0)) * PanStep;
        }
        else if (two == null && (input.Up || input.Down))
            Choose(_chosen + (input.Down ? 1 : -1));
        if (input.Click)
            foreach (var (area, floor) in _rows)
                if (area.Contains(input.Mouse))
                    Choose(floor);
        if (two is { } both)
        {
            Pinch(both.By, both.From, both.To);
            if (both.Floor != 0)
                Choose(_chosen - both.Floor);
        }
        Drag(two != null ? null : input.MouseDown ? input.Mouse : finger);
        if (IsNear && _wide > 0)
        {
            var (x0, y0, x1, y1) = _map.Scene.Reach(_chosen, _zoomTo, SceneWidth, SceneHeight);
            (_xTo, _yTo) = (Math.Clamp(_xTo, x0, x1), Math.Clamp(_yTo, y0, y1));
        }
        else
            (_xTo, _yTo) = (0, 0);

        Move(passed);
    }

    // Everything a bit nearer to where it is going.
    private void Move(double passed)
    {
        float part = 1 - MathF.Exp((float)passed * -11);
        _floor = Toward(_floor, _chosen, part, .004f);
        _zoom = Toward(_zoom, _zoomTo, part, .004f);
        (_x, _y) = (Toward(_x, _xTo, part, .4f), Toward(_y, _yTo, part, .4f));
    }

    // In a benchmark (Trial.cs) it plays by itself: the floors one after the other, each looked at from near and moved about.
    private const int EachFloor = 150;
    private int _playedFor = -1;
    private long _playedAt;

    /// <summary>A frame of the game's more has passed.</summary>
    public void PlayStep()
    {
        int at = ++_playedFor % EachFloor;
        if (at == 0)
            Choose(_playedFor / EachFloor % _map.Plan.Floors.Count);
        else if (at is 40 or 50)
            Zoom(1.6f);
        else if (at is > 60 and < 100 && at % 10 == 0 && IsNear)
            (_xTo, _yTo) = (_xTo + PanStep, _yTo - PanStep / 2);
        else if (at is 110 or 120 or 130)
            Zoom(1 / 1.6f);
    }

    /// <summary>What a picture of the screen takes besides drawing it.</summary>
    public void PlayMove()
    {
        long now = Stopwatch.GetTimestamp();
        double passed = _playedAt == 0 ? 0 : Math.Min(.1, Stopwatch.GetElapsedTime(_playedAt, now).TotalSeconds);
        _playedAt = now;
        _map.Step(_chosen, Budget);
        Move(passed);
    }

    private static float Toward(float from, float to, float part, float least) => Math.Abs(to - from) <= least ? to : from + (to - from) * part;

    private void Choose(int floor)
    {
        floor = Math.Clamp(floor, 0, _map.Plan.Floors.Count - 1);
        if (floor == _chosen)
            return;
        _chosen = floor;
        (_zoomTo, _xTo, _yTo) = (1, 0, 0);
    }

    private void Zoom(float by)
    {
        float to = Math.Clamp(_zoomTo * by, 1, Most);
        if (to < 1.05f)
            to = 1;
        if (to == _zoomTo || _wide == 0)
            return;
        // Closer to Link where he is on this floor; from there on, to what is in the middle.
        if (_zoomTo == 1 && _chosen == _map.Here)
            (_xTo, _yTo) = _map.Scene.Toward(_chosen, _map.HereX, _map.HereY, to, SceneWidth, SceneHeight);
        else
            (_xTo, _yTo) = (_xTo * to / _zoomTo, _yTo * to / _zoomTo);
        _zoomTo = to;
    }

    private const double AfterFinger = 1.5;
    private double _fingerAt = -AfterFinger;
    private Rectangle _sceneAt;

    // Two fingers: nearer or away, with what is under them staying there.
    private void Pinch(float by, Vector2 from, Vector2 at)
    {
        if (_wide == 0 || by == 1 && from == at)
            return;
        // (From how it looks now, if it was still on its way.)
        float to = Math.Clamp(_zoom * by, 1, Most), turn = _mirrored ? -1 : 1;
        by = to / _zoom;
        float centerX = _sceneAt.X + _sceneAt.Width / 2f, centerY = _sceneAt.Y + _sceneAt.Height / 2f;
        (_xTo, _yTo) = (((at.X - centerX) * turn - (from.X - centerX) * turn * by) / _pixel + _x * by, (at.Y - centerY - (from.Y - centerY) * by) / _pixel + _y * by);
        _zoomTo = to;
        if (IsNear)
        {
            var (x0, y0, x1, y1) = _map.Scene.Reach(_chosen, _zoomTo, SceneWidth, SceneHeight);
            (_xTo, _yTo) = (Math.Clamp(_xTo, x0, x1), Math.Clamp(_yTo, y0, y1));
        }
        else
            (_xTo, _yTo) = (0, 0);
        (_zoom, _x, _y) = (_zoomTo, _xTo, _yTo);
    }

    private void Drag(Point? at)
    {
        if (at is not { } now || !IsNear)
        {
            _held = null;
            return;
        }
        if (_held is { } from && _unit > 0)
        {
            (_xTo, _yTo) = (_xTo + (now.X - from.X) / (_mirrored ? -_pixel : _pixel), _yTo + (now.Y - from.Y) / _pixel);
            (_x, _y) = (_xTo, _yTo);
        }
        _held = now;
    }

    // The window's pixels for one of the design's.
    private float _pixel = 1;

    private readonly Kept _keptBoards = new(), _keptScene = new();
    private uint[] _cells = Array.Empty<uint>();
    private Boards _boards;
    private (int, int, int, int) _boardsOf;
    private int _beat = -1;
    private int _cell;

    public override void Draw(UiPainter p)
    {
        // The engine lets the screen come up over the bare game, for its first picture not at all: with none of the dark, what is outside
        // the walls would flash up.
        if (p.Alpha < 1)
        {
            float seen = p.Alpha;
            p.Alpha = 1;
            _under(p);
            p.Alpha = seen;
        }
        var (k, wide, high) = CellsOf(p);
        _cell = k;
        var now = (wide, high, _chosen, _map.Version);
        int beat = (int)(Age * BeatsPerSecond);
        bool changed = false;
        if (_boardsOf != now)
        {
            if (_cells.Length != wide * high)
                _cells = new uint[wide * high];
            (_boardsOf, _boards, _beat) = (now, new Boards(wide, high, _cells), -1);
            DrawBoards(_boards);
            _boards.Finish();
        }
        // The light on the metal runs on; nothing else moves there.
        if (_beat != beat)
        {
            _beat = beat;
            _boards.Shine(beat / BeatsPerSecond);
            changed = true;
        }
        _keptBoards.Draw(p, wide, high, _cells, changed, new Rectangle(0, 0, wide * k, high * k));
        int side = SideCells * k;
        float u = _pixel = p.S / 1.5f;
        DrawScene(p, new Rectangle(side, 6 * k, p.Width - side * 2, p.Height - 12 * k), u);
        DrawHelp(p, (_swapped ? 0 : p.Width - side) + 20 * k, p.Height - 18 * k - 46 * u, u);
    }

    // (S is 2 where 1440 pixels are high.)
    private static (int Size, int Wide, int High) CellsOf(UiPainter p)
    {
        int k = Math.Max(1, (int)(p.S * 2 + .01f));
        return (k, (p.Width + k - 1) / k, (p.Height + k - 1) / k);
    }

    private static (int Size, int Wide, int High) s_window;
    /// <summary>Remembers how large the window is, before there is a map in it.</summary>
    public static void See(UiPainter p) => s_window = CellsOf(p);

    /// <summary>Draws a map nobody sees, beside the game (see <see cref="Boards.Rehearse"/>). <paramref name="room"/>: some room's picture.</summary>
    public static void Rehearse(uint[] room)
    {
        var (k, wide, high) = s_window is { Size: > 0 } known ? known : (2, 640, 360);
        Boards.Rehearse(wide, high);
        var shape = new MapShape(room, 0xf, new());
        var tile = new MapTile(shape, room, _ => true, true, true);
        var scene = new MapScene(1, 1, 2);
        foreach (var level in scene.Levels)
            (level.Tiles[0, 0], level.Box) = (tile, (0, 0, MapShape.Side, MapShape.Side));
        int w = Math.Max(64, (wide - SideCells * 2) * k), h = Math.Max(64, (high - 12) * k);
        const int Times = 4;
        for (int i = 0; i < Times; i++)
        {
            scene.Draw(new uint[w * h], w, h, k / 3f, new(0, 1, 0, 0));
            scene.Small(0, 40);
        }
    }

    /// <summary>The part of it that only the game's thread may do: its letters and the items' pictures.</summary>
    public static void RehearseLetters()
    {
        var b = new Boards(200, 20, new uint[200 * 20]);
        foreach (string text in Enum.GetNames<DungeonMap.Row>().Append("..."))
            b.Write(text, 0, 0, Boards.Pale);
        foreach (string text in new[] { "ALL", "-", "0/1", "1/1" })
            b.Write(text, 0, 0, Boards.White);
        foreach (var item in new[] { MenuPicture.Map, MenuPicture.Compass, MenuPicture.BigKey })
            b.Thing(Game.Items.MenuIcon(item), 0, 0);
    }

    private void DrawBoards(Boards b)
    {
        Rectangle left = new(5, 8, SideCells - 8, b.High - 14), right = left with { X = b.Wide - SideCells + 3 };
        b.Blank(.55f, _swapped ? right : left, Boards.Green, _swapped ? left : right, Boards.Gold);
        BoardOfFloors(b, _swapped ? right : left);
        BoardOfFound(b, _swapped ? left : right);
    }

    private void BoardOfFloors(Boards b, Rectangle r)
    {
        var words = _map.Plan.Name.Split(' ');
        var lines = new List<string>();
        foreach (string word in words)
            if (lines.Count > 0 && Boards.WideOf(lines[^1] + " " + word) <= r.Width - 18)
                lines[^1] += " " + word;
            else
                lines.Add(word);
        int top = r.Y + 12;
        if (lines.Count == 1)
            b.Name(lines[0], r.X + 9, r.Y, Boards.Title);
        else
            foreach (string line in lines)
            {
                b.Write(line, r.X + r.Width / 2, top, Boards.Yellow, .5f);
                top += 11;
            }
        top += 4;
        var floors = _map.Plan.Floors;
        int high = Math.Min(46, (r.Bottom - 9 - top) / floors.Count - 3), inner = high - 6;
        MakeSmall(Math.Max(8, inner));
        _rows.Clear();
        for (int f = 0; f < floors.Count; f++)
        {
            var row = new Rectangle(r.X + 9, top + f * (high + 3), r.Width - 18, high);
            bool on = f == _chosen, known = _map.Found[f, (int)DungeonMap.Row.Rooms].Got > 0;
            _rows.Add((new Rectangle(row.X * _cell, row.Y * _cell, row.Width * _cell, row.Height * _cell), f));
            b.Hollow(row, on ? .34f : 0);
            // (The chosen one stands out a little, toward the light.)
            int lift = on ? 1 : 0;
            if (_small[f] != null)
                b.Thing(_small[f], row.X + 3 - lift, row.Y + 3 - lift, on ? 1 : .8f, 1 + lift);
            int x = row.X + inner + 9 - lift, middle = row.Y + high / 2 - lift;
            var rooms = _map.Found[f, (int)DungeonMap.Row.Rooms];
            bool two = high >= 26;
            b.Write(floors[f].Name, x, middle - (two ? 11 : 4), on ? Boards.White : known ? Boards.Pale : Boards.Faint);
            if (two)
                b.Write(_map.Counted[f] ? $"{rooms.Got}/{rooms.All}" : "...", x, middle + 3, on ? Boards.Yellow : Boards.Faint);
            if (f == _map.Here)
                b.Thing(_pictures.Link, row.Right - 20, middle - 8);
            else if (f == _map.BossFloor && !_map.BossDone && _map.HasCompass)
                b.Thing(_pictures.Skull, row.Right - 18, middle - 6, on ? 1 : .8f);
        }
    }

    private void BoardOfFound(Boards b, Rectangle r)
    {
        var items = new[] { (MenuPicture.Map, _map.HasMap), (MenuPicture.Compass, _map.HasCompass), (MenuPicture.BigKey, _map.HasBigKey) };
        int left = r.X + 10, right = r.Right - 11, y = r.Y + 14;
        for (int i = 0; i < items.Length; i++)
        {
            var box = new Rectangle(r.X + r.Width / 2 - 45 + i * 32, y, 26, 26);
            b.Hollow(box);
            var icon = Game.Items.MenuIcon(items[i].Item1);
            b.Thing(icon, box.X + (26 - icon.Width) / 2, box.Y + (26 - icon.Height) / 2, items[i].Item2 ? 1 : .16f);
        }
        y += 36;
        int here = right - 48;
        b.Write(_map.Plan.Floors[_chosen].Name, here, y, Boards.Yellow, 1);
        b.Write("ALL", right, y, 0xffd8c870, 1);
        y += 12;
        foreach (var row in Enum.GetValues<DungeonMap.Row>())
        {
            if (row == DungeonMap.Row.Keys && _map.KeysBy == DungeonMap.KeyCount.Hidden || row == DungeonMap.Row.Boss && _map.Plan.Boss < 0)
                continue;
            b.Cut(left, y, r.Width - 21);
            var icon = row switch { DungeonMap.Row.Chests => _pictures.Chest, DungeonMap.Row.Keys => _pictures.Key, DungeonMap.Row.Doors => _pictures.Door, DungeonMap.Row.Boss => _pictures.Skull, _ => _pictures.Rooms };
            b.Thing(icon, left + 10 - icon.Width / 2, y + 17 - icon.Height / 2);
            b.Write(row.ToString(), left + 24, y + 6, Boards.Pale);
            bool counted = row != DungeonMap.Row.Rooms;
            void Count(Tally t, int x, bool known) => b.Write(!known ? "..." : t.All == 0 ? "-" : $"{t.Got}/{t.All}", x, y + 18, !known || t.All == 0 ? Boards.Faint : t.IsDone ? Boards.Done : Boards.White, 1);
            if (row == DungeonMap.Row.Keys && _map.KeysBy == DungeonMap.KeyCount.Held)
                b.Write("?", here, y + 18, Boards.Faint, 1);
            else
                Count(_map.Found[_chosen, (int)row], here, counted || _map.Counted[_chosen]);
            Count(_map.Total(row), right, counted || _map.AllCounted);
            y += 32;
        }
        b.Cut(left, y, r.Width - 21);
        var purse = new Rectangle(r.X + r.Width / 2 - 34, y + 9, 68, 22);
        b.Hollow(purse);
        Purse(b, purse.X + 34, purse.Y + 11);
    }

    private void Purse(Boards b, int middle, int y)
    {
        string rupees = Game.Link.Rupees.ToString();
        int wide = _pictures.Rupee.Width + 5 + Boards.WideOf(rupees), x = middle - wide / 2;
        b.Thing(_pictures.Rupee, x, y - _pictures.Rupee.Height / 2);
        b.Write(rupees, x + _pictures.Rupee.Width + 5, y - 4, Boards.White);
    }

    private void DrawScene(UiPainter p, Rectangle area, float u)
    {
        const int Highest = 1300;
        _sceneAt = area;
        var view = new MapScene.View(_floor, _zoom, _x, _y);
        bool moves = _floor != _chosen || _zoom != _zoomTo || _x != _xTo || _y != _yTo;
        int coarse = (area.Height + Highest - 1) / Highest;
        if (moves && _took * (_drawn.Item4 == coarse ? 1 : 4) > SlowDraw)
            coarse *= 2;
        int w = area.Width / coarse, h = area.Height / coarse;
        (_wide, _high, _unit) = (w, h, u / coarse);
        if (_picture == null || _picture.Length != w * h)
            _picture = new uint[w * h];
        else if (_drawn == (_map.Version, w, view, coarse))
        {
            _keptScene.Draw(p, w, h, _picture, false, new Rectangle(area.X, area.Y, w * coarse, h * coarse));
            return;
        }
        var clock = Stopwatch.StartNew();
        _map.Scene.Draw(_picture, w, h, _unit, view);
        TurnAround(_picture, w);
        _took = clock.Elapsed.TotalSeconds;
        _drawn = (_map.Version, w, view, coarse);
        _keptScene.Draw(p, w, h, _picture, true, new Rectangle(area.X, area.Y, w * coarse, h * coarse));
    }

    // Each floor by itself, small.
    private void MakeSmall(int side)
    {
        if (_smallVersion == _map.Version && _smallSide == side)
            return;
        (_smallVersion, _smallSide) = (_map.Version, side);
        for (int f = 0; f < _small.Length; f++)
        {
            _small[f] = null;
            if (_map.Scene.Levels[f].IsEmpty)
                continue;
            var picture = _map.Scene.Small(f, side);
            TurnAround(picture, side);
            _small[f] = new ModImage(side, side, picture);
        }
    }

    private void TurnAround(uint[] picture, int width)
    {
        if (_mirrored)
            for (int row = 0; row < picture.Length; row += width)
                Array.Reverse(picture, row, width);
    }

    // The keys as the player has them.
    private void DrawHelp(UiPainter p, float left, float y, float u)
    {
        if (p.Touching)
            return;
        const float Row = 46;
        float line = p.LineHeight(UiTextSize.Small);
        var parts = new (string[] Keys, string What)[]
        {
            (IsNear ? new[] { "Cross" } : new[] { "UpDown" }, IsNear ? "Move" : "Floor"), (new[] { "PrevTab", "NextTab" }, "Zoom"), (null, "Close"),
        };
        y -= Row * u * (parts.Length - 1);
        foreach (var (keys, what) in parts)
        {
            float x = left;
            if (keys == null)
                x += p.GameButton(Buttons.X, x, y + line / 2) + 4 * u;
            else
                foreach (string key in keys)
                    x += p.Glyph(key, x, y) + 4 * u;
            p.Text(what, Math.Max(x + 10 * u, left + 120 * u), y, UiTheme.Dim, UiTextSize.Small);
            y += Row * u;
        }
    }
}
