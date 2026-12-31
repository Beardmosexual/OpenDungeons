using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// A floor that is only seen as it flashes red, in Parallel Worlds: with "No screen flashes" the game never lights it, and all of the room
/// is black. It glows up softly and fades again instead, as often as the game would flash it.
/// </summary>
public sealed class RedFloor
{
    private const int Round = 128, Up = 10, Stay = 8, Down = 16, Parts = 4, Dungeon = 7, Flashes = 5, AgahnimsLast = 0x0d;
    private static readonly int[] Starts = { 0, 44 };
    // The colors the game flashes, and where they are among all colors.
    private static readonly (int At, ushort Lit)[] Colors = { (0x6d, 0x1d59), (0x6e, 0x25ff), (0x77, 0x1a), (0x6f, 0x1a) };

    private readonly Func<int, int> _original;
    private bool _lit;

    /// <summary><paramref name="original"/>: the game's room a number stands for.</summary>
    public RedFloor(Func<int, int> original) => _original = original;

    /// <summary>After a game frame.</summary>
    public void After()
    {
        var m = Game.Memory;
        // (A room comes in or goes, or a menu is open: the colors are the game's.)
        if (m.main_module_index == Dungeon && m.submodule_index != 0 || m.main_module_index != Dungeon && m.player_is_indoors != 0)
            return;
        bool here = m.main_module_index == Dungeon && Game.Rules.World.NoFlashes && m.dung_hdr_collision_2 == Flashes
            && (Hack.On || _original(m.dungeon_room_index) != AgahnimsLast);
        if (!here && !_lit)
            return;
        // (Every frame there: a saved state may come from the middle of a glow.)
        _lit = here;
        float much = here ? Much(m.frame_counter % Round) : 0;
        if (m.main_module_index != Dungeon)
            return;
        foreach (var (at, lit) in Colors)
            m.Set_main_palette_buffer(at, Between(m.Get_aux_palette_buffer(at == 0x77 ? 0x6f : at), lit, much));
        m.flag_update_cgram_in_nmi = 1;
    }

    private static float Much(int at)
    {
        foreach (int start in Starts)
        {
            int t = at - start;
            if (t is > 0 and < Up + Stay + Down)
                return Math.Min(1, Math.Min(t / (float)Up, (Up + Stay + Down - t) / (float)Down)) * (Parts - 1) / Parts;
        }
        return 0;
    }

    private static ushort Between(int from, int to, float much)
    {
        int Part(int shift) => (int)MathF.Round((from >> shift & 31) + ((to >> shift & 31) - (from >> shift & 31)) * much) << shift;
        return (ushort)(Part(0) | Part(5) | Part(10));
    }
}
