using System.Collections;
using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Where one floor goes over another, who is on the upper one must be drawn before who is below: else the hidden one's shape is cut
/// out of the other. The game does it in the rooms that say so, but reads that only for the room Link came in by, and draws the
/// sprites past its own sixteen after all else.
/// </summary>
public sealed class OverUnder
{
    // The game's first picture for a sprite of the upper floor, before Link's.
    private const byte Upper = 12;
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    // What the engine draws for the extra sprites, and what it has given to its picture of it: not in the modding API. An older engine has no order of them.
    private static readonly Type Extra = Find("ExtSpriteSlots");
    private static readonly List<byte> Order = Extra?.GetField("OamOrder", Any)?.GetValue(null) as List<byte>;
    private static readonly List<int> Slot = Extra?.GetField("OamSlot", Any)?.GetValue(null) as List<int>;
    private static readonly IList[] Drawn = new[] { "Oam", "OamBank", "OamTrueX", "OamSlot", "OamOrder", "OamColors" }.Select(n => Extra?.GetField(n, Any)?.GetValue(null) as IList).ToArray();
    private static readonly FieldInfo Env = Find("ZeldaRtl")?.GetField("Env", Any);
    private static readonly string[] Names = { "extOam", "extOamBank", "extOamTrueX", "extOamOrder", "extOamColors" };

    private object _picture;
    private IList[] _shown;

    private static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame." + name)).FirstOrDefault(t => t != null);

    // Since Triforge 1.0.6 each room of a joined floor has its own setting while its sprites run. The two kinds of sorting share
    // the same places of the picture's list, so an enemy of a room next door took those of what Link holds or uses.
    private const int Sorting = 0xfb3;
    private static readonly FieldInfo Parts = Find("DungBigRoom")?.GetField("s_ram", Any);

    /// <summary>Before a game frame on a joined floor. <paramref name="room"/>: the game's room Link is in.</summary>
    public static void Before(int room)
    {
        byte sorts = (byte)(Game.World.Rooms[(RoomId)room].Original.SortsSpritesByFloor ? 1 : 0);
        Game.Memory.sort_sprites_setting = sorts;
        foreach (var part in Parts?.GetValue(null) as byte[][] ?? [])
            if (part?.Length > Sorting)
                part[Sorting] = sorts;
    }

    /// <summary>After it: the extra sprites of the upper floor come before Link and all below, in both lists alike.</summary>
    public void After()
    {
        var m = Game.Memory;
        if (m.sort_sprites_setting == 0 || Order == null || Slot == null || Slot.Count == 0 || Slot.Count != Order.Count || Drawn.Any(l => l == null || l.Count != Slot.Count))
            return;
        var lists = Shown();
        if (lists == null || lists.Any(l => l == null || l.Count != Slot.Count))
            return;
        var shownOrder = (List<byte>)lists[Array.IndexOf(Names, "extOamOrder")];
        int to = 0;
        while (to < Order.Count && Order[to] <= Upper)
            to++;
        for (int i = to; i < Order.Count; i++)
        {
            if (Slot[i] < 0 || m.sprite_floor[Slot[i]] != 0)
                continue;
            foreach (var list in Drawn.Concat(lists))
            {
                var item = list[i];
                list.RemoveAt(i);
                list.Insert(to, item);
            }
            Order[to] = shownOrder[to] = Upper;
            to++;
        }
    }

    private IList[] Shown()
    {
        var console = Env?.GetValue(null);
        var picture = console?.GetType().GetField("ppu", Any)?.GetValue(console);
        if (picture == null)
            return null;
        if (picture != _picture)
            (_picture, _shown) = (picture, Names.Select(n => picture.GetType().GetField(n, Any)?.GetValue(picture) as IList).ToArray());
        return _shown;
    }
}
