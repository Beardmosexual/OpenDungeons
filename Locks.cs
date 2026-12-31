using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// A lock between two rooms has a face in each. The game opens the one Link is at and, as the next room loads, the other;
/// joined rooms are loaded already, and what is past a shut face is wall. So the mod opens it: the game only changes the doors
/// of the room it has at hand, the one Link is in, so for one frame he is.
/// </summary>
public sealed class Locks
{
    private const int Tries = 3, Pause = 30;

    private readonly Action<string> _log;
    private (Doorway Way, int Room)? _asked;
    private (ushort X, ushort Y, byte Held, byte Doorway)? _from;
    private int _wait, _tries;
    // The faces seen to be open, each by its way and room, since he came to the floor; how often one was opened that did not stay so.
    private readonly HashSet<string> _done = new();
    private readonly Dictionary<string, int> _opens = new();
    private bool _quick;

    public Locks(Action<string> log) => _log = log;

    public void Clear()
    {
        (_asked, _from, _wait, _tries, _quick) = (null, null, 0, 0, false);
        _done.Clear();
        _opens.Clear();
    }

    /// <summary>What is looked at already and what is under way, for a state.</summary>
    public string[] Save(FloorMap map) => new[] { $"{(_asked is { } a ? map.Doorways.IndexOf(a.Way) : -1)},{_asked?.Room ?? 0},{_wait},{_tries},{(_quick ? 1 : 0)}" }
        .Concat(_done).Concat(_opens.Select(o => $"{o.Key}={o.Value}")).ToArray();

    public void Restore(FloorMap map, string[] saved)
    {
        Clear();
        if (map == null || saved is not { Length: > 0 })
            return;
        int[] now = saved[0].Split(',').Select(int.Parse).ToArray();
        if (now.Length != 5 || now[0] >= map.Doorways.Count)
            return;
        (_asked, _wait, _tries, _quick) = (now[0] < 0 ? null : (map.Doorways[now[0]], now[1]), now[2], now[3], now[4] != 0);
        foreach (string s in saved.Skip(1))
            if (s.IndexOf('=') is >= 0 and var at)
                _opens[s[..at]] = int.Parse(s[(at + 1)..]);
            else
                _done.Add(s);
    }

    public static string Key(FloorMap map, Doorway way, int room) => $"{Progress.Key(map, way)}/{room:x}";

    /// <summary>
    /// Before a game frame with Link in control. True: a door is opening, or the game is about to look at the other room.
    /// </summary>
    public bool Step(FloorMap map, int room, Zone zone, int originX, int originY, HashSet<string> opened)
    {
        if (_asked is { } asked)
        {
            _asked = null;
            if (asked.Room == room)
            {
                _tries = 0;
                return Match(map, room, asked.Way);
            }
            if (++_tries >= Tries)
                (_tries, _wait) = (0, Pause * 10);   // the game keeps to the other room for now
            return false;
        }
        if (_wait > 0)
        {
            _wait--;
            return false;
        }
        if (zone == null || zone.Room != room)
            return false;
        foreach (var way in map.Doorways)
        {
            int other = way.Other(zone.Index);
            if (!way.Lock || !way.Outer || other < 0 || !opened.Contains(Progress.Key(map, way)))
                continue;
            if (!_done.Contains(Key(map, way, room)) && Match(map, room, way))
                return true;
            int next = map.Zones[other].Room;
            if (_done.Contains(Key(map, way, next)) || !IsIdle())
                continue;
            Look(map, way, other, next, originX, originY);
            return true;
        }
        return false;
    }

    /// <summary>After a game frame, first of all: Link is back where he was.</summary>
    public void Back()
    {
        var m = Game.Memory;
        if (_from is { } from)
        {
            (m.link_x_coord, m.link_y_coord, m.flag_is_link_immobilized, m.is_standing_in_doorway) = (from.X, from.Y, from.Held, from.Doorway);
            _from = null;
        }
        if (!_quick)
            return;
        if (m.submodule_index != 4)
        {
            _quick = false;
            return;
        }
        // The door changes at step 12 and the game goes on at step 16.
        m.door_animation_step_indicator = (ushort)(m.door_animation_step_indicator < 12 ? 11 : 15);
        m.sound_effect_2 = 0;
    }

    private static bool IsIdle()
    {
        var m = Game.Memory;
        return m.link_player_handler_state == 0 && m.link_auxiliary_state == 0 && m.link_incapacitated_timer == 0 && m.button_mask_b_y == 0
            && m.flag_is_link_immobilized == 0 && Game.Link.Z <= 0;
    }

    // Link put in the doorway on the other room's side for the frame to come, held still.
    private void Look(FloorMap map, Doorway way, int zone, int room, int originX, int originY)
    {
        var m = Game.Memory;
        _asked = (way, room);
        _from = (m.link_x_coord, m.link_y_coord, m.flag_is_link_immobilized, m.is_standing_in_doorway);
        int into = zone == way.A ? -20 : 20;
        m.link_x_coord = (ushort)(originX + way.X + (way.Vertical ? 0 : into) - 8);
        m.link_y_coord = (ushort)(originY + way.Y + (way.Vertical ? into : 0) - 12);
        m.link_x_vel = m.link_y_vel = m.link_direction = 0;
        m.flag_is_link_immobilized = 1;
        m.is_standing_in_doorway = (byte)(way.Vertical ? 1 : 2);
    }

    // The loaded room's face of a lock that is open: opened too if it is not. True: it is opening.
    private bool Match(FloorMap map, int room, Doorway way)
    {
        var m = Game.Memory;
        bool opening = false;
        foreach (var (slot, at) in Doors.Locks(map, room, way))
        {
            int type = m.Get_door_type_and_slot(slot) & 0xfe;
            if (!Doors.IsDown(slot) || type is not (0x1c or 0x1e) && !FloorMap.IsCracked(type))
                continue;
            m.dung_cur_door_pos = (ushort)((at >> 1) + 65);
            m.door_animation_step_indicator = 0;
            m.submodule_index = (byte)(FloorMap.IsCracked(type) ? 9 : 4);
            _quick = opening = true;
            _log($"other side {room:x} slot {slot}");
            break;
        }
        // Looked at again if it was not: the game may be stopped on the way.
        string key = Key(map, way, room);
        if (!opening || (_opens[key] = _opens.GetValueOrDefault(key) + 1) >= Tries)
            _done.Add(key);
        return opening;
    }
}
