using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Which doorways of a zone Link can walk to from where he is. A closed door hides what is behind it even when another
/// doorway leads there, if that one is across a pit or behind a wall.
/// </summary>
public sealed class Paths
{
    private const int Side = 64, Layer = Side * Side, LeapTiles = 8;

    private readonly FloorMap _map;
    // Ways he could not get to, by the zone he was in, and the one he has just come by.
    private readonly HashSet<(int Way, int Zone)> _cut = new();
    private (int Way, int Zone) _came = (-1, -1);

    public Paths(FloorMap map) => _map = map;

    public bool IsCut(int way, int zone) => _cut.Contains((way, zone));

    /// <summary>He came into a zone by a way: it is one he can get to.</summary>
    public void Came(int way, int zone)
    {
        _came = (way, zone);
        _cut.Remove((way, zone));
    }

    /// <summary>
    /// Looks again from a point of the zone (pixels from the floor's top left, the middle of his feet). <paramref name="tiles"/>:
    /// the room's tile behaviors, the two layers one after the other. False: he is on no ground now.
    /// </summary>
    public bool Look(Zone zone, int x, int y, int layer, Func<int, byte> tiles)
    {
        int rx = _map.RoomX(zone.Room), ry = _map.RoomY(zone.Room);
        var reached = Walk(tiles, (x - rx - 4) >> 3, (y - ry - 4) >> 3, layer,
                           zone.X0 - rx >> 3, zone.Y0 - ry >> 3, zone.X1 - rx >> 3, zone.Y1 - ry >> 3);
        if (reached == null)
            return false;
        for (int i = 0; i < _map.Doorways.Count; i++)
        {
            var way = _map.Doorways[i];
            if (way.Other(zone.Index) < 0 || _came == (i, zone.Index))
                continue;
            if (Gets(reached, way, zone, rx, ry)) _cut.Remove((i, zone.Index)); else _cut.Add((i, zone.Index));
        }
        return true;
    }

    // In front of the opening or in it, on the zone's side.
    private static bool Gets(bool[] reached, Doorway way, Zone zone, int rx, int ry)
    {
        for (int cell = 0; cell < reached.Length; cell++)
        {
            if (!reached[cell])
                continue;
            int px = rx + (cell % Side + 1) * 8, py = ry + (cell % Layer / Side + 1) * 8;
            int across = way.Vertical ? px - way.X : py - way.Y, depth = way.Vertical ? py - way.Y : px - way.X;
            if (zone.Index == way.A)
                depth = -depth;
            if (Math.Abs(across) <= 12 && depth is >= 0 and <= 64)
                return true;
        }
        return false;
    }

    /// <summary>
    /// The places (top left tile of the 2 x 2 he stands on) he can get to on foot, by layer; null when he stands on none.
    /// </summary>
    public static bool[] Walk(Func<int, byte> tiles, int startX, int startY, int layer, int x0, int y0, int x1, int y1)
    {
        var kind = new byte[Layer * 2];
        for (int i = 0; i < kind.Length; i++)
            kind[i] = tiles(i);
        bool Stands(int l, int x, int y) =>
            x >= x0 && y >= y0 && x + 1 < x1 && y + 1 < y1 && x >= 0 && y >= 0 && x + 1 < Side && y + 1 < Side
            && !Blocks(kind[l * Layer + y * Side + x]) && !Blocks(kind[l * Layer + y * Side + x + 1])
            && !Blocks(kind[l * Layer + (y + 1) * Side + x]) && !Blocks(kind[l * Layer + (y + 1) * Side + x + 1]);
        var reached = new bool[Layer * 2];
        var next = new Stack<(int L, int X, int Y)>();
        void Go(int l, int x, int y)
        {
            if (!Stands(l, x, y) || reached[l * Layer + y * Side + x])
                return;
            reached[l * Layer + y * Side + x] = true;
            next.Push((l, x, y));
        }
        for (int near = 0; near < 9 && next.Count == 0; near++)   // (between two tiles: the one that fits)
            Go(layer, startX + (near % 3 + 1) % 3 - 1, startY + (near / 3 + 1) % 3 - 1);
        if (next.Count == 0)
            return null;
        while (next.Count != 0)
        {
            var (l, x, y) = next.Pop();
            bool stairs = false, ledge = false;
            for (int k = 0; k < 4; k++)
            {
                byte t = kind[l * Layer + (y + (k >> 1)) * Side + x + (k & 1)];
                stairs |= t is >= 0x1c and <= 0x1f or >= 0x3d and <= 0x3f or 0x08;   // stairs and water: also the other layer
                ledge |= t is >= 0x28 and <= 0x2f;
            }
            for (int d = 0; d < 4; d++)
            {
                int dx = d == 0 ? -1 : d == 1 ? 1 : 0, dy = d == 2 ? -1 : d == 3 ? 1 : 0;
                Go(l, x + dx, y + dy);
                // Off a ledge he lands past the wall under it, on either layer.
                for (int n = 2; ledge && n <= LeapTiles; n++)
                {
                    Go(l, x + dx * n, y + dy * n);
                    Go(1 - l, x + dx * n, y + dy * n);
                }
            }
            if (stairs)
                Go(1 - l, x, y);
        }
        return reached;
    }

    // Walls, closed doors, pits. What he can lift, push or open is no wall.
    private static bool Blocks(byte tile) => tile is >= 0x01 and <= 0x04 or 0x0b or >= 0x10 and <= 0x13 or >= 0x18 and <= 0x1b
        or 0x20 or 0x26 or 0x27 or 0x43 or 0x46 or >= 0x6c and <= 0x6f or >= 0xf0;
}
