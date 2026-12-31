using Triforge.Api;

namespace OpenInteriors;

/// <summary>The small pictures of the map: the game's own, taken from its rooms, and a skull for the boss.</summary>
public sealed class MapPictures
{
    private static readonly string[] Bones =
    {
        "...#######...",
        "..#WWWWWWW#..",
        ".#WWWWWWWWW#.",
        "#WWWWWWWWWWW#",
        "#WWWWWWWWWWW#",
        "#WW###W###WW#",
        "#WW###W###WW#",
        "#oW###W###Wo#",
        ".#oWWW#WWWo#.",
        "..#oWWWWWo#..",
        "..#W#W#W#W#..",
        "..#o#o#o#o#..",
        "...#######...",
    };

    public readonly ModImage Chest, BigChest, Lock, Skull, Link, Key, Rupee, Door, Rooms;

    /// <summary>The rooms of the game with a chest, a large one and a lock to take.</summary>
    internal static readonly int[] From = { 0x77, 0x27, 0x31 };

    /// <param name="rooms">The pictures of <see cref="From"/>.</param>
    public MapPictures(uint[][] rooms)
    {
        ModImage Part(int room, int x, int y, int w, int h, bool alone)
        {
            var from = rooms[room];
            var to = new uint[w * h];
            for (int i = 0; i < to.Length; i++)
                to[i] = from[(y + i / w) * Sight.Side + x + i % w] | 0xff000000;
            if (alone)
                Clear(to, w, h);
            return new ModImage(w, h, to);
        }
        Chest = Part(0, 248, 120, 16, 16, false);
        BigChest = Part(1, 240, 72, 32, 24, true);
        Lock = Part(2, 112, 290, 32, 24, false);
        Skull = new ModImage(Bones[0].Length, Bones.Length, Bones.SelectMany(l => l).Select(c => c switch
        {
            '#' => 0xff181018u, 'W' => 0xfff0f8f8u, 'o' => 0xffa8b0c0u, _ => 0u,
        }).ToArray());
        var link = Game.Graphics.Link.Standing();
        Link = new ModImage(16, 16, link.GetPixels()[..(16 * 16)]);
        Key = Game.Items.ReceiptIcon((ReceiptId)0x24);
        Door = Half(Lock);
        Rooms = new ModImage(17, 15, Enumerable.Range(0, 17 * 15).Select(i => (i % 17, i / 17)).Select(c => Box(c, 0, 0, 10, 7) || Box(c, 0, 9, 7, 6) || Box(c, 9, 9, 8, 6) ? 0xfff0f8f8u : 0).ToArray());
        Rupee = Game.Items.ReceiptIcon((ReceiptId)0x34);
    }

    private static bool Box((int X, int Y) at, int x, int y, int w, int h) =>
        at.X >= x && at.Y >= y && at.X < x + w && at.Y < y + h && (at.X == x || at.Y == y || at.X == x + w - 1 || at.Y == y + h - 1);

    // Half as large: of every four pixels the most colorful one.
    private static ModImage Half(ModImage image)
    {
        int w = image.Width / 2, h = image.Height / 2;
        var from = image.GetPixels();
        return new ModImage(w, h, Enumerable.Range(0, w * h).Select(i => new[] { 0, 1, image.Width, image.Width + 1 }.Select(d => from[i / w * 2 * image.Width + i % w * 2 + d])
            .OrderByDescending(c => c >> 24 < 128 ? -1 : Math.Max(c & 255, Math.Max(c >> 8 & 255, c >> 16 & 255)) - (long)Math.Min(c & 255, Math.Min(c >> 8 & 255, c >> 16 & 255))).First()).ToArray());
    }

    // Takes the floor away around it: what is bluish, from the picture's edge on.
    private static void Clear(uint[] picture, int w, int h)
    {
        var next = new Stack<int>(Enumerable.Range(0, picture.Length).Where(i => i % w == 0 || i % w == w - 1 || i < w || i >= w * (h - 1)));
        while (next.TryPop(out int i))
        {
            uint c = picture[i];
            if (c >> 24 == 0 || (c >> 16 & 0xff) <= (c & 0xff) + 8)
                continue;
            picture[i] = 0;
            if (i % w > 0) next.Push(i - 1);
            if (i % w < w - 1) next.Push(i + 1);
            if (i >= w) next.Push(i - w);
            if (i < w * (h - 1)) next.Push(i + w);
        }
    }
}
