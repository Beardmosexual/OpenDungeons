using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The blue and orange blocks that a crystal switch raises and lowers. When a floor loads while they are turned, Triforge turns those
/// of its rooms again with each further room it loads: half of them then stop Link where they look lowered, or the other way round.
/// </summary>
public sealed class Pegs
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    // In a room's memory: its tiles, both layers, and how each behaves.
    private const int Tiles = 0x2000, Kinds = 0x12000, Count = 0x2000, Peg = 0x66;

    // Every room of the floor as it is kept while Link is in another one.
    private static readonly FieldInfo Kept = AppDomain.CurrentDomain.GetAssemblies()
        .Select(a => a.GetType("Triforge.ZeldaGame.DungBigRoom")).FirstOrDefault(t => t != null)?.GetField("s_ram", Any);

    /// <summary>The memory of each room of the floor, row by row; that of the room Link is in is not up to date.</summary>
    internal static byte[][] Rooms => Kept?.GetValue(null) as byte[][];

    private int _room = -1;

    /// <summary>The floor is left, another moment of the game was loaded, or a switch turns them.</summary>
    public void Forget() => _room = -1;

    /// <summary>With Link on a joined floor in <paramref name="room"/>, while nothing turns them.</summary>
    public void Step(int room)
    {
        if (room == _room)
            return;
        _room = room;
        var m = Game.Memory;
        int turned = m.orange_blue_barrier_state != 0 ? 1 : 0;
        for (int i = 0; i < Count; i++)
            if (IsPeg(m.dung_bg2_attr_table[i]) && Painter.Behavior(i < Painter.Level ? m.Get_dung_bg2(i) : m.Get_dung_bg1(i - Painter.Level)) is var kind && IsPeg(kind))
                m.dung_bg2_attr_table[i] = (byte)(kind ^ turned);
        if (Rooms is not { } rooms)
            return;
        foreach (var memory in rooms)
            for (int i = 0; memory != null && i < Count; i++)
                if (IsPeg(memory[Kinds + i]) && Painter.Behavior(BitConverter.ToUInt16(memory, Tiles + i * 2)) is var kind && IsPeg(kind))
                    memory[Kinds + i] = (byte)(kind ^ turned);
    }

    private static bool IsPeg(byte kind) => (kind & ~1) == Peg;
}
