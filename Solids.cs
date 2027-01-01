using Triforge.Api;

namespace OpenInteriors;

/// <summary>What light does at a tile.</summary>
public static class Solids
{
    /// <summary>Nothing in the way; a wall, which stops it; something low, lit itself with a shadow behind it.</summary>
    public const byte Free = 0, Wall = 1, Low = 2;
    /// <summary>Free to walk, under a roof or a treetop outdoors: light goes on below it, out of sight.</summary>
    public const byte Under = 4;
    /// <summary>The ways down to a lower floor, for Link's lamp: a ledge to jump off, the wall's face below it, and where the level
    /// below is seen. To any other light (<see cref="Plain"/>) the face is a wall, and the others are free.</summary>
    public const byte Ledge = 5, Face = 6, Below = 7;
    public static byte Plain(byte kind) => kind switch { Face => Wall, Ledge or Below or Pit => Free, >= Raised => Low, _ => kind };
    /// <summary>A quarter of a hammer's peg or of a block that a crystal switch raises: only its middle stands up, the rest is floor.
    /// One more to the right, two more below.</summary>
    public const byte Raised = 8;
    /// <summary>The black of a pit: free, and nothing there to be lit.</summary>
    public const byte Pit = 12;
    /// <summary>The same as <see cref="Raised"/> for a hammer's peg, whose head goes up and down: while that is down nothing stands up.</summary>
    public const byte Peg = 16;
    /// <summary>The heads of the pegs are down, in the picture the game shows of them now.</summary>
    public static bool PegsDown { get; private set; }
    /// <summary>Once a frame, before light is asked for.</summary>
    public static void Beat()
    {
        const int First = 0xa680, Picture = 0x400, Down = 2;
        PegsDown = (Game.Memory.animated_tile_data_src - First) / Picture == Down;
    }
    /// <summary>A number that changes with what holds for all tiles. <paramref name="pegs"/>: there are pegs among them.</summary>
    public static int State(bool pegs) => (Block ? 1 : 0) + (pegs && PegsDown ? 2 : 0);
    public static bool HasPegs(byte[] kinds) => Array.Exists(kinds, k => k >= Peg);
    /// <summary>What such a tile is at a place in it: its middle is <see cref="Raised"/>.</summary>
    public static byte Within(byte kind, int x, int y)
    {
        const int Left = 3, Right = 13, Bottom = 13;
        if (kind is < Raised or Pit)
            return kind;
        if (kind >= Peg && PegsDown)
            return Free;
        (x, y) = ((x & 7) + (kind & 1) * 8, (y & 7) + (kind & 2) * 4);
        return x is >= Left and < Right && y < Bottom ? Raised : Free;
    }
    /// <summary>They are in the way of light; else it goes on through all of them.</summary>
    public static bool Block { get; set; } = true;

    // While they are being told apart: a wall's front, which is lit.
    private const byte Front = 3;
    // The most tiles of a thing that stands free: a statue, a pillar, a tree's trunk.
    private const int Small = 16;
    private const int Into = 6;
    // What is left of the lamp's light a level down, and in how many pixels it gets there.
    private const float LevelDown = 0.7f;
    private const int Dimming = 24;
    // A wall's face below a ledge is at most so many tiles high, and stairs through the ledge so many wide.
    private const int Tall = 4, Stairs = 4;

    /// <summary>A map of tiles by their behaviors, told apart.</summary>
    public static void Sort(Span<byte> kinds, int side)
    {
        // The far half of a slanted wall's face, if the wall goes on behind it: a thin one must not let light through.
        const byte SlantBehind = 0x18, SlantLast = 0x1b;
        var far = new List<int>();
        for (int i = 0; i < kinds.Length; i++)
            if (kinds[i] is >= SlantBehind and <= SlantLast && (kinds[i] & 1) * 2 - 1 is var way && i % side + way is var x && (x < 0 || x >= side || kinds[i + way] is >= 0x01 and <= 0x03))
                far.Add(i);
        for (int i = 0; i < kinds.Length; i++)
            kinds[i] = Kind(kinds[i]);
        foreach (int i in far)
            kinds[i] = Front;
        FindLow(kinds, side);
    }

    /// <summary>
    /// Indoors: finds the ways down in a room sorted before. <paramref name="tiles"/>: the behaviors of both its levels,
    /// <paramref name="kinds"/>: what was made of them.
    /// </summary>
    public static void SortLevels(ReadOnlySpan<byte> tiles, Span<byte> kinds, int side)
    {
        int layer = side * side;
        for (int level = 0; level < 2; level++)
        {
            var own = tiles.Slice(level * layer, layer);
            var to = kinds.Slice(level * layer, layer);
            OpenSecondTier(own, to, side);
            for (int i = 0; i < layer; i++)
                if (own[i] is >= 0x28 and <= 0x2b)
                    FindFace(own, to, side, i, own[i] >= 0x2a);
        }
        for (int i = 0; i < layer; i++)
            if (tiles[i] == 0x1c && kinds[layer + i] != Wall)
                kinds[i] = Below;
    }

    /// <summary>Indoors, after <see cref="SortLevels"/>: finds what is black in the pits. <paramref name="tiles"/>: the behaviors, <paramref name="tile"/>: a tile as it is drawn.</summary>
    public static void FindPits(ReadOnlySpan<byte> tiles, Span<byte> kinds, Func<int, ushort> tile)
    {
        const int Number = 0x3ff, Falls = 0x20, Black = 0x1e9, Corner = 0x045, Edge = 0x06c, Side = 0x07a;
        for (int i = 0; i < kinds.Length; i++)
            if (tiles[i] == Falls && kinds[i] == Free && (tile(i) & Number) is Black or Corner or Edge or Side)
                kinds[i] = Pit;
    }

    /// <summary>Indoors, after <see cref="Sort"/>: finds the pegs and blocks that are up. <paramref name="tile"/>: a tile as it is drawn.</summary>
    public static void FindRaised(Span<byte> kinds, int side, Func<int, ushort> tile)
    {
        const int Number = 0x3ff, Flipped = 0x4000, Head = 0x1cd, Blue = 0x1d0, Red = 0x1d4;
        for (int i = 0; i < kinds.Length - side - 1; i++)
        {
            if (kinds[i] != Low || kinds[i + 1] != Low || kinds[i + side] != Low || kinds[i + side + 1] != Low)
                continue;
            int word = tile(i), number = word & Number;
            byte first = number is Blue or Red ? Raised : number == Head && (word & Flipped) == 0 ? Peg : Free;
            if (first != Free)
                (kinds[i], kinds[i + 1], kinds[i + side], kinds[i + side + 1]) = (first, (byte)(first + 1), (byte)(first + 2), (byte)(first + 3));
        }
    }

    // A wall two tiers high with nothing but rock behind it: its face goes on to the upper tier's edge, and is lit up to there.
    private static void OpenSecondTier(ReadOnlySpan<byte> own, Span<byte> to, int side)
    {
        static bool IsRock(byte tile) => tile is >= 0x01 and <= 0x03;
        const int Deepest = 5;
        var open = new HashSet<int>();
        var behind = new HashSet<int>();
        Span<int> line = stackalloc int[Deepest + 1];
        for (int i = 0; i < own.Length; i++)
        {
            byte tile = own[i];
            for (int way = 0; way < 4; way++)
            {
                bool sideways = way < 2;
                int step = way % 2 * 2 - 1, place = sideways ? i % side : i / side;
                if (place + step * Deepest < 0 || place + step * Deepest >= side)
                    continue;
                for (int n = 0; n <= Deepest; n++)
                    line[n] = i + step * n * (sideways ? 1 : side);
                // Straight: its edge, rock, a ledge, the upper edge, rock.
                if (tile == 0x04 && IsRock(own[line[1]]) && own[line[2]] is >= 0x28 and <= 0x2b && own[line[3]] == 0x04 && IsRock(own[line[4]]))
                {
                    for (int n = 1; n <= 3; n++)
                        open.Add(line[n]);
                    behind.Add(line[4]);
                }
                // Slanted: its edge in two tiles, two of rock, the upper edge, rock.
                else if (sideways && tile is >= 0x10 and <= 0x13 && (tile & 1) * 2 - 1 == step && own[line[1]] == tile + 8
                    && IsRock(own[line[2]]) && IsRock(own[line[3]]) && own[line[4]] == tile + 8 && IsRock(own[line[5]]))
                {
                    for (int n = 1; n <= 4; n++)
                        open.Add(line[n]);
                    behind.Add(line[5]);
                }
            }
        }
        if (open.Count == 0)
            return;
        // All of the rock behind.
        var rest = new Stack<int>(behind);
        while (rest.TryPop(out int i))
            for (int way = 0; way < 4; way++)
                if (Next(i, way, 1) is >= 0 and var n && IsRock(own[n]) && behind.Add(n))
                    rest.Push(n);
        // The corners between two such walls.
        const int Thick = 3;
        var corners = new List<int>();
        for (int i = 0; i < own.Length; i++)
            if (!open.Contains(i) && !behind.Contains(i) && to[i] != Low && (Near(i, 0) || Near(i, 1)) && (Near(i, 2) || Near(i, 3)))
                corners.Add(i);
        // What is left of the rock between the tiers, where a slanted wall meets a straight one.
        var edge = open.ToList();
        for (int far = 0; far < Thick; far++)
        {
            var more = new List<int>();
            foreach (int i in edge)
                for (int way = 0; way < 4; way++)
                    if (Next(i, way, 1) is >= 0 and var n && to[n] == Wall && !open.Contains(n) && !behind.Contains(n) && !more.Contains(n))
                        more.Add(n);
            corners.AddRange(more);
            edge = more;
        }
        foreach (int i in open)
            to[i] = Free;
        foreach (int i in corners)
            to[i] = Free;

        int Next(int i, int way, int far)
        {
            int step = (way % 2 * 2 - 1) * far, place = (way < 2 ? i % side : i / side) + step;
            return place < 0 || place >= side ? -1 : i + step * (way < 2 ? 1 : side);
        }
        bool Near(int i, int way)
        {
            for (int far = 1; far <= Thick; far++)
                if (Next(i, way, far) is >= 0 and var n && open.Contains(n))
                    return true;
            return false;
        }
    }

    // A ledge's tile, and the wall right behind it with a floor past that. On to the next one too, across stairs through it.
    private static void FindFace(ReadOnlySpan<byte> own, Span<byte> to, int side, int at, bool sideways)
    {
        int along = sideways ? side : 1, across = sideways ? 1 : side, place = sideways ? at / side : at % side, line = sideways ? at % side : at / side;
        int next = 1;
        while (next <= Stairs + 1 && place + next < side && own[at + next * along] != own[at])
            next++;
        if (next > Stairs + 1 || place + next >= side)
            next = 1;
        for (int n = 0; n < next; n++)
        {
            int tile = at + n * along;
            bool any = false;
            foreach (int way in new[] { -1, 1 })
            {
                int far = 1;
                while (far <= Tall && line + way * far is var l && l >= 0 && l < side && to[tile + way * far * across] is Wall or Face)
                    far++;
                if (far > Tall || line + way * far < 0 || line + way * far >= side)
                    continue;
                any |= far > 1;
                for (int f = 1; f < far; f++)
                    to[tile + way * f * across] = Face;
            }
            if (n > 0 || any)
                to[tile] = Ledge;
        }
    }

    // Walls and closed doors; chests, pots, bushes, signs, blocks, pegs and torches are low. Not pits, water, ledges, stairs.
    private static byte Kind(byte tile) => tile switch
    {
        0x04 or >= 0x10 and <= 0x13 => Front,   // straight, slanted (0x18 to 0x1b are behind those)
        0x27 or 0x67 or >= 0x50 and <= 0x5d or >= 0x70 and <= 0x7f or >= 0xc0 and <= 0xcf => Low,
        >= 0x01 and <= 0x03 or >= 0x18 and <= 0x1b or 0x26 or 0x43 or 0x46 or >= 0x6c and <= 0x6f or >= 0xf0 => Wall,
        _ => Free,
    };

    // The game has one kind of tile for walls, fences and statues. A fence is one tile thick, a statue stands free and is small.
    private static void FindLow(Span<byte> kinds, int side)
    {
        int count = side * side;
        var wall = new bool[count];
        for (int i = 0; i < count; i++)
            wall[i] = kinds[i] is Wall or Front;
        bool Is(int x, int y) => x < 0 || y < 0 || x >= side || y >= side || wall[y * side + x];
        bool Square(int x, int y) => Is(x, y) && Is(x + 1, y) && Is(x, y + 1) && Is(x + 1, y + 1);
        var seen = new bool[count];
        var part = new List<int>();
        for (int i = 0; i < count; i++)
        {
            int x = i % side, y = i / side;
            if (!wall[i])
                continue;
            if (!Square(x, y) && !Square(x - 1, y) && !Square(x, y - 1) && !Square(x - 1, y - 1))
                kinds[i] = Low;
            if (seen[i])
                continue;
            part.Clear();
            part.Add(i);
            seen[i] = true;
            bool cut = false;   // goes on past the map
            for (int n = 0; n < part.Count; n++)
                for (int d = 0; d < 4; d++)
                {
                    int nx = part[n] % side + (d == 0 ? -1 : d == 1 ? 1 : 0), ny = part[n] / side + (d == 2 ? -1 : d == 3 ? 1 : 0);
                    if (nx < 0 || ny < 0 || nx >= side || ny >= side)
                    {
                        cut = true;
                        continue;
                    }
                    if (!wall[ny * side + nx] || seen[ny * side + nx])
                        continue;
                    seen[ny * side + nx] = true;
                    part.Add(ny * side + nx);
                }
            if (part.Count <= Small && !cut)
                foreach (int tile in part)
                    kinds[tile] = Low;
        }
        for (int i = 0; i < count; i++)
            if (kinds[i] == Front)
                kinds[i] = Free;
    }

    /// <summary>
    /// How much of a light gets from one point to another. A light may start in something (Link by a wall, a door's side): that
    /// does not count. <paramref name="at"/>: what is at a point. <paramref name="down"/>: it reaches down a level, weaker there.
    /// </summary>
    public static float Trace(Func<float, float, byte> at, (float X, float Y) from, (float X, float Y) to, bool low = false, bool down = false)
    {
        if (!Block)
            return 1;
        float dx = to.X - from.X, dy = to.Y - from.Y, length = MathF.Sqrt(dx * dx + dy * dy), wall = 0, under = 0, light = 1;
        int steps = Math.Max(1, (int)(length / 2));
        float step = length / steps;
        bool clear = false, roofed = false, jumped = false, atLedge = false;
        float lower = 0;   // how far it has come on a lower floor
        // (Pegs and blocks are of one height: a shadow behind one does not reach the top of the next.)
        bool top = at(to.X, to.Y) == Raised;
        for (int i = 0; i <= steps; i++)
        {
            float k = i / (float)steps;
            byte kind = at(from.X + dx * k, from.Y + dy * k);
            if (down && kind is Ledge or Below or Face)
            {
                // Over a ledge it goes down the wall's face; from below it does not come up.
                (jumped, atLedge) = kind == Ledge ? (true, true) : kind == Below ? (false, false) : (jumped, atLedge);
                if (kind != Face || atLedge)
                {
                    clear = true;
                    lower += step;
                    continue;
                }
            }
            else
            {
                atLedge = false;
                lower = jumped ? lower + step : 0;
            }
            if (top && kind == Raised)
                kind = Free;
            kind = Plain(kind);
            clear |= kind is Free or Under || length * k > 12;
            if (!clear)
                continue;
            // What it meets under a roof is not seen either.
            if (kind is Free or Under)
                roofed = kind == Under;
            else if (roofed && kind == Wall)
                return 0;
            if (kind == Wall && (wall += step) >= Into)
                return 0;
            if (kind == Low)
                under += step;
            else if (under > 0)
            {
                light *= 1 - Math.Min(1, under / Into) * Light.Shadow(length * k, length * (1 - k), low);
                under = 0;
            }
        }
        return roofed ? 0 : light * Light.Fade(wall, Into) * (1 - (1 - LevelDown) * Math.Min(1, lower / Dimming));
    }

    /// <summary>What the bodies in the way leave of it. What is lit from the front is lit whole: the shadow starts past it.</summary>
    public static float Past(Body[] bodies, (float X, float Y) from, float x, float y, int skip = -1, bool low = false)
    {
        float light = 1;
        foreach (ref readonly var b in bodies.AsSpan())
            if (skip < 0 || b.Slot != skip)
                light *= PastOne(b.X, b.Y, b.Radius, from.X, from.Y, x, y, 0, b.Figure != null, low);
        return light;
    }

    /// <summary>
    /// Past one body. For how long its shadow is, the light is at least <paramref name="tall"/> away. <paramref name="under"/>: its
    /// outline is known and has its own light, so the shadow starts right under it, else at its far side.
    /// </summary>
    public static float PastOne(float bodyX, float bodyY, float radius, float fromX, float fromY, float x, float y, float tall, bool under, bool low = false)
    {
        float dx = x - fromX, dy = y - fromY, bx = bodyX - fromX, by = bodyY - fromY, across = bx * dy - by * dx, square = dx * dx + dy * dy;
        // Most are nowhere near the way: no need of a root for those.
        const float Most = 14;
        if (bx * dx + by * dy <= 0 || across * across > (radius + Most) * (radius + Most) * square)
            return 1;
        float length = MathF.Sqrt(square);
        if (length < 1 || bx * bx + by * by < radius * radius)
            return 1;
        float along = (bx * dx + by * dy) / length, behind = length - along - radius, start = under ? behind + radius : behind;
        if (along <= 0 || start <= 0)
            return 1;
        float side = Math.Abs(across) / length, soft = Math.Min(2 + Math.Max(behind, 0) * 0.08f, Most);
        return side >= radius + soft ? 1
            : 1 - Light.Fade(side - radius + soft, soft * 2) * Math.Min(1, start / (under ? 2 : 4)) * Light.Shadow(Math.Max(along + radius, tall), Math.Max(behind, 0), low);
    }
}

/// <summary>How much of the light of Link's lamp, or of a smaller one, gets to the ground around it.</summary>
public sealed class LampReach
{
    // Where his lamp is, down from his middle, and the points it shines from, for soft edges.
    public const int Feet = 4;
    private const int Aside = 3;
    private const int Cell = 4;
    private readonly int Around, Across;
    // Worked out as it is asked for: -1 not yet.
    private readonly float[] _reach;
    // One ray instead of three, for a small light.
    private readonly bool _small;

    /// <summary>How far from it is worked out.</summary>
    public int Length { get; }

    public LampReach(bool small = false, int length = 88)
    {
        (_small, Length, Around) = (small, length, length / Cell + 2);
        Across = Around * 2 + 1;
        _reach = new float[Across * Across];
    }

    private (int X, int Y, int Level, int Changes) _from = (int.MinValue, 0, 0, 0);

    /// <summary>At a point. <paramref name="changes"/>: a number that changes with what is in the way.</summary>
    public float At(Lamp lamp, float x, float y, Func<int, float, float, byte> at, int changes, Body[] bodies, int skip = -1)
    {
        var from = (lamp.X, lamp.Y, lamp.Level, changes);
        if (_from != from)
        {
            _from = from;
            Array.Fill(_reach, -1);
        }
        // Cells laid out from the floor: what is in the way does not move with him.
        int left = Floor(lamp.X) - Around, top = Floor(lamp.Y) - Around;
        float fx = x / Cell - 0.5f - left, fy = y / Cell - 0.5f - top;
        int ix = Math.Clamp((int)fx, 0, Across - 2), iy = Math.Clamp((int)fy, 0, Across - 2);
        (fx, fy) = (Math.Clamp(fx - ix, 0, 1), Math.Clamp(fy - iy, 0, 1));
        float light = (Reach(ix, iy) * (1 - fx) + Reach(ix + 1, iy) * fx) * (1 - fy) + (Reach(ix, iy + 1) * (1 - fx) + Reach(ix + 1, iy + 1) * fx) * fy;
        return light <= 0 || bodies.Length == 0 ? light : light * Solids.Past(bodies, (lamp.X, lamp.Y + Feet), x, y, skip, _small);

        float Reach(int cx, int cy)
        {
            ref float known = ref _reach[cy * Across + cx];
            return known >= 0 ? known : known = FromFeet(lamp, ((left + cx + 0.5f) * Cell, (top + cy + 0.5f) * Cell), at);
        }
    }

    private static int Floor(int v) => (int)MathF.Floor(v / (float)Cell);

    private float FromFeet(Lamp lamp, (float X, float Y) to, Func<int, float, float, byte> at)
    {
        if (_small)
            return Solids.Trace((px, py) => at(lamp.Level, px, py), (lamp.X, lamp.Y + Feet), to, true);
        float x = lamp.X, y = lamp.Y + Feet, dx = to.X - x, dy = to.Y - y, length = Math.Max(1, MathF.Sqrt(dx * dx + dy * dy)), sum = 0;
        for (int i = -1; i <= 1; i++)
            sum += Solids.Trace((px, py) => at(lamp.Level, px, py), (x - dy / length * Aside * i, y + dx / length * Aside * i), to, down: true);
        return sum / 3;
    }
}
