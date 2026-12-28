using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Where Link is put back after a pit or deep water: just inside the last doorway he came through. The game keeps that place as he
/// comes into a room, and he comes into a joined floor only once.
/// </summary>
public sealed class Doorstep
{
    private const int Walks = 0, Dashes = 17, BoundsY = 0x600, BoundsX = 0x608, Last = 4;

    private bool _through;

    public void Clear() => _through = false;

    /// <summary>Before a game frame in which he can walk.</summary>
    public void Step(bool inDoorway)
    {
        var m = Game.Memory;
        if (inDoorway)
        {
            _through = true;
            return;
        }
        // On his own feet: not as something throws him back, and not over the edge already.
        if (!_through || m.link_player_handler_state is not (Walks or Dashes) || m.link_auxiliary_state != 0 || m.link_incapacitated_timer != 0 || Game.Link.Z > 0)
            return;
        _through = false;
        (m.link_x_coord_cached, m.link_y_coord_cached) = (m.link_x_coord, m.link_y_coord);
        (m.BG2HOFS_copy2_cached, m.BG2VOFS_copy2_cached) = (m.BG2HOFS_copy2, m.BG2VOFS_copy2);
        (m.room_scroll_vars_y_vofs1_cached, m.room_scroll_vars_y_vofs2_cached) = (m.Word(BoundsY), m.Word(BoundsY + Last));
        (m.room_scroll_vars_x_vofs1_cached, m.room_scroll_vars_x_vofs2_cached) = (m.Word(BoundsX), m.Word(BoundsX + Last));
        (m.up_down_scroll_target_cached, m.up_down_scroll_target_end_cached) = (m.up_down_scroll_target, m.up_down_scroll_target_end);
        (m.left_right_scroll_target_cached, m.left_right_scroll_target_end_cached) = (m.left_right_scroll_target, m.left_right_scroll_target_end);
        (m.camera_x_coord_scroll_low_cached, m.camera_y_coord_scroll_low_cached) = (m.camera_x_coord_scroll_low, m.camera_y_coord_scroll_low);
        (m.quadrant_fullsize_x_cached, m.quadrant_fullsize_y_cached) = (m.quadrant_fullsize_x, m.quadrant_fullsize_y);
        (m.link_quadrant_x_cached, m.link_quadrant_y_cached) = (m.link_quadrant_x, m.link_quadrant_y);
        (m.link_is_on_lower_level_cached, m.link_is_on_lower_level_mirror_cached) = (m.link_is_on_lower_level, m.link_is_on_lower_level_mirror);
        (m.link_direction_facing_cached, m.is_standing_in_doorway_cahed, m.dung_cur_floor_cached) = (m.link_direction_facing, 0, m.dung_cur_floor);
    }
}
