using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The sounds of a puzzle solved and of shutters, as the mod has the game move shutters only to have a room seen or to make way. The game has handed
/// a frame's sounds over by the time the mod gets to them, so it is taken back from there: not in the modding API.
/// </summary>
public static class Hush
{
    private const int Port = 3, Solved = 0x1b, Opens = 0x15, Shuts = 0x16, Effect = 0x3f, Kept = 0xf;
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private static readonly Type Audio = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.Audio")).FirstOrDefault(t => t != null);
    private static readonly byte[] Now = Audio?.GetField("g_apu_write", Any)?.GetValue(null) as byte[];
    private static readonly byte[][] Handed = Audio?.GetField("g_apu_write_ents", Any)?.GetValue(null) as byte[][];
    private static readonly FieldInfo Next = Audio?.GetField("g_apu_write_ent_pos", Any);
    private static readonly MethodInfo Lock = Audio?.GetMethod("ZeldaApuLock", Any), Unlock = Audio?.GetMethod("ZeldaApuUnlock", Any);

    /// <summary>After a game frame: its sound of a puzzle solved, or of shutters that move, is not heard.</summary>
    public static void Shutters()
    {
        Game.Memory.sound_effect_2 = 0;
        if (Now == null || Handed == null || Lock == null || Unlock == null || Next?.GetValue(null) is not byte next || !Ours(Now[Port]))
            return;
        Lock.Invoke(null, null);
        try
        {
            Now[Port] = 0;
            var last = Handed[(byte)(next - 1) & Kept];
            if (Ours(last[Port]))
                last[Port] = 0;
        }
        finally
        {
            Unlock.Invoke(null, null);
        }
    }

    private static bool Ours(byte sound) => (sound & Effect) is Solved or Opens or Shuts;
}
