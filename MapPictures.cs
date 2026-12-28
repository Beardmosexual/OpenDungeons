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

    public readonly ModImage Chest, BigChest, Lock, Skull, Link, Key;

    public MapPictures(Sight sight)
    {
        ModImage Part(int room, int x, int y, int w, int h, bool alone)
        {
            var from = sight.Of(room, 0, false, null, false);
            var to = new uint[w * h];
            for (int i = 0; i < to.Length; i++)
                to[i] = from[(y + i / w) * Sight.Side + x + i % w] | 0xff000000;
            if (alone)
                Clear(to, w, h);
            return new ModImage(w, h, to);
        }
        Chest = Part(0x77, 248, 120, 16, 16, false);
        BigChest = Part(0x27, 240, 72, 32, 24, true);
        Lock = Part(0x31, 112, 290, 32, 24, false);
        Skull = new ModImage(Bones[0].Length, Bones.Length, Bones.SelectMany(l => l).Select(c => c switch
        {
            '#' => 0xff181018u, 'W' => 0xfff0f8f8u, 'o' => 0xffa8b0c0u, _ => 0u,
        }).ToArray());
        var link = Game.Graphics.Link.Standing();
        Link = new ModImage(16, 16, link.GetPixels()[..(16 * 16)]);
        Key = Game.Items.ReceiptIcon((ReceiptId)0x24);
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
