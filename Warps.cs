using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The teleporters of a joined floor. The game first has the view slide into the teleporter's own room, a little each time Link pushes on,
/// and puts him back off it meanwhile: he starts at once here, and the view goes into that room when the picture is dark.
/// </summary>
public sealed class Warps
{
    private const int Play = 7, Teleport = 21, Dark = 2, Slide = 4, RoomSize = 512, Page = 256, Low = 0x110, Whirr = 0x33;

    // What was done in the room he leaves is kept.
    private static readonly MethodInfo Keep = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.Dungeon")).FirstOrDefault(t => t != null)
        ?.GetMethod("Dungeon_FlagRoomData_Quadrants", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, Type.EmptyTypes);

    private (int Left, int Top)? _from;
    private (int X, int Y, int ViewX, int ViewY) _last;

    /// <summary>After a game frame, before all else.</summary>
    public void After(FloorMap map, int originX, int originY)
    {
        var m = Game.Memory;
        if (m.main_module_index != Play || m.submodule_index is not (0 or Teleport))
            _from = null;
        else if (m.submodule_index == 0)
            _from = map != null && Keep != null && IsHeld(m, _last) ? Start(m, map, originX, originY) : null;
        else if (_from is var (left, top) && m.subsubmodule_index >= Dark)
        {
            Exits.Move(m, Inside(m.BG2HOFS_copy2, left, Page), Inside(m.BG2VOFS_copy2, top, Low));
            _from = null;
        }
        _last = (m.link_x_coord, m.link_y_coord, m.BG2HOFS_copy2, m.BG2VOFS_copy2);
    }

    // On a teleporter, held where he was while the view slid.
    private static bool IsHeld(GameMemory m, (int X, int Y, int ViewX, int ViewY) last)
    {
        const int Tile = 0x10;
        return (m.tiledetect_thick_grass & Tile) != 0 && m.countdown_for_blink == 0 && m.link_auxiliary_state == 0
            && (m.link_x_coord, m.link_y_coord) == (last.X, last.Y) && (m.BG2HOFS_copy2, m.BG2VOFS_copy2) != (last.ViewX, last.ViewY);
    }

    private (int, int)? Start(GameMemory m, FloorMap map, int originX, int originY)
    {
        int room = map.Original(m.dungeon_room_index);
        if (room < 0)
            return null;
        int left = originX + map.RoomX(room), top = originY + map.RoomY(room), x = Game.Link.X + 8 - left, y = Game.Link.Y + 12 - top;
        if (x is < 0 or >= RoomSize || y is < 0 or >= RoomSize)
            return null;
        // (Only that slide: the view also moves by itself for a while after he comes out on one.)
        int slideX = Math.Clamp(Inside(_last.ViewX, left, Page) - _last.ViewX, -Slide, Slide), slideY = Math.Clamp(Inside(_last.ViewY, top, Low) - _last.ViewY, -Slide, Slide);
        if (m.BG2HOFS_copy2 != _last.ViewX + slideX || m.BG2VOFS_copy2 != _last.ViewY + slideY)
            return null;
        Exits.Move(m, _last.ViewX, _last.ViewY);
        Keep.Invoke(null, null);
        m.sound_effect_1 = Whirr;
        m.link_speed_setting = 0;
        m.submodule_index = Teleport;
        m.dungeon_room_index_prev = (ushort)(m.dungeon_room_index_prev & 0xff00 | m.dungeon_room_index & 0xff);
        // (Which floor that room is on, Ways knows.)
        m.dungeon_room_index = (ushort)(m.dungeon_room_index & 0xff00 | m.Get_dung_hdr_travel_destinations(0));
        m.link_is_on_lower_level_mirror = (byte)(m.dung_hdr_hole_teleporter_plane >= 1 ? 1 : 0);
        m.link_is_on_lower_level = (byte)(m.dung_hdr_hole_teleporter_plane >= 2 ? 1 : 0);
        return (left, top);
    }

    private static int Inside(int view, int from, int size) => Math.Clamp(view, from, from + size);
}
