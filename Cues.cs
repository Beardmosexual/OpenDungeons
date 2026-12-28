using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Agahnim's scene with Zelda on the altar starts once the game has him on its screen. In a wide picture all of a room is awake
/// as soon as Link is in it, so it would start at the door, far from them. Here it waits for its place on the screen again.
/// </summary>
public static class Cues
{
    private const int Play = 7, Agahnim = 0xc1, Altar = 0x30, Speaker = 0, Waiting = 0, Pause = 64;
    // How far past the edges of its screen the game has things awake.
    private const int Edge = 0x40, Awake = 0x170;

    /// <summary>Before a game frame.</summary>
    public static void Before()
    {
        var m = Game.Memory;
        if (Hack.On || m.main_module_index != Play || m.dungeon_room_index != Altar || m.player_is_indoors == 0)
            return;
        foreach (var s in Game.Actors.Sprites)
            if ((int)s.GameType == Agahnim && s.VarA == Speaker && s.AiState == Waiting && s.VarC == 0 && s.State == SpriteState.Active
                && !(IsNear(s.X - m.BG2HOFS_copy2) && IsNear(s.Y - m.BG2VOFS_copy2)))
                s.Timer = Pause;
    }

    private static bool IsNear(int at) => at >= -Edge && at < Awake - Edge;
}
