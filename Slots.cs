using System.Collections;
using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The game's own sixteen places for sprites. What comes up as Link plays goes there (a pot he lifts, what an enemy drops), so
/// some must stay free: with none he cannot lift a thing. A joined floor has the enemies of several rooms, and those of the
/// rooms he is not in can wait in the places past them.
/// </summary>
public static class Slots
{
    public const int Game = 16;
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
    private const string Table = "Triforge.ZeldaGame.ExtSpriteSlots";

    // Every array the engine has a value a sprite in, which the modding API does not have: without them nothing is moved.
    private static readonly Type Extra = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(Table)).FirstOrDefault(t => t != null);
    private static readonly IEnumerable Bytes = Extra?.GetField("s_bytes", Any)?.GetValue(null) as IEnumerable, Words = Extra?.GetField("s_words", Any)?.GetValue(null) as IEnumerable;
    private static readonly object IsGame = Extra?.GetField("IsGame", Any)?.GetValue(null);

    // Since Triforge 1.0.6 the engine also keeps the room of each sprite and each spawner of a joined floor, and has a spawner work
    // only while Link is in its room: it is told where the mod puts them.
    private static readonly Type Rooms = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.DungBigRoom")).FirstOrDefault(t => t != null);
    private static readonly int[] SpawnerRooms = Rooms?.GetField("s_overlordRoom", Any)?.GetValue(null) as int[];
    private static readonly MethodInfo Swapped = Rooms?.GetMethod("SlotsSwapped", Any, new[] { typeof(int), typeof(int) });

    private static readonly PropertyInfo Last = Extra?.GetProperty("Last", Any);

    /// <summary>How many places there are now, the game's and the extra ones.</summary>
    public static int All => Last?.GetValue(null) is int last ? last + 1 : Game;

    public static bool CanMove => Bytes != null && Words != null && IsGame != null;

    public static int Free() => Enumerable.Range(0, Game).Count(i => Triforge.Api.Game.Memory.sprite_state[i] == 0);

    /// <summary>All of a sprite to another place, which has been made ready for one of the game's; its own is free then.</summary>
    public static void Move(int from, int to)
    {
        foreach (var array in Bytes.Cast<object>().Concat(Words.Cast<object>()))
        {
            var item = array.GetType().GetProperty("Item");
            // (It says which places hold the game's own sprites, and the new one does.)
            if (array != IsGame)
                item.SetValue(array, item.GetValue(array, new object[] { from }), new object[] { to });
        }
        Triforge.Api.Game.Memory.sprite_state[from] = 0;
        Swapped?.Invoke(null, new object[] { from, to });
    }

    /// <summary>The room (a joined floor's copy) of the spawner in a place of the game's.</summary>
    public static void SpawnerIn(int place, int room)
    {
        if (SpawnerRooms != null && place < SpawnerRooms.Length)
            SpawnerRooms[place] = room;
    }
}
