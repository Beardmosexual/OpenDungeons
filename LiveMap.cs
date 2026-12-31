using System.Diagnostics;
using Microsoft.Xna.Framework;
using Triforge.Api;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// The map of the dungeon Link is in, live, for a place beside the game: it goes on while he is played, and is used with one finger.
/// The floors are painted beside the game, so that a slow one never holds it up.
/// </summary>
public sealed class LiveMap
{
    // In the boards' large pixels, of which at least 380 x 195 fit the place.
    private const int LeastWide = 380, LeastHigh = 195, FloorCells = 112, FoundCells = 50, Edge = 4;
    private const float Most = 4.2f, Closer = 1.6f, SwipeCells = 18, PinchCells = 8;

    private readonly MapButton _button;
    private DungeonMap _map;
    private int _state, _dungeon = -1;
    private bool _isAhead;

    private int _chosen, _here = -1, _room = -1, _goesTo = -1;
    private float _floor, _zoom = 1, _zoomTo = 1, _x, _y, _xTo, _yTo;
    private bool _follows = true;
    private long _moved;

    public LiveMap(MapButton button) => _button = button;

    /// <summary>Nobody draws it again before its time: what was touched is there at once then, instead of gliding there in a few steps.</summary>
    public bool Jumps { get; set; }
    private bool _jumped;

    /// <summary>It is still on its way to what was chosen: worth drawing again at once.</summary>
    public bool Moves { get; private set; }

    /// <summary>Brings it up to date; false: he is in no dungeon of the game's, or the player has the HD map off.</summary>
    public bool Refresh()
    {
        if (!_button.IsInDungeon)
        {
            (_map, _dungeon, _front) = (null, -1, null);
            return false;
        }
        // (On stairs and in doors what the game knows is half of the old room, half of the new one: as it was, until he stands.)
        if (!_button.IsStill)
        {
            // (But the floor he is on his way to shows as soon as the game has it, not when he has arrived.)
            if (_map != null && _button.RoomNow is var next && next != _goesTo && _map.Plan.FloorOf(_map.Plan.Shown(next)) is var floor and >= 0)
            {
                _goesTo = next;
                if (floor != _here || _isAhead)
                    (_chosen, _follows, _isAhead, _xTo, _yTo) = (floor, true, floor != _here, 0, 0);
            }
            return _map != null;
        }
        (_goesTo, _isAhead) = (-1, false);
        int state = _button.State();
        if (_map == null || state != _state)
        {
            if (_button.Now() is not { } map)
                return _map != null;
            (_map, _state) = (map, state);
            if (map.Plan.Dungeon != _dungeon)
            {
                (_dungeon, _here, _front) = (map.Plan.Dungeon, -1, null);
                (_zoom, _zoomTo, _x, _y, _xTo, _yTo) = (1, 1, 0, 0, 0, 0);
            }
            if (map.Here >= 0 && map.Here != _here)
            {
                bool first = _here < 0;
                _here = _chosen = map.Here;
                if (first)
                    _floor = _chosen;
            }
            _chosen = Math.Clamp(_chosen, 0, map.Plan.Floors.Count - 1);
        }
        var (room, x, y, _) = _button.Link();
        if (room != _room)
            (_room, _follows) = (room, true);
        if (!IsPainting)
        {
            // (Not for less than the picture shows of it: it would be painted anew for nothing.)
            int least = _wide <= 0 ? 1 : Math.Max(1, (int)(1 / (_map.Scene.Size(_chosen, _zoomTo, _wide, _high) * _pixel)));
            _map.MoveLink(room, x / least * least, y / least * least);
            // (The rooms are got ready as he plays; under an open screen nothing else does it.)
            _map.Step(_chosen, _button.IsPaused ? 8 : 0);
        }
        return true;
    }

    // ---------------------------------------------------------------- the finger

    private readonly List<(Rectangle Area, Action Do)> _touch = new();

    /// <summary>What can be touched, as it was drawn last, where only touches are told and no finger is followed: the boards' buttons,
    /// then the map itself, whose place touched goes to the middle.</summary>
    public IEnumerable<(Rectangle Area, Action Do)> Boxes => _zoomTo > 1 ? _touch.Concat(Places()) : _touch;

    private IEnumerable<(Rectangle, Action)> Places()
    {
        const int Across = 9, Down = 5;
        for (int row = 0; row < Down; row++)
            for (int column = 0; column < Across; column++)
            {
                int x0 = _area.X + _area.Width * column / Across, x1 = _area.X + _area.Width * (column + 1) / Across;
                int y0 = _area.Y + _area.Height * row / Down, y1 = _area.Y + _area.Height * (row + 1) / Down;
                float byX = (_area.X + _area.Width / 2f - (x0 + x1) / 2f) / (Zoom.IsMirrored ? -_pixel : _pixel), byY = (_area.Y + _area.Height / 2f - (y0 + y1) / 2f) / _pixel;
                if (column != Across / 2 || row != Down / 2)
                    yield return (new Rectangle(x0, y0, x1 - x0, y1 - y0), () => Look(byX, byY));
            }
    }

    private bool _looked;

    private void Look(float byX, float byY)
    {
        (_follows, _looked, _xTo, _yTo) = (false, true, _x + byX, _y + byY);
        Hold();
    }

    private Rectangle _area;
    private bool _down, _dragged, _onMap;
    private float _fromX, _fromY, _lastX, _lastY;

    /// <summary>Where the finger is, in the pixels it was drawn in; to be told as long as it is down, and once as it is lifted.</summary>
    public void Touch(float x, float y, bool down)
    {
        if (_map == null)
        {
            _down = false;
            return;
        }
        if (_apart > 0)
        {
            // (One of two fingers is left: it goes on from where it is.)
            (_apart, _lastX, _lastY) = (0, x, y);
            if (_zoomTo <= 1)
                _follows = true;
        }
        if (down && !_down)
            (_down, _dragged, _onMap, _fromX, _fromY, _lastX, _lastY) = (true, false, _area.Contains(new Point((int)x, (int)y)), x, y, x, y);
        else if (_down && (down || x != _lastX || y != _lastY))
        {
            _dragged |= Math.Max(Math.Abs(x - _fromX), Math.Abs(y - _fromY)) > 6 * _cell;
            if (_dragged && _onMap && _zoomTo > 1)
            {
                _follows = false;
                (_xTo, _yTo) = (_xTo + (x - _lastX) / (Zoom.IsMirrored ? -_pixel : _pixel), _yTo + (y - _lastY) / _pixel);
                Hold();
                (_x, _y) = (_xTo, _yTo);
            }
            if (_dragged)
                (_lastX, _lastY) = (x, y);
        }
        if (down || !_down)
            return;
        _down = false;
        if (_dragged)
            return;
        var at = new Point((int)_fromX, (int)_fromY);
        if (_onMap)
            _follows = true;
        else
            foreach (var (area, act) in _touch)
                if (area.Contains(at))
                {
                    act();
                    return;
                }
    }

    // How far apart two fingers are, 0 for none, and the middle between them; both as they came down, and what they turned out to do.
    private float _apart, _middleX, _middleY, _apartAtFirst, _middleAtFirst;
    private enum Pair { Unsure, Pinches, Swiped }
    private Pair _pair;

    /// <summary>Two fingers are on it: apart or together it goes nearer or away, and what is under them stays there; both up or
    /// down, it goes a floor up or down. To be told as long as both are down, then <see cref="Touch"/>.</summary>
    public void Pinch(float x, float y, float x2, float y2)
    {
        if (_map == null || _wide <= 0)
            return;
        float apart = Math.Max(1, MathF.Sqrt((x2 - x) * (x2 - x) + (y2 - y) * (y2 - y))), middleX = (x + x2) / 2, middleY = (y + y2) / 2;
        if (_apart <= 0)
            (_pair, _apartAtFirst, _middleAtFirst) = (Pair.Unsure, apart, middleY);
        else if (_pair == Pair.Unsure)
        {
            float parted = Math.Abs(apart - _apartAtFirst), went = middleY - _middleAtFirst;
            if (Math.Abs(went) > SwipeCells * _cell && Math.Abs(went) > parted * 1.5f)
            {
                _pair = Pair.Swiped;
                ChooseNext(went < 0 ? -1 : 1);
            }
            else if (parted > PinchCells * _cell)
                // (From here on: it doesn't jump.)
                (_pair, _apart, _middleX, _middleY) = (Pair.Pinches, apart, middleX, middleY);
        }
        if (_apart > 0 && _pair == Pair.Pinches)
        {
            float to = Math.Clamp(_zoomTo * apart / _apart, 1, Most), by = to / _zoomTo, turn = Zoom.IsMirrored ? -1 : 1;
            float On(float at, float middle) => (at - middle) / _pixel;
            float centerX = _area.X + _area.Width / 2f, centerY = _area.Y + _area.Height / 2f;
            (_xTo, _yTo) = (On(middleX, centerX) * turn - (On(_middleX, centerX) * turn - _xTo) * by, On(middleY, centerY) - (On(_middleY, centerY) - _yTo) * by);
            (_zoomTo, _follows) = (to, false);
            Hold();
            (_zoom, _x, _y) = (_zoomTo, _xTo, _yTo);
        }
        else if (_apart <= 0)
            // (From how it looks now, if it was still on its way.)
            (_zoomTo, _xTo, _yTo) = (_zoom, _x, _y);
        (_apart, _middleX, _middleY, _down, _dragged, _onMap) = (apart, middleX, middleY, true, true, true);
    }

    /// <summary>This much nearer (less than 1: away), what was at one place going to the other. Triforge reads the fingers itself.</summary>
    public void Near(float by, float fromX, float fromY, float toX, float toY)
    {
        if (_map == null || _wide <= 0)
            return;
        float to = Math.Clamp(_zoom * by, 1, Most), turn = Zoom.IsMirrored ? -1 : 1;
        by = to / _zoom;
        float centerX = _area.X + _area.Width / 2f, centerY = _area.Y + _area.Height / 2f;
        (_xTo, _yTo) = (((toX - centerX) * turn - (fromX - centerX) * turn * by) / _pixel + _x * by, (toY - centerY - (fromY - centerY) * by) / _pixel + _y * by);
        (_zoomTo, _follows) = (to, false);
        Hold();
        (_zoom, _x, _y) = (_zoomTo, _xTo, _yTo);
        (_down, _dragged, _onMap) = (true, true, true);
    }

    /// <summary>A floor up (1) or down (-1), by two fingers: letting them go is no touch.</summary>
    public void Turn(int floors)
    {
        ChooseNext(-floors);
        (_down, _dragged, _onMap) = (true, true, true);
    }

    public void Choose(int floor)
    {
        if (_map == null)
            return;
        floor = Math.Clamp(floor, 0, _map.Plan.Floors.Count - 1);
        if (floor != _chosen)
            (_chosen, _xTo, _yTo) = (floor, 0, 0);
        _follows = true;
    }

    public void ChooseNext(int way) => Choose(_chosen + way);

    public void Nearer(bool nearer)
    {
        float to = Math.Clamp(_zoomTo * (nearer ? Closer : 1 / Closer), 1, Most);
        if (to < 1.05f)
            to = 1;
        (_xTo, _yTo) = (_xTo * to / _zoomTo, _yTo * to / _zoomTo);
        _zoomTo = to;
    }

    // The chosen floor stays in the picture.
    private void Hold()
    {
        if (_zoomTo <= 1 || _wide <= 0)
        {
            (_xTo, _yTo) = (0, 0);
            return;
        }
        var (x0, y0, x1, y1) = _map.Scene.Reach(_chosen, _zoomTo, _wide, _high);
        (_xTo, _yTo) = (Math.Clamp(_xTo, x0, x1), Math.Clamp(_yTo, y0, y1));
    }

    private void Move()
    {
        long now = Stopwatch.GetTimestamp();
        double passed = _moved == 0 ? 0 : Math.Min(.1, Stopwatch.GetElapsedTime(_moved, now).TotalSeconds);
        _moved = now;
        if (_follows && _zoomTo > 1 && _wide > 0)
        {
            // (Link on his own floor, the middle of any other.)
            var box = _map.Scene.Levels[_chosen].Box;
            var (x, y) = _chosen == _map.Here ? (_map.HereX, _map.HereY) : ((box.X0 + box.X1) / 2, (box.Y0 + box.Y1) / 2);
            (_xTo, _yTo) = _map.Scene.Toward(_chosen, x, y, _zoomTo, _wide, _high);
        }
        Hold();
        float part = 1 - MathF.Exp((float)passed * -9);
        float To(float from, float to, float least) => Math.Abs(to - from) <= least ? to : from + (to - from) * part;
        // (Link walked after is no jump: only another floor, another zoom or a place touched.)
        _jumped = Jumps && (_floor != _chosen || _zoom != _zoomTo || _looked);
        _looked = false;
        if (_jumped)
            (_floor, _zoom, _x, _y) = (_chosen, _zoomTo, _xTo, _yTo);
        _floor = To(_floor, _chosen, .004f);
        _zoom = To(_zoom, _zoomTo, .004f);
        (_x, _y) = (To(_x, _xTo, .4f), To(_y, _yTo, .4f));
        Moves = _floor != _chosen || _zoom != _zoomTo || _x != _xTo || _y != _yTo;
    }

    // ---------------------------------------------------------------- the picture

    private int _cell = 1;
    private float _pixel = 1, _wide, _high;   // (the window's pixels for one of the design's; the map's place in the design's)

    /// <summary>Draws it there; false: nothing to draw (<see cref="Refresh"/>), or no room for it.</summary>
    public bool Draw(UiPainter p, Rectangle place)
    {
        const int Least = 120;
        if (place.Width < Least || place.Height < Least || !Refresh())
            return false;
        int k = _cell = Math.Max(1, Math.Min(place.Width / LeastWide, place.Height / LeastHigh));
        int wide = (place.Width + k - 1) / k, high = (place.Height + k - 1) / k;
        DrawBoards(place, k, wide, high);
        _boards.Draw(p, wide, high, k, _cells, _cells, new Rectangle(place.X, place.Y, wide * k, high * k));
        int left = FloorCells + Edge * 2;
        _area = new Rectangle(place.X + left * k, place.Y + Edge * k, place.Width - (left + Edge) * k, place.Height - (FoundCells + Edge * 3) * k);
        if (_area.Width < 16 || _area.Height < 16)
            return true;
        _pixel = k / 3f;
        (_wide, _high) = (_area.Width / _pixel, _area.Height / _pixel);
        Move();
        Paint();
        if (_front != null)
            _picture.Draw(p, _frontWide, _front.Length / _frontWide, 1, _front, _frontOf, _area);
        return true;
    }

    // (Drawn anew for every picture, they are sent to the graphics card only when there is something new on them.)
    private readonly KeptPicture _boards = new(), _picture = new();
    private object _frontOf = new();

    private uint[] _front, _back;
    private int _frontWide, _backWide;
    private Task _painting;
    private (DungeonMap, int, int, int, MapScene.View, int, int) _painted;
    private bool IsPainting => _painting is { IsCompleted: false };

    private void Paint()
    {
        const int Highest = 900;
        if (IsPainting && !_jumped)
            return;
        try { _painting?.Wait(); } catch (AggregateException) { }
        if (_painting != null)
        {
            if (_painting.IsCompletedSuccessfully)
                (_front, _back, _frontWide, _backWide, _frontOf) = (_back, _front, _backWide, _frontWide, new());
            _painting = null;
        }
        int coarse = (_area.Height + Highest - 1) / Highest, w = _area.Width / coarse, h = _area.Height / coarse;
        var view = new MapScene.View(_floor, _zoom, _x, _y);
        var now = (_map, _map.Version, _map.HereX, _map.HereY, view, w, h);
        if (_front != null && now == _painted && (_smallSide == 0 || _smallMade?.Of == (_map, _map.Version, _smallSide)))
            return;
        _painted = now;
        if (_back == null || _back.Length != w * h)
            _back = new uint[w * h];
        _backWide = w;
        var (scene, into, unit, mirrored) = (_map.Scene, _back, _pixel / coarse, Zoom.IsMirrored);
        int side = _smallSide;
        var smallOf = (_map, _map.Version, side);
        bool small = side > 0 && _front != null && _smallMade?.Of != smallOf;
        void Do()
        {
            if (small)
                _smallMade = new Smalls(smallOf, SmallOnes(scene, side, mirrored));
            scene.Draw(into, w, h, unit, view);
            if (mirrored)
                for (int row = 0; row < into.Length; row += w)
                    Array.Reverse(into, row, w);
        }
        if (_front != null && !_jumped)
        {
            _painting = Task.Run(Do);
            return;
        }
        // (The first one is waited for: there is nothing else to show. So is what was just touched.)
        Do();
        (_front, _back, _frontWide, _backWide, _frontOf) = (_back, null, w, 0, new());
    }

    // ---------------------------------------------------------------- the boards round it

    private uint[] _cells = Array.Empty<uint>(), _bare;
    private (DungeonMap, int, int, Rectangle, int, Smalls) _boardsOf;
    private long _boardsAt;
    private (int, int) _bareOf;
    private ModImage[] _small;
    private int _smallSide;
    private sealed record Smalls((DungeonMap Map, int Version, int Side) Of, uint[][] Pictures);
    private volatile Smalls _smallMade;

    private static uint[][] SmallOnes(MapScene scene, int side, bool mirrored)
    {
        var all = new uint[scene.Levels.Count][];
        for (int f = 0; f < all.Length; f++)
        {
            if (scene.Levels[f].IsEmpty)
                continue;
            all[f] = scene.Small(f, side);
            if (mirrored)
                for (int row = 0; row < all[f].Length; row += side)
                    Array.Reverse(all[f], row, side);
        }
        return all;
    }

    private void DrawBoards(Rectangle place, int k, int wide, int high)
    {
        var now = (_map, _map.Version, _chosen, place, _zoomTo > 1 ? _zoomTo >= Most ? 2 : 1 : 0, _smallMade);
        // (While its rooms come in one after the other, not for each of them.)
        const int Between = 400;
        long at = Environment.TickCount64;
        if (_boardsOf == now || _boardsOf == (now with { Item2 = _boardsOf.Item2, Item6 = _boardsOf.Item6 }) && at - _boardsAt < Between)
            return;
        (_boardsOf, _boardsAt) = (now, at);
        Rectangle left = new(Edge, Edge, FloorCells, high - Edge * 2), under = new(FloorCells + Edge * 2, high - FoundCells - Edge, wide - FloorCells - Edge * 3, FoundCells);
        if (_bareOf != (wide, high))
        {
            _bareOf = (wide, high);
            _cells = new uint[wide * high];
            var bare = new Boards(wide, high, _cells);
            bare.Ground(new Rectangle(0, 0, wide, high), .55f);
            bare.Board(left, Boards.Green);
            bare.Board(under, Boards.Gold);
            _bare = (uint[])_cells.Clone();
        }
        // (A new array: what was drawn before may still be on its way to the screen.)
        _cells = (uint[])_bare.Clone();
        var b = new Boards(wide, high, _cells);
        _touch.Clear();
        Floors(b, left, place, k);
        Found(b, under);
    }

    private void Floors(Boards b, Rectangle r, Rectangle place, int k)
    {
        Rectangle Of(Rectangle c) => new(place.X + c.X * k, place.Y + c.Y * k, c.Width * k, c.Height * k);
        var pictures = _button.Pictures;
        int top = r.Y + 11;
        string line = "";
        void End()
        {
            b.Write(line, r.X + r.Width / 2, top, Boards.Yellow, .5f);
            top += 11;
        }
        foreach (string word in _map.Plan.Name.Split(' '))
            if (line == "" || Boards.WideOf(line + " " + word) <= r.Width - 18)
                line = line == "" ? word : line + " " + word;
            else
            {
                End();
                line = word;
            }
        End();
        top += 2;

        const int Button = 28, Gap = 3;
        int foot = r.Bottom - 9 - Button;
        foreach (bool nearer in new[] { false, true })
        {
            var box = new Rectangle(r.X + 9 + (nearer ? (r.Width - 18 + Gap) / 2 : 0), foot, (r.Width - 18 - Gap) / 2, Button);
            bool can = nearer ? _zoomTo < Most : _zoomTo > 1;
            b.Hollow(box, can ? .2f : 0);
            uint color = can ? Boards.White : Boards.Faint;
            b.Fill(new Rectangle(box.X + box.Width / 2 - 5, box.Y + Button / 2 - 1, 10, 2), color);
            if (nearer)
                b.Fill(new Rectangle(box.X + box.Width / 2 - 1, box.Y + Button / 2 - 5, 2, 10), color);
            _touch.Add((Of(box), () => Nearer(nearer)));
        }

        var floors = _map.Plan.Floors;
        int high = Math.Min(40, (foot - Gap - top) / floors.Count - Gap), inner = Math.Max(8, high - 6);
        // (They are made with the next picture of the map, beside the game: until then the ones of before.)
        _smallSide = inner;
        if (_boardsOf.Item6 is { } made && made.Of.Side == inner && made.Of.Map.Plan == _map.Plan)
            _small = made.Pictures.Select(q => q == null ? null : new ModImage(inner, inner, q)).ToArray();
        else
            _small = new ModImage[floors.Count];
        for (int f = 0; f < floors.Count; f++)
        {
            int floor = f;
            var row = new Rectangle(r.X + 9, top + f * (high + Gap), r.Width - 18, high);
            bool on = f == _chosen, two = high >= 26;
            var rooms = _map.Found[f, (int)DungeonMap.Row.Rooms];
            _touch.Add((Of(row), () => Choose(floor)));
            b.Hollow(row, on ? .34f : 0);
            if (_small[f] != null)
                b.Thing(_small[f], row.X + 3, row.Y + 3, on ? 1 : .8f);
            int x = row.X + inner + 8, middle = row.Y + high / 2;
            b.Write(floors[f].Name, x, middle - (two ? 11 : 4), on ? Boards.White : rooms.Got > 0 ? Boards.Pale : Boards.Faint);
            if (two)
                b.Write(_map.Counted[f] ? $"{rooms.Got}/{rooms.All}" : "...", x, middle + 3, on ? Boards.Yellow : Boards.Faint);
            int mark = two ? row.Y + 2 : middle - 8;
            if (f == _map.Here)
                b.Thing(pictures.Link, row.Right - 19, mark);
            else if (f == _map.BossFloor && !_map.BossDone && _map.HasCompass)
                b.Thing(pictures.Skull, row.Right - 18, mark + 2, on ? 1 : .8f);
        }
    }

    // What is found in the whole dungeon, in two lines.
    private void Found(Boards b, Rectangle r)
    {
        const int Box = 24, Lines = 2;
        var pictures = _button.Pictures;
        var items = new[] { (MenuPicture.Map, _map.HasMap), (MenuPicture.Compass, _map.HasCompass), (MenuPicture.BigKey, _map.HasBigKey) };
        int x = r.X + 10;
        foreach (var (item, has) in items)
        {
            var box = new Rectangle(x, r.Y + (r.Height - Box) / 2, Box, Box);
            b.Hollow(box);
            var icon = Game.Items.MenuIcon(item);
            b.Thing(icon, box.X + (Box - icon.Width) / 2, box.Y + (Box - icon.Height) / 2, has ? 1 : .16f);
            x += Box + 2;
        }
        x += 2;
        var rows = Enum.GetValues<DungeonMap.Row>().Where(w => !(w == DungeonMap.Row.Keys && _map.KeysBy == DungeonMap.KeyCount.Hidden || w == DungeonMap.Row.Boss && _map.Plan.Boss < 0)).ToArray();
        int columns = (rows.Length + Lines - 1) / Lines;
        string Say(DungeonMap.Row row) => row == DungeonMap.Row.Rooms && !_map.AllCounted ? "..." : _map.Total(row) is var n && n.All == 0 ? "-" : $"{n.Got}/{n.All}";
        // Each column as wide as what it says, and the room left over shared between them.
        var wide = Enumerable.Range(0, columns).Select(c => 17 + rows.Where((_, i) => i % columns == c).Max(w => Boards.WideOf(Say(w)))).ToArray();
        int spare = Math.Clamp((r.Right - 8 - x - wide.Sum()) / columns, 2, 24);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            int left = x + wide.Take(i % columns).Sum(w => w + spare), middle = r.Y + 16 + i / columns * 18;
            var icon = row switch { DungeonMap.Row.Chests => pictures.Chest, DungeonMap.Row.Keys => pictures.Key, DungeonMap.Row.Doors => pictures.Door, DungeonMap.Row.Boss => pictures.Skull, _ => pictures.Rooms };
            b.Thing(icon, left + 8 - icon.Width / 2, middle - icon.Height / 2);
            bool known = row != DungeonMap.Row.Rooms || _map.AllCounted;
            var t = _map.Total(row);
            b.Write(Say(row), left + 17, middle - 4, !known || t.All == 0 ? Boards.Faint : t.IsDone ? Boards.Done : Boards.White);
        }
    }
}

/// <summary>What the other mods and Triforge itself may use of this mod, by these names (see <c>Game.Mods.TryCall</c>). They stay as they are.</summary>
public sealed class ForOthers
{
    private readonly LiveMap _map;
    public ForOthers(LiveMap map) => _map = map;

    /// <summary>Link is in a dungeon this mod has a map of, and the player has it on.</summary>
    public bool HasDungeonMap() => _map.Refresh();

    /// <summary>Draws the live map in that part of the picture being drawn. False: there is none to draw, or no room.</summary>
    public bool DrawDungeonMap(UiPainter p, Rectangle place) => _map.Draw(p, place);

    /// <summary>The finger on it, in the pixels it was drawn in: each time it is looked at while it is down, and once as it is lifted.</summary>
    public void TouchDungeonMap(float x, float y, bool down) => _map.Touch(x, y, down);

    /// <summary>Two fingers on it, in the same pixels: each time it is looked at while both are down, in place of <see cref="TouchDungeonMap"/>.</summary>
    public void ZoomDungeonMap(float by, float fromX, float fromY, float toX, float toY) => _map.Near(by, fromX, fromY, toX, toY);
    public void TurnDungeonMap(int floors) => _map.Turn(floors);
    public void PinchDungeonMap(float x, float y, float x2, float y2) => _map.Pinch(x, y, x2, y2);

    /// <summary>It still glides to what was touched: draw it again with the next picture.</summary>
    public bool DungeonMapMoves() => _map.Moves;
}

/// <summary>The live map as a page of its own: on a second screen beside the game, or over the game from the options.</summary>
public sealed class LiveMapPage : ModHdScreen
{
    private readonly LiveMap _map;
    private Point _last;
    private bool _down;
    public LiveMapPage(LiveMap map) => _map = map;

    public override bool MadeForTouch => true;
    public override bool KeepsSound => true;

    public override void Update(UiInput input)
    {
        if (input.Back)
        {
            Close();
            return;
        }
        if (input.Up || input.Down)
            _map.ChooseNext(input.Down ? 1 : -1);
        if (input.NextTab || input.PrevTab || input.Wheel != 0)
            _map.Nearer(input.NextTab || input.Wheel > 0);
        if (input.PressedAt is { } at)
        {
            if (Fingers.On(input) is not { } two)
                _map.Touch(at.X, at.Y, true);
            else
            {
                if (two.By != 1 || two.From != two.To)
                    _map.Near(two.By, two.From.X, two.From.Y, two.To.X, two.To.Y);
                if (two.Floor != 0)
                    _map.Turn(two.Floor);
            }
            (_last, _down) = (at, true);
        }
        else if (_down)
        {
            _map.Touch(_last.X, _last.Y, false);
            _down = false;
        }
    }

    public override void Draw(UiPainter p)
    {
        if (_map.Draw(p, new Rectangle(0, 0, p.Width, p.Height)))
            return;
        p.Background();
        p.TextCentered("The map of the dungeon you are in shows here.", p.Width / 2f, p.Height / 2f - p.LineHeight(UiTextSize.Normal), UiTheme.Dim, UiTextSize.Normal);
    }
}
