using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The sound of a puzzle solved, as the mod has the game open shutters only to have a room seen or to make way. The game has handed
/// a frame's sounds over by the time the mod gets to them, so it is taken back from there: not in the modding API.
/// </summary>
public static class Hush
{
    private const int Port = 3, Solved = 0x1b, Effect = 0x3f, Kept = 0xf;
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly Type Audio = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.Audio")).FirstOrDefault(t => t != null);
    private static readonly byte[] Now = Audio?.GetField("g_apu_write", Any)?.GetValue(null) as byte[];
    private static readonly byte[][] Handed = Audio?.GetField("g_apu_write_ents", Any)?.GetValue(null) as byte[][];
    private static readonly FieldInfo Next = Audio?.GetField("g_apu_write_ent_pos", Any);
    private static readonly MethodInfo Lock = Audio?.GetMethod("ZeldaApuLock", Any), Unlock = Audio?.GetMethod("ZeldaApuUnlock", Any);

    /// <summary>After a game frame: its sound of a puzzle solved is not heard.</summary>
    public static void Puzzle()
    {
        Game.Memory.sound_effect_2 = 0;
        if (Now == null || Handed == null || Lock == null || Unlock == null || Next?.GetValue(null) is not byte next || (Now[Port] & Effect) != Solved)
            return;
        Lock.Invoke(null, null);
        try
        {
            Now[Port] = 0;
            var last = Handed[(byte)(next - 1) & Kept];
            if ((last[Port] & Effect) == Solved)
                last[Port] = 0;
        }
        finally
        {
            Unlock.Invoke(null, null);
        }
    }
}
