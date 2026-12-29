using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The game has one block of the cane of Somaria, and says to the room Link is in whether a switch is under it. On a joined floor the
/// block can be in another room, where it holds that room's switch and no other's; in Link's it stays though the camera leaves it behind. The same goes for the two looks of the star tiles,
/// which change with each room's own.
/// </summary>
public sealed class OwnSwitches : Behavior
{
    private const int Side = 512, Weapons = 10, Width = 256, Height = 224, Half = 8, Covered = 4;
    // The tags of rooms with star tiles, and the holes each begins with; the next number is the other set.
    private static readonly Dictionary<int, int> FirstHoles = new() { [0x21] = 1, [0x23] = 3, [0x34] = 6, [0x35] = 8, [0x36] = 10, [0x37] = 12, [0x39] = 14, [0x3a] = 16 };
    // It puts the star tiles' look into the picture; the modding API does not have it.
    private static readonly MethodInfo ShowStars = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.LoadGfx")).FirstOrDefault(t => t != null)
        ?.GetMethod("Dungeon_RestoreStarTileChr", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);

    private int _room = -1, _ox, _oy;
    private FloorMap _map;

    public static OwnSwitches Install()
    {
        var own = new OwnSwitches();
        Game.Ancillas[AncillaId.SomariaBlock].Behavior = own;
        return own;
    }

    public override void Update(Actor actor)
    {
        var m = Game.Memory;
        byte pressed = m.dung_flag_somaria_block_switch;
        bool here = _map == null || IsHere(actor.X, actor.Y);
        int slot = ((Ancilla)actor).Slot, x = actor.X, y = actor.Y;
        actor.RunOriginal();
        if (here && _map != null && m.ancilla_type[slot] == 0 && IsPast(x, y))
        {
            m.ancilla_type[slot] = (byte)AncillaId.SomariaBlock;
            if (m.ancilla_arr24[slot] == Covered)
                m.dung_flag_somaria_block_switch = 1;
        }
        if (!here)
            m.dung_flag_somaria_block_switch = pressed;
    }

    // The game takes a block away that is off the console's picture. Its camera stops at the room's walls, where this one goes on with
    // Link: a block at the other side of the same place is still there.
    private static bool IsPast(int x, int y)
    {
        var m = Game.Memory;
        int left = x - m.BG2HOFS_copy2, top = y - m.BG2VOFS_copy2;
        return (left < Half || left > Width - Half || top < Half || top > Height - Half) && Math.Abs(x - Game.Link.X) < Width && Math.Abs(y - Game.Link.Y) < Width;
    }

    /// <summary>Before a game frame of play, on a joined floor. <paramref name="room"/>: the one the game has loaded.</summary>
    public void Step(FloorMap map, int room, int originX, int originY)
    {
        (_map, _ox, _oy) = (map, originX, originY);
        var rules = map.Rules[room];
        var m = Game.Memory;
        // The block went while Link was in another room: nothing is on the switch.
        if (m.dung_flag_somaria_block_switch != 0 && !Enumerable.Range(0, Weapons).Any(i => m.ancilla_type[i] == (byte)AncillaId.SomariaBlock
                && IsHere(m.ancilla_x_lo[i] | m.ancilla_x_hi[i] << 8, m.ancilla_y_lo[i] | m.ancilla_y_hi[i] << 8)))
            m.dung_flag_somaria_block_switch = 0;
        if (_room == room)
            return;
        _room = room;
        if (!FirstHoles.TryGetValue(rules.Tag1, out int first) && !FirstHoles.TryGetValue(rules.Tag2, out first) || ShowStars == null)
            return;
        byte look = (byte)(m.dung_overlay_to_load == first + 1 ? 1 : 0);
        if (m.byte_7E04BC == look)
            return;
        m.byte_7E04BC = look;
        ShowStars.Invoke(null, null);
    }

    /// <summary>The room has star tiles, which change where its holes are.</summary>
    public static bool HasStars(RoomRules rules) => FirstHoles.ContainsKey(rules.Tag1) || FirstHoles.ContainsKey(rules.Tag2);

    /// <summary>Link left the floor.</summary>
    public void Forget() => (_map, _room) = (null, -1);

    private bool IsHere(int x, int y)
    {
        int room = Game.Memory.dungeon_room_index;
        x -= _ox + _map.RoomX(room);
        y -= _oy + _map.RoomY(room);
        return x is >= 0 and < Side && y is >= 0 and < Side;
    }
}
