using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Which of a room's two layers Link is on, over bridges and under them. The game changes it on stairs and ledges by a
/// setting of the room, and at some doorways as it goes from one room to the next.
/// </summary>
public static class Layers
{
    /// <summary>
    /// The setting for the room the game has loaded: what its stairs and ledges do (0 also a room down, 1 the other layer,
    /// 2 neither). Joined rooms keep the one Link came from (it is just past what the engine swaps), so it is worked out
    /// again from the room's own stairs, as the game does when it loads a room.
    /// </summary>
    public static void SetStairs()
    {
        var m = Game.Memory;
        int kind = Kind(new[] { m.dung_num_inroom_upnorth_stairs, m.dung_num_inroom_southdown_stairs, m.dung_num_interpseudo_upnorth_stairs },
                        m.dung_some_stairs_unk4, m.dung_num_inroom_upnorth_stairs_water, m.dung_num_activated_water_ladders,
                        new[] { m.dung_num_stairs_1, m.dung_num_stairs_2, m.dung_num_stairs_wet }, m.dung_num_inroom_upsouth_stairs_water);
        if (kind >= 0 && m.kind_of_in_room_staircase != kind)
            m.kind_of_in_room_staircase = (ushort)kind;
    }

    /// <summary>
    /// The rule itself: the counts of the stairs going up to the north, by kind, the end of the other ones after them, the
    /// ones by water, the ladders, then those going up to the south. -1: no stairs, the setting stays.
    /// </summary>
    public static int Kind(ushort[] north, int northEnd, int northWater, int ladders, ushort[] south, int southWater)
    {
        int kind = -1, first = Array.FindIndex(north, n => n != 0);
        if (first >= 0)
            kind = first;
        if ((first < 0 ? 0 : north[first]) != northEnd || northWater != 0 || ladders != northWater)
            kind = 2;
        first = Array.FindIndex(south, n => n != 0);
        if (first >= 0)
            kind = first;
        return southWater != 0 ? 2 : kind;
    }

    /// <summary>
    /// Link goes from one room to the next: the doorway's own switches (1: the other layer, 2: the other dungeon), which the
    /// game throws between two rooms.
    /// </summary>
    public static void Cross(int switches)
    {
        var m = Game.Memory;
        if ((switches & 1) != 0)
            m.link_is_on_lower_level_mirror = m.link_is_on_lower_level ^= 1;
        if ((switches & 2) != 0)
            m.cur_palace_index_x2 ^= 2;
        m.room_transitioning_flags = 0;
    }
}
