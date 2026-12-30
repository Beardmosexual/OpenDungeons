namespace OpenInteriors;

/// <summary>What a room looks like from above, found in its picture: its walled parts and its holes.</summary>
public sealed class MapShape
{
    public const int Side = 512;
    private const int All = Side * Side, Tile = 8, Tiles = Side / Tile, LeastTops = 20, LeastPart = 5000, LeastHole = 150, LeastHoleSide = 14, Black = 12;

    /// <summary>For each pixel, the part it is of: 0 for none.</summary>
    public readonly byte[] Part = new byte[All];
    public readonly bool[] Hole = new bool[All];
    /// <summary>For each part, the quarters it is in (8, 4, 2, 1 from the top left).</summary>
    public readonly List<int> Quarters = new();

    /// <param name="picture">Its picture, the tops of its walls as they are.</param>
    /// <param name="shown">The quarters that are rooms at all.</param>
    /// <param name="doors">The tiles of its doors: dark ones look like the tops of the walls, and are of the room.</param>
    public MapShape(uint[] picture, int shown, HashSet<int> doors)
    {
        FindParts(Closed(Opened(Array.ConvertAll(Outside(picture, doors), o => !o), 3), 2), shown);
        FindHoles(picture);
    }

    // The tops of the walls, as far as they go on from whole tiles of them: no farther than the tiles beside those, for the shadows in
    // a room's walls and doorways can have the same colors (Turtle Rock).
    private static bool[] Outside(uint[] picture, HashSet<int> doors)
    {
        bool Same(int a, int b)
        {
            for (int y = 0; y < Tile; y++)
                if (!picture.AsSpan(a + y * Side, Tile).SequenceEqual(picture.AsSpan(b + y * Side, Tile)))
                    return false;
            return true;
        }
        int[] corners = { 0, Side - Tile, (Side - Tile) * Side, (Side - Tile) * Side + Side - Tile };
        var starts = Enumerable.Range(0, Tiles * Tiles).Select(t => t / Tiles * Tile * Side + t % Tiles * Tile).ToArray();
        int top = corners.OrderByDescending(c => corners.Count(k => Same(k, c))).ThenByDescending(c => starts.Count(s => Same(s, c))).First();
        var tops = starts.Where(s => Same(s, top)).ToArray();
        var outside = new bool[All];
        if (tops.Length < LeastTops)
            return outside;
        var colors = new HashSet<uint>();
        for (int i = 0; i < Tile * Tile; i++)
            colors.Add(picture[top + i / Tile * Side + i % Tile]);
        var beside = new bool[All];
        foreach (int s in tops)
            for (int y = Math.Max(0, s / Side - Tile); y < Math.Min(Side, s / Side + Tile * 2); y++)
                beside.AsSpan(y * Side + Math.Max(0, s % Side - Tile), Math.Min(Side, s % Side + Tile * 2) - Math.Max(0, s % Side - Tile)).Fill(true);
        var like = new bool[All];
        for (int i = 0; i < All; i++)
            like[i] = beside[i] && !doors.Contains(i / Side / Tile * Tiles + i % Side / Tile) && colors.Contains(picture[i]);
        var next = new Stack<int>();
        foreach (int s in tops)
            Flood(like, outside, s, next, null);
        return outside;
    }

    // Everything of a kind around a place, side by side.
    private static void Flood(bool[] kind, bool[] taken, int from, Stack<int> next, List<int> list)
    {
        void Add(int i)
        {
            if (!kind[i] || taken[i])
                return;
            taken[i] = true;
            next.Push(i);
            list?.Add(i);
        }
        Add(from);
        while (next.TryPop(out int i))
        {
            int x = i % Side;
            if (x > 0) Add(i - 1);
            if (x < Side - 1) Add(i + 1);
            if (i >= Side) Add(i - Side);
            if (i < All - Side) Add(i + Side);
        }
    }

    // Whether any (else all) of the pixels up to that far around are set, the ones past the edge being as said.
    private static bool[] Around(bool[] from, int far, bool any, bool past)
    {
        bool[] Pass(bool[] a, int step, int line)
        {
            var b = new bool[All];
            for (int l = 0; l < Side; l++)
            {
                int Count(int i) => (i < 0 || i >= Side ? past : a[l * line + i * step]) == any ? 1 : 0;
                int sum = 0;
                for (int i = -far; i < far; i++)
                    sum += Count(i);
                for (int i = 0; i < Side; i++)
                {
                    sum += Count(i + far);
                    b[l * line + i * step] = sum > 0 == any;
                    sum -= Count(i - far);
                }
            }
            return b;
        }
        return Pass(Pass(from, 1, Side), Side, 1);
    }

    private static bool[] Opened(bool[] a, int far) => Around(Around(a, far, false, false), far, true, false);
    private static bool[] Closed(bool[] a, int far) => Around(Around(a, far, true, false), far, false, true);

    private static int QuarterAt(int i) => 8 >> (i / Side / (Side / 2) * 2 + i % Side / (Side / 2));

    private void FindParts(bool[] room, int shown)
    {
        var taken = new bool[All];
        var next = new Stack<int>();
        for (int i = 0; i < All; i++)
        {
            if (!room[i] || taken[i])
                continue;
            var list = new List<int>();
            Flood(room, taken, i, next, list);
            if (list.Count <= LeastPart || list.Count(p => (QuarterAt(p) & shown) != 0) * 2 < list.Count)
                continue;
            byte number = (byte)(Quarters.Count + 1);
            // With what it goes around.
            var free = new bool[All];
            Array.Fill(free, true);
            foreach (int p in list)
                free[p] = false;
            var beyond = new bool[All];
            for (int e = 0; e < Side; e++)
                foreach (int edge in new[] { e, All - 1 - e, e * Side, e * Side + Side - 1 })
                    Flood(free, beyond, edge, next, null);
            var inside = new int[9];
            int size = 0;
            for (int p = 0; p < All; p++)
                if (!beyond[p])
                {
                    Part[p] = number;
                    inside[QuarterAt(p)]++;
                    size++;
                }
            Quarters.Add(new[] { 8, 4, 2, 1 }.Where(q => inside[q] * 7 >= size).Sum());
        }
    }

    private void FindHoles(uint[] picture)
    {
        var black = Array.ConvertAll(picture, c => (c & 0xff) < Black && (c >> 8 & 0xff) < Black && (c >> 16 & 0xff) < Black);
        var taken = new bool[All];
        var next = new Stack<int>();
        for (int i = 0; i < All; i++)
        {
            if (!black[i] || taken[i])
                continue;
            var list = new List<int>();
            Flood(black, taken, i, next, list);
            if (list.Count < LeastHole || list.Max(p => p % Side) - list.Min(p => p % Side) + 1 < LeastHoleSide
                || list.Max(p => p / Side) - list.Min(p => p / Side) + 1 < LeastHoleSide)
                continue;
            foreach (int p in list)
                Hole[p] = true;
        }
    }
}
