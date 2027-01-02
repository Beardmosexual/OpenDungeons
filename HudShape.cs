using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>The pixels the game's HUD draws, its item menu's and its text box's, so that what is shaded behind them leaves them alone.</summary>
public sealed class HudShape
{
    // Its tiles, 32 a row; the first row this many pixels down the picture (the console leaves a line out).
    private const int Columns = 32, Tiles = 165, Top = 15, Blank = 0x7f, Width = 256, Height = 240;

    // The sheets the HUD's characters come from, 128 each.
    private static readonly int[] Sheets = { 0x6a, 0x6b, 0x69 };
    private readonly byte[][] _pixels = new byte[3][];
    private readonly bool[] _drawn = new bool[Width * Height], _rows = new bool[Height];
    // The colors of what is drawn, and the parts of its pixels that the picture's filter rounds off (HudFilter).
    private readonly int[] _colors = new int[Width * Height];
    private int[] _addedColors, _behind;
    private bool _rounds, _exact;

    // Under this name another mod can share the pixels of what it adds to the HUD (Beardmo's day and night: its clock).
    private const string Shared = "Beardmo.HudPixels";
    private bool[] _added;
    private int _left, _wide;

    public bool HasRow(int y) => y >= 0 && y < Height && _rows[y];

    /// <summary>Whether it draws at a pixel, counted from the corner of its 256 wide picture. What another mod adds can be beside that,
    /// and so can the parts of the HUD that the player moved.</summary>
    public bool Draws(int x, int y) => y >= 0 && y < Height
        && (x >= 0 && x < Width && _drawn[y * Width + x] || _added != null && x >= _left && x < _left + _wide && _added[y * _wide + x - _left]);

    /// <summary>The parts of such a pixel that show what is behind it, as <see cref="HudFilter.Behind"/> has them, to go over with light or with the dark.</summary>
    public int Behind(int x, int y, bool light) => _rounds && (_exact || !light) && y >= 0 && y < Height && x >= _left && x < _left + _wide ? _behind[y * _wide + x - _left] : 0;

    private int ColorAt(int x, int y) => y < 0 || y >= Height ? HudFilter.None
        : _added != null && x >= _left && x < _left + _wide && _added[y * _wide + x - _left] ? _addedColors[y * _wide + x - _left]
        : x >= 0 && x < Width && _drawn[y * Width + x] ? _colors[y * Width + x] : HudFilter.None;

    private void Round()
    {
        if (!(_rounds = HudFilter.Rounds))
            return;
        _exact = HudFilter.IsExact;
        Func<int, int, int> color = ColorAt;
        if (_behind?.Length != _wide * Height)
            _behind = new int[_wide * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; _rows[y] && x < _wide; x++)
                _behind[y * _wide + x] = Draws(_left + x, y) ? HudFilter.Behind(color, _left + x, y) : 0;
    }

    /// <summary>
    /// The HUD as it is now, <paramref name="down"/> pixels under its place, with the item menu over it or a text,
    /// in a view that starts at <paramref name="left"/> of it and is this wide.
    /// </summary>
    public void Read(int down, int left, int wide)
    {
        _gone = _moves.Left();
        ReadGame(down);
        ReadAdded(down, left, wide);
        Round();
    }

    private void ReadAdded(int down, int left, int wide)
    {
        // (The mods load in any order, so it is looked up each time.)
        var draws = AppDomain.CurrentDomain.GetData(Shared) as Func<int, int, bool>;
        var pictures = _pictures.Now();
        bool same = _wide == wide;
        (_left, _wide) = (left, wide);
        if (draws == null && pictures.Count == 0)
        {
            _added = null;
            return;
        }
        if (_added == null || !same)
            (_added, _addedColors) = (new bool[wide * Height], new int[wide * Height]);
        Array.Clear(_added);
        if (draws != null)
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < wide; x++)
                    if (draws(left + x, y) && !IsGone(left + x, y - down))
                    {
                        _added[y * wide + x] = _rows[y] = true;
                        _addedColors[y * wide + x] = Unknown;
                    }
        foreach (var picture in pictures)
            ReadPicture(picture, down);
    }

    // The parts of the HUD the player has elsewhere: what the game lays out at their usual place does not show there.
    private readonly HudMoves _moves = new();
    private List<HudArea> _gone = new();

    private bool IsGone(int x, int y) => _gone.Exists(a => a.Has(x, y));

    // The pictures mods have the game draw with its HUD, and the parts of it that are elsewhere.
    private readonly HudPictures _pictures = new();

    private void ReadPicture(HudPicture p, int down)
    {
        const int Opaque = 0x8000;
        int top = p.Y + down;
        for (int y = Math.Max(0, -top); y < p.Height && top + y < Height; y++)
            for (int x = Math.Max(0, _left - p.X); x < p.Width && p.X + x < _left + _wide; x++)
                if (p.Pixels[(p.FromY + (p.FlipY ? p.Height - 1 - y : y)) * p.Across + p.FromX + (p.FlipX ? p.Width - 1 - x : x)] is var c && (c & Opaque) != 0)
                {
                    int at = (top + y) * _wide + p.X + x - _left;
                    _added[at] = _rows[top + y] = true;
                    _addedColors[at] = c & ~Opaque;
                }
    }

    private void ReadGame(int down)
    {
        const int Interface = 0x0e, Menu = 1, Text = 2, Save = 0x0b;
        Array.Clear(_drawn);
        Array.Clear(_rows);
        // (A mod with a HUD of its own can tell which of the game's tiles it has put away, by column and row.)
        var hidden = AppDomain.CurrentDomain.GetData("Beardmo.HudHidden") as Func<int, int, bool>;
        for (int i = 0; i < Tiles; i++)
            if (i % Columns * 8 is var x && Top + i / Columns * 8 is var y && !IsGone(x, y) && hidden?.Invoke(i % Columns, i / Columns) != true)
                Put(Game.Memory.Get_hud_tile_indices_buffer(i), x, y + down);
        if (Game.Memory.main_module_index != Interface)
            return;
        if (Game.Memory.submodule_index == Menu && down > 0)
            ReadMenu(down);
        else if (Game.Memory.submodule_index is Text or Save)
            ReadText();
    }

    private void Put(int tile, int left, int top)
    {
        // (Nothing written there is 0; the first tile with its colors is the "BU" of the Bug-Catching Net's name.)
        if (tile == 0 || (tile & 0x3ff) == Blank || top <= -8 || top >= Height)
            return;
        for (int y = Math.Max(0, -top); y < 8 && top + y < Height; y++)
            for (int x = 0; x < 8 && left + x < Width; x++)
                if (Pixel(tile, x, y) is var c and not 0)
                {
                    int at = (top + y) * Width + left + x;
                    _drawn[at] = _rows[top + y] = true;
                    _colors[at] = c < 0 ? Unknown : Game.Memory.Get_main_palette_buffer((tile >> 10 & 7) * 4 + c);
                }
    }

    // The item menu's map is the 32 rows over the HUD's.
    private void ReadMenu(int down)
    {
        const int Map = 0x1000, Rows = 32;
        for (int i = 0; i < Rows * Columns; i++)
        {
            int top = down - Rows * 8 - 1 + i / Columns * 8;
            if (top < down)
                Put(Game.Memory.Byte(Map + i * 2) | Game.Memory.Byte(Map + i * 2 + 1) << 8, i % Columns * 8, top);
        }
    }

    // A text: its frame, that comes a row a frame and that some have none of (Zelda's call to Link), and its letters, that the game draws into tiles of its own.
    private void ReadText()
    {
        bool japanese = Game.Edition.IsJapanese;
        const int Letters = 0x10000, Across = 24, Down = 8, FrameDone = 2, LettersDone = 3;
        const int Corner = 0xf3, Edge = 0xf4, Side = 0xc8, FlipX = 0x4000, FlipY = 0x8000;
        var m = Game.Memory;
        if (m.messaging_module == 0)
            return;
        int box = m.text_msgbox_topleft, left = (box & 31) * 8, top = (box >> 5 & 31) * 8 - 1;
        int rows = m.text_render_state >= FrameDone ? Down : Math.Min((int)m.text_incremental_state, Down);
        for (int row = 0; row < rows; row++)
            for (int i = 0; i < Across; i++)
            {
                bool level = row is 0 or Down - 1, end = i is 0 or Across - 1;
                int tile = (level && end ? Corner : level ? Edge : Side) | (i == Across - 1 ? FlipX : 0) | (row == Down - 1 ? FlipY : 0);
                if ((level || end) && IsShown(tile, box + row * Columns + i))
                    Put(tile, left + i * 8, top + row * 8);
            }
        if (m.text_render_state < LettersDone)
            return;
        // (The Japanese game's lines are a tile shorter, and a tile further in.)
        int wide = japanese ? 20 : 21, from = left + (japanese ? 16 : 8);
        for (int y = 0; y < (Down - 2) * 8; y++)
            for (int x = 0; x < wide * 8; x++)
            {
                // (A mod with a text box of its own has the game write the letters all the same, and leaves its box empty.)
                if (x % 8 == 0 && IsBlank(box + (y / 8 + 1) * Columns + (from - left + x) / 8))
                {
                    x += 7;
                    continue;
                }
                int at = Letters + (y / 8 * wide + x / 8) * 16 + y % 8 * 2, bit = 7 - x % 8;
                if (((m.Byte(at) | m.Byte(at + 1)) >> bit & 1) != 0 && from + x < Width && top + 8 + y is >= 0 and < Height and var py)
                {
                    _drawn[py * Width + from + x] = _rows[py] = true;
                    _colors[py * Width + from + x] = Unknown;
                }
            }
    }

    // The console's own memory, which the modding API does not have: where it cannot be found, a frame is taken to be there.
    private static readonly FieldInfo Env = Find("ZeldaRtl")?.GetField("Env", Any), Video = Find("ZeldaEnv")?.GetField("vram", Any);
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame." + name)).FirstOrDefault(t => t != null);

    // Whether the console has a tile, whatever its colors, at a place of its picture memory.
    private static bool IsShown(int tile, int at)
    {
        const int Shape = 0xc3ff;
        return Env?.GetValue(null) is not { } console || Video?.GetValue(console) is not ushort[] video
            || at < video.Length && (video[at] & Shape) == (tile & Shape);
    }

    // Whether it has nothing there.
    private static bool IsBlank(int at) =>
        Env?.GetValue(null) is { } console && Video?.GetValue(console) is ushort[] video && at < video.Length && (video[at] & 0x3ff) == Blank;

    // What is drawn, in a color that is not known.
    private const int Unknown = 0x10000;

    // The color a tile has at one of its 8 x 8 pixels: 1 to 3 of its four, 0 for none, less where it is not known.
    private int Pixel(int tile, int x, int y)
    {
        int id = tile & 0x3ff, sheet = id >> 7;
        if (sheet >= Sheets.Length)
            return -1;
        var px = _pixels[sheet] ??= Game.Graphics.SpriteSheets[(SpriteSheetId)Sheets[sheet]].Indexes;
        if ((tile & 0x4000) != 0) x = 7 - x;
        if ((tile & 0x8000) != 0) y = 7 - y;
        return px[((id >> 4 & 7) * 8 + y) * 128 + (id & 15) * 8 + x];
    }
}
