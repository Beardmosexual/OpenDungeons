using Microsoft.Xna.Framework;
using System.Diagnostics;
using Triforge.Api;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>The dungeon map's screen: the chosen floor in the middle, all floors on one side (left, or right if the player swaps them), what is found on the other.</summary>
public sealed class MapScreen : ModHdScreen
{
    // In the design's pixels: 1080 high.
    private const float SideWidth = 448, Margin = 40, ListTop = 126, ListHeight = 930, RowGap = 6, PanStep = 90;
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
    private uint[][] _small;
    private int _smallSide, _smallVersion = -1;

    // The dungeon is shown as in a mirror: its map too.
    private readonly bool _mirrored = OpenInteriors.Zoom.IsMirrored;

    public MapScreen(DungeonMap map, MapPictures pictures, bool swapped)
    {
        (_map, _pictures, _swapped) = (map, pictures, swapped);
        _floor = _chosen = Math.Max(0, map.Here);
        _small = new uint[map.Plan.Floors.Count][];
    }

    public override bool KeepsSound => true;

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

        if (input.NextTab || input.Wheel > 0)
            Zoom(1.6f);
        if (input.PrevTab || input.Wheel < 0)
            Zoom(1 / 1.6f);
        if (IsNear)
        {
            _xTo += ((input.Left ? 1 : 0) - (input.Right ? 1 : 0)) * (_mirrored ? -PanStep : PanStep);
            _yTo += ((input.Up ? 1 : 0) - (input.Down ? 1 : 0)) * PanStep;
        }
        else if (input.Up || input.Down)
            Choose(_chosen + (input.Down ? 1 : -1));
        if (input.Click)
            foreach (var (area, floor) in _rows)
                if (area.Contains(input.Mouse))
                    Choose(floor);
        Drag(input);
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
        const float Most = 4.2f;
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

    private void Drag(UiInput input)
    {
        if (!input.MouseDown || !IsNear)
        {
            _held = null;
            return;
        }
        if (_held is { } from && _unit > 0)
        {
            (_xTo, _yTo) = (_xTo + (input.Mouse.X - from.X) / (_mirrored ? -_pixel : _pixel), _yTo + (input.Mouse.Y - from.Y) / _pixel);
            (_x, _y) = (_xTo, _yTo);
        }
        _held = input.Mouse;
    }

    // The window's pixels for one of the design's.
    private float _pixel = 1;

    public override void Draw(UiPainter p)
    {
        float u = _pixel = p.S / 1.5f;
        int side = (int)(SideWidth * u);
        p.Fill(new Rectangle(0, 0, p.Width, p.Height), new Color(11, 11, 16));
        DrawScene(p, new Rectangle(side, 0, p.Width - side * 2, p.Height), u);
        Rectangle left = new(0, 0, side, p.Height), right = new(p.Width - side, 0, side, p.Height);
        DrawPanel(p, left, true, u);
        DrawPanel(p, right, false, u);
        DrawFloors(p, _swapped ? right : left, u);
        DrawFound(p, _swapped ? left : right, u);
    }

    // A side's ground, with a line toward the scene.
    private static void DrawPanel(UiPainter p, Rectangle area, bool isLeft, float u)
    {
        int line = (int)Math.Max(1, 3 * u);
        p.Fill(area, UiTheme.Bottom);
        p.Fill(new Rectangle(isLeft ? area.Right - line : area.X, 0, line, area.Height), UiTheme.PanelLine);
    }

    private void DrawScene(UiPainter p, Rectangle area, float u)
    {
        const int Highest = 1300;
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
            p.Pixels(w, h, _picture, new Rectangle(area.X, area.Y, w * coarse, h * coarse));
            return;
        }
        var clock = Stopwatch.StartNew();
        _map.Scene.Draw(_picture, w, h, _unit, view);
        TurnAround(_picture, w);
        _took = clock.Elapsed.TotalSeconds;
        _drawn = (_map.Version, w, view, coarse);
        p.Pixels(w, h, _picture, new Rectangle(area.X, area.Y, w * coarse, h * coarse));
    }

    // Text by its height in pixels, whatever the font's own.
    private static float Zoomed(UiPainter p, UiTextSize font, float height) => height * 1.2f / p.LineHeight(font);
    private static float Width(UiPainter p, string text, UiTextSize font, float height) => p.Measure(text, font).X * Zoomed(p, font, height);

    private const UiTextSize Title = UiTextSize.Large, Plain = UiTextSize.Normal;

    /// <param name="align">0: its left is at x, 1: its right, .5: its middle.</param>
    private static void Write(UiPainter p, string text, float x, float middle, Color color, UiTextSize font, float height, float align = 0, float most = float.MaxValue)
    {
        float wide = Width(p, text, font, height);
        if (wide > most)
            (height, wide) = (height * most / wide, most);
        p.Text(text, x - wide * align, middle - height * .6f, color, font, Zoomed(p, font, height));
    }

    private void DrawFloors(UiPainter p, Rectangle area, float u)
    {
        var floors = _map.Plan.Floors;
        float left = area.X + Margin * u, wide = area.Width - Margin * 2 * u;
        Write(p, _map.Plan.Name, left, 72 * u, UiTheme.Gold, Title, 46 * u, 0, wide);
        float room = area.Height / u - ListTop - 24, high = Math.Min(136, (Math.Min(room, ListHeight) - RowGap * floors.Count) / floors.Count);
        int inner = Math.Max(8, (int)((high - 14) * u));
        MakeSmall(inner);
        _rows.Clear();
        for (int f = 0; f < floors.Count; f++)
        {
            var row = new Rectangle((int)left, (int)((ListTop + f * (high + RowGap)) * u), (int)wide, (int)(high * u));
            bool on = f == _chosen, known = _map.Found[f, (int)DungeonMap.Row.Rooms].Got > 0;
            _rows.Add((row, f));
            p.Fill(row, on ? UiTheme.RowSel : new Color(42, 32, 21));
            if (on)
                p.Frame(row, UiTheme.RingColor, (int)Math.Max(1, 4 * u));
            int edge = (row.Height - inner) / 2, at = row.X + (int)(16 * u);
            p.Fill(new Rectangle(at, row.Y + edge, inner, inner), new Color(11, 11, 16));
            if (_small[f] != null)
                p.Pixels(inner, inner, _small[f], new Rectangle(at, row.Y + edge, inner, inner));
            float x = at + inner + 20 * u, middle = row.Center.Y;
            bool tall = high > 84;
            var rooms = _map.Found[f, (int)DungeonMap.Row.Rooms];
            string count = _map.Counted[f] ? $"{rooms.Got}/{rooms.All} rooms" : "...";
            Write(p, floors[f].Name, x, middle - (tall ? 17 : 13) * u, known ? UiTheme.Text : UiTheme.Dim, Title, (tall ? 38 : 28) * u);
            Write(p, count, x, middle + (tall ? 23 : 18) * u, UiTheme.Teal, Plain, 19 * u);
            var mark = f == _map.Here ? _pictures.Link : f == _map.BossFloor && !_map.BossDone && _map.HasCompass ? _pictures.Skull : null;
            if (mark != null)
                Picture(p, mark, row.Right - 38 * u, middle, 40 * u);
        }
    }

    private static void Picture(UiPainter p, ModImage image, float x, float y, float width)
    {
        float high = width * image.Height / image.Width;
        p.Image(image, 0, new Rectangle((int)(x - width / 2), (int)(y - high / 2), (int)width, (int)high));
    }

    // Each floor by itself, small.
    private void MakeSmall(int side)
    {
        if (_smallVersion == _map.Version && _smallSide == side)
            return;
        (_smallVersion, _smallSide) = (_map.Version, side);
        for (int f = 0; f < _small.Length; f++)
        {
            _small[f] = _map.Scene.Levels[f].IsEmpty ? null : _map.Scene.Small(f, side);
            if (_small[f] != null)
                TurnAround(_small[f], side);
        }
    }

    private void TurnAround(uint[] picture, int width)
    {
        if (_mirrored)
            for (int row = 0; row < picture.Length; row += width)
                Array.Reverse(picture, row, width);
    }

    private void DrawFound(UiPainter p, Rectangle area, float u)
    {
        float left = area.X + Margin * u, wide = area.Width - Margin * 2 * u, tile = (wide - 32 * u) / 3, top = 50 * u;
        var items = new[] { (MenuPicture.Map, "Map", _map.HasMap), (MenuPicture.Compass, "Compass", _map.HasCompass), (MenuPicture.BigKey, "Big key", _map.HasBigKey) };
        for (int i = 0; i < items.Length; i++)
        {
            var (picture, name, has) = items[i];
            var box = new Rectangle((int)(left + i * (tile + 16 * u)), (int)top, (int)tile, (int)(124 * u));
            p.Fill(box, new Color(42, 32, 21));
            float alpha = p.Alpha;
            if (!has)
                p.Alpha *= .25f;
            Picture(p, Game.Items.MenuIcon(picture), box.Center.X, box.Y + 46 * u, 56 * u);
            p.Alpha = alpha;
            Write(p, name, box.Center.X, box.Y + 98 * u, has ? UiTheme.Text : UiTheme.Faint, Plain, 19 * u, .5f, tile - 8 * u);
        }

        float here = area.Right - (Margin + 118) * u, all = area.Right - Margin * u, y = 226 * u;
        Write(p, _map.Plan.Floors[_chosen].Name, here, y, UiTheme.Gold, Title, 24 * u, 1);
        Write(p, "Overall", all, y, UiTheme.Teal, Plain, 21 * u, 1);
        y += 26 * u;
        foreach (var row in Enum.GetValues<DungeonMap.Row>())
        {
            if (row == DungeonMap.Row.Keys && _map.KeysBy == DungeonMap.KeyCount.Hidden || row == DungeonMap.Row.Boss && _map.Plan.Boss < 0)
                continue;
            p.Fill(new Rectangle((int)left, (int)y, (int)wide, (int)Math.Max(1, 2 * u)), UiTheme.SectionLine);
            float middle = y + 44 * u;
            DrawIcon(p, row, left + 24 * u, middle, u);
            Write(p, row.ToString(), left + 60 * u, middle, UiTheme.Text, Plain, 22 * u);
            bool counted = row != DungeonMap.Row.Rooms;
            if (row == DungeonMap.Row.Keys && _map.KeysBy == DungeonMap.KeyCount.Held)
                Write(p, "?", here, middle, UiTheme.Faint, Title, 34 * u, 1);
            else
                Count(p, _map.Found[_chosen, (int)row], here, middle, u, counted || _map.Counted[_chosen]);
            Count(p, _map.Total(row), all, middle, u, counted || _map.AllCounted);
            y += 88 * u;
        }

        DrawHelp(p, left, area.Height - 60 * u, u);
    }

    private static void Count(UiPainter p, Tally tally, float right, float middle, float u, bool known)
    {
        string text = !known ? "..." : tally.All == 0 ? "-" : $"{tally.Got}/{tally.All}";
        Write(p, text, right, middle, !known || tally.All == 0 ? UiTheme.Faint : tally.IsDone ? UiTheme.Ok : UiTheme.Text, Title, (tally.All < 10 ? 34 : 30) * u, 1, 104 * u);
    }

    private void DrawIcon(UiPainter p, DungeonMap.Row row, float x, float y, float u)
    {
        switch (row)
        {
            case DungeonMap.Row.Chests: Picture(p, _pictures.Chest, x, y, 44 * u); break;
            case DungeonMap.Row.Keys: Picture(p, _pictures.Key, x, y, 24 * u); break;
            case DungeonMap.Row.Doors: Picture(p, _pictures.Lock, x, y, 46 * u); break;
            case DungeonMap.Row.Boss: Picture(p, _pictures.Skull, x, y, 42 * u); break;
            default:
                foreach (var (left, top, w, h) in new[] { (-20, -18, 24, 18), (-20, 6, 16, 14), (4, 6, 16, 14) })
                    p.Frame(new Rectangle((int)(x + left * u), (int)(y + top * u), (int)(w * u), (int)(h * u)), UiTheme.Text, (int)Math.Max(1, 3 * u));
                break;
        }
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
