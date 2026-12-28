using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// At the end of a spiral staircase the game makes the tile behaviors of the room's first two rows anew from its tiles alone, so
/// a doorway in the north is wall there again. In the game Link is in the next room before he comes to them; on a joined floor
/// he walks over them.
/// </summary>
public static class Passages
{
    private const int Side = 64, Rows = 2, Door = 4, First = 0x80, Last = 0x8f;

    /// <summary>The room the game has at hand, as Link comes to it: its open doorways in the north go on to its edge.</summary>
    public static void Mend(Action<string> log)
    {
        var tiles = Game.Memory.dung_bg2_attr_table;
        for (int x = 0; x < Side; x++)
        {
            // Rows two to four are a doorway's as well: wall in a shut one. In some the first two of them are a line that takes Link
            // from one dungeon to another.
            byte way = tiles[Rows * Side + x] > Last ? tiles[Door * Side + x] : tiles[Rows * Side + x];
            if (way is < First or > Last || Enumerable.Range(Rows, Door - Rows + 1).Any(row => tiles[row * Side + x] < First))
                continue;
            for (int row = 0; row < Rows; row++)
                if (tiles[row * Side + x] != way)
                {
                    tiles[row * Side + x] = way;
                    log($"way north of {Game.Memory.dungeon_room_index:x} open again at {x},{row}");
                }
        }
    }
}
