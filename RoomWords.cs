using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>The tiles of a room as the game draws it, 64 by 64 on two levels. The game shows the lower one over the upper one.
/// Once they are there, their picture can be made beside the game.</summary>
internal sealed class RoomWords
{
    private const int Tiles = 64, Tile = 8;

    public readonly ushort[] Upper, Lower;
    /// <summary>Draws a tile into 8 by 8 pixels; what is see-through stays as it was.</summary>
    public readonly Action<ushort, uint[]> DrawTile;

    public RoomWords(ushort[] upper, ushort[] lower, Action<ushort, uint[]> draw) => (Upper, Lower, DrawTile) = (upper, lower, draw);

    /// <summary>So many tiles of it from the top left, as the game shows them, or with the upper level over the lower one.</summary>
    public uint[] Picture(int width = Tiles, int height = Tiles, bool upperOver = false)
    {
        var picture = new uint[width * Tile * height * Tile];
        var tile = new uint[Tile * Tile];
        var (first, then) = upperOver ? (Lower, Upper) : (Upper, Lower);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                Array.Fill(tile, 0xff000000u);
                DrawTile(first[y * Tiles + x], tile);
                DrawTile(then[y * Tiles + x], tile);
                for (int i = 0; i < tile.Length; i++)
                    picture[(y * Tile + i / Tile) * width * Tile + x * Tile + i % Tile] = RoomTiles.Rounded(tile[i]);
            }
        return picture;
    }
}

/// <summary>What the game's rooms are drawn of.</summary>
internal static class RoomTiles
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // The console's colors have 5 bits a part, and the two drawings make 8 of them in two ways: here as the rooms' pictures do.
    internal static uint Rounded(uint color)
    {
        uint Part(int at)
        {
            uint five = ((color >> at & 0xff) * 31 + 127) / 255;
            return (five << 3 | five >> 2) << at;
        }
        return 0xff000000 | Part(0) | Part(8) | Part(16);
    }

    /// <summary>The tiles of a room where its floor is made of <paramref name="pattern"/>, with their pictures.</summary>
    internal static Dictionary<int, uint[]> Made(RoomDefinition d, HashSet<ushort> pattern)
    {
        const int Tile = 8, Tiles = 64, Number = 0x3ff;
        var made = new Dictionary<int, uint[]>();
        try
        {
            var words = Drawn(d);
            var (upper, draw) = (words.Upper, words.DrawTile);
            var kinds = pattern.Select(t => t & Number).ToHashSet();
            for (int i = 0; i < Tiles * Tiles; i++)
                if (kinds.Contains(upper[i] & Number))
                {
                    var tile = new uint[Tile * Tile];
                    Array.Fill(tile, 0xff000000u);
                    draw(upper[i], tile);
                    made[i] = Array.ConvertAll(tile, Rounded);
                }
        }
        catch (Exception e) when (e is NullReferenceException or TargetInvocationException or InvalidOperationException or InvalidCastException or ArgumentException)
        {
            // (Another version of the game: it stays black.)
        }
        return made;
    }

    /// <summary>Puts a room's upper level over its lower one, as Link sees them: bridges and pipes over the walls down there. Where the upper
    /// one is see-through, a lower floor made of <paramref name="pattern"/> shows (lava, for one), unless it is a pit. A way under the
    /// blank between rooms stays in sight.</summary>
    internal static void PutUpperOver(uint[] picture, RoomDefinition d, Func<RoomWords> words, HashSet<ushort> pattern)
    {
        const int Tile = 8, Tiles = 64, Number = 0x3ff, Front = 0x2000, Blank = 0x15, Pit = 8;
        const uint Nothing = 0;
        try
        {
            var w = words();
            var draw = w.DrawTile;
            var kinds = d.Floor2 == Pit ? null : pattern.Select(t => t & Number).ToHashSet();
            uint[] upper = new uint[Tile * Tile], lower = new uint[Tile * Tile];
            for (int i = 0; i < Tiles * Tiles; i++)
            {
                ushort over = w.Upper[i], under = w.Lower[i];
                bool floor = kinds?.Contains(under & Number) == true;
                if ((over & Number) == Blank && !floor)
                    continue;
                Array.Fill(upper, Nothing);
                Array.Fill(lower, Nothing);
                draw(over, upper);
                draw(under, lower);
                bool front = (under & Front) != 0 && (over & Front) == 0;
                int first = i / Tiles * Tile * MapShape.Side + i % Tiles * Tile;
                for (int k = 0; k < upper.Length; k++)
                {
                    uint color = upper[k] != Nothing && !(front && lower[k] != Nothing) ? upper[k] : floor ? lower[k] : Nothing;
                    if (color != Nothing)
                        picture[first + k / Tile * MapShape.Side + k % Tile] = Rounded(color);
                }
            }
        }
        catch (Exception e) when (e is NullReferenceException or TargetInvocationException or InvalidOperationException or InvalidCastException or ArgumentException)
        {
            // (Another version of the game: it stays as the game draws it.)
        }
    }

    // (The modding API of old draws a room only as it is.) Its two levels' tiles, and what draws one.
    internal static RoomWords Drawn(RoomDefinition d)
    {
        var drawn = (System.Runtime.CompilerServices.ITuple)Call(s_draw ??= Of("Draw"), d);
        var look = (System.Runtime.CompilerServices.ITuple)Call(s_look ??= Of("Look"), d);
        return new RoomWords((ushort[])drawn[0], (ushort[])drawn[1], Letter((ushort[])look[0], (ushort[])look[1]));
    }

    private static MethodInfo s_draw, s_look, s_letter;
    private static MethodInfo Of(string name) =>
        Game.Graphics.GetType().GetMethods(Any).First(m => m.Name == name && m.GetParameters() is { Length: 1 } p && p[0].ParameterType == typeof(RoomDefinition));
    private static object Call(MethodInfo m, params object[] with) => m.Invoke(m.IsStatic ? null : Game.Graphics, with);

    private static Action<ushort, uint[]> Letter(ushort[] shapes, ushort[] colors)
    {
        s_letter ??= Game.Graphics.GetType().GetMethods(Any).First(m => m.Name == "Char" && m.GetParameters().Length == 4);
        // (Called for every tile of a room: by its name it takes many times as long.)
        try
        {
            var draw = s_letter.CreateDelegate<Action<ushort[], ushort[], ushort, uint[]>>(s_letter.IsStatic ? null : Game.Graphics);
            return (word, tile) => draw(shapes, colors, word, tile);
        }
        catch (ArgumentException)
        {
            return (word, tile) => Call(s_letter, shapes, colors, word, tile);
        }
    }
}
