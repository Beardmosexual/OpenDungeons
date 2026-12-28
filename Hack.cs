using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Parallel Worlds, a hack that is a game of its own: its rooms have the game's numbers and are other places. What this mod knows of a
/// room by its number is not used there, only what is read from the room itself.
/// </summary>
public static class Hack
{
    private const string Name = "pw";

    // What its code does by a room's number, that a copy with another number would go without: the music of its tower's top (87, a7, b4),
    // the tiles of a room once it is dark (0b).
    private static readonly HashSet<int> Own = new() { 0x0b, 0x87, 0xa7, 0xb4 };

    // Moldorm, the Armos knights, the Lanmolas, Agahnim, Mothula, Arrghus, the Helmasaur King, Kholdstare, Vitreous, Trinexx, Blind, Ganon.
    private static readonly HashSet<int> Bosses = new() { 0x09, 0x53, 0x54, 0x7a, 0x88, 0x8c, 0x92, 0xa2, 0xbd, 0xcb, 0xce, 0xd6 };

    // From here on it is one of the game's makers of sprites, which have numbers of their own.
    private const int Maker = 0xe0;

    private static bool? s_on;

    /// <summary>It is the game played.</summary>
    public static bool On => s_on ??= Game.Edition.Code == Name || Game.Edition.Language == Name;

    /// <summary>A room of it that stays as it is.</summary>
    public static bool StaysApart(int room, RoomDefinition d) => Own.Contains(room) || HoldsBoss(d);

    /// <summary>A boss is among what a room starts with.</summary>
    public static bool HoldsBoss(RoomDefinition d) => d.Sprites.Any(s => s.B1 < Maker && Bosses.Contains(s.Type));
}
