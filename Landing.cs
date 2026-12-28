using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Into a joined floor by an entrance, a fall or stairs. The engine makes it one floor only as the game hands Link the controls;
/// until then the view is kept in that room, or a quarter of it, and with the wide camera, which moves the picture off its sides,
/// it jumped as the limits changed. So they are the floor's as soon as the room is loaded, in the dark.
/// </summary>
public static class Landing
{
    // The limits of the view for a whole room: down, then across (first, last); how far apart the two are.
    private const int BoundsY = 0x602, BoundsX = 0x60a, Last = 4, Wide = 0x100, Tall = 0x110, Page = 512, Whole = 2;
    private const int Enters = 6, Play = 7, Closes = 0x0f, Opens = 0x10, Falls = 0x11;

    /// <summary>After a game frame.</summary>
    public static void After(IEnumerable<FloorMap> maps)
    {
        var m = Game.Memory;
        int room = m.dungeon_room_index;
        if (m.player_is_indoors == 0 || room < 0x2000 || !(m.main_module_index is Enters or Closes or Opens or Falls || m.main_module_index == Play && m.submodule_index != 0))
            return;
        var map = maps.FirstOrDefault(x => x.Original(room) >= 0);
        if (map == null)
            return;
        int x = m.Word(BoundsX), y = m.Word(BoundsY), column = room & 15, row = room >> 4 & 15;
        // (Still those of the room he comes from, or the floor's. An entrance may give less than the whole room.)
        if ((x / Page & 15) != column || (y / Page & 15) != row || m.Word(BoundsX + Last) / Page != x / Page || m.Word(BoundsY + Last) / Page != y / Page)
            return;
        x = (x / Page - column + map.Column) * Page;
        y = (y / Page - row + map.Row) * Page;
        m.SetWord(BoundsX, (ushort)x);
        m.SetWord(BoundsY, (ushort)y);
        m.SetWord(BoundsX + Last, (ushort)(x + (map.Width - 1) * Page + Wide));
        m.SetWord(BoundsY + Last, (ushort)(y + (map.Height - 1) * Page + Tall));
        m.quadrant_fullsize_x = m.quadrant_fullsize_y = Whole;
    }
}
