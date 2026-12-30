using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>Finds where the floor goes on from one room into the next with no door there, from what the two rooms' own tiles do.</summary>
public static class Openings
{
    private const int GameRooms = 0x128, Side = 64, Deep = 4, Narrowest = 4;

    // (An older Triforge has no such drawing: none are found there.)
    private static readonly MethodInfo Drawing = typeof(GraphicsRegistry).GetMethod("RoomDrawing", new[] { typeof(RoomId) });

    // What each tile does, as the game sets it at its start: a mod comes before that, when all are floor still.
    private static readonly MethodInfo Tiles = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.Misc")).FirstOrDefault(t => t != null)
        ?.GetMethod("Init_LoadDefaultTileAttr", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, Type.EmptyTypes);

    /// <summary>All between two of the game's rooms side by side, on their main level.</summary>
    public static Floors.Gap[] Find()
    {
        if (Drawing == null || Tiles == null)
            return Array.Empty<Floors.Gap>();
        if (Enumerable.Range(0, 0x140).All(i => Game.Memory.Get_attributes_for_tile(i) == 0))
            Tiles.Invoke(null, null);
        var behavior = Drawing.ReturnType.GetMethod("BehaviorAt");
        var floors = new bool[GameRooms][];
        var at = new object[2];
        for (int r = 0; r < GameRooms; r++)
        {
            floors[r] = new bool[Side * Side];
            // (A place with nothing in it is all floor to the game.)
            if (Floors.Now(r).Objects.Sum(l => l.Count) == 0)
                continue;
            object room;
            try
            {
                room = Drawing.Invoke(Game.Graphics, new object[] { (RoomId)r });
            }
            catch (TargetInvocationException)
            {
                // (A hack's room the game can't draw: nothing is said of it.)
                continue;
            }
            for (int i = 0; i < Side * Side; i++)
            {
                int x = i % Side, y = i / Side;
                if (x is >= Deep and < Side - Deep && y is >= Deep and < Side - Deep)
                    continue;
                (at[0], at[1]) = (x, y);
                floors[r][i] = Exits.IsFloor(Convert.ToByte(behavior.Invoke(room, at)));
            }
        }
        var found = new List<Floors.Gap>();
        for (int r = 0; r < GameRooms; r++)
            foreach (int side in new[] { 1, 3 })
            {
                bool down = side == 1;
                int past = r + (down ? 16 : 1);
                if (past >= GameRooms || past >> 8 != r >> 8 || !down && (r & 15) == 15)
                    continue;
                bool Open(int along)
                {
                    for (int k = 0; k < Deep; k++)
                    {
                        int near = Side - 1 - k;
                        if (!(down ? floors[r][near * Side + along] && floors[past][k * Side + along] : floors[r][along * Side + near] && floors[past][along * Side + k]))
                            return false;
                    }
                    return true;
                }
                int from = -1;
                for (int i = 0; i <= Side; i++)
                {
                    bool open = i < Side && Open(i);
                    if (open && from < 0)
                        from = i;
                    if (open || from < 0)
                        continue;
                    if (i - from >= Narrowest)
                        found.Add(new Floors.Gap(r, side, from, i - 1));
                    from = -1;
                }
            }
        return found.ToArray();
    }
}
