using System.Collections;
using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Out of a joined floor by spiral stairs. The engine keeps the floor whole until the next room is loaded, in the dark, but these stairs name
/// that room at their first step: it took Link for gone, went back to the one room, and the wide picture jumped aside in full light. So
/// the next room passes for one of the floor's until the screen is dark.
/// </summary>
public sealed class Leaving
{
    // The stairs, and their step with the screen dark, before Link is put into the next room.
    private const int Play = 7, Stairs = 0x0e, Dark = 3;

    private readonly PropertyInfo _active;
    // What the engine has joined, by room.
    private readonly IDictionary _joined;
    private object _floor, _own;
    private int _next = -1;

    public Leaving()
    {
        // (Not in the modding API. Without it the picture jumps as before.)
        const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var big = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetType("Triforge.ZeldaGame.RoomStore") != null)?
            .GetTypes().FirstOrDefault(t => t.Name == "DungBigRoom");
        _active = big?.GetProperty("Active", Any);
        _joined = big?.GetField("s_defs", Any)?.GetValue(null) as IDictionary;
    }

    /// <summary>For a state: the room passed off, and one of the floor it passes for.</summary>
    public int[] Save()
    {
        if (_floor == null || _joined == null)
            return Array.Empty<int>();
        foreach (DictionaryEntry e in _joined)
            if ((int)e.Key != _next && e.Value.Equals(_floor))
                return new[] { _next, (int)e.Key };
        return Array.Empty<int>();
    }

    /// <summary>As it was when the state was saved.</summary>
    public void Restore(int[] saved)
    {
        Clear();
        _floor = null;
        if (_joined == null || saved is not { Length: 2 } || !_joined.Contains(saved[1]))
            return;
        _floor = _joined[saved[1]];
        if (saved[0] < 0)
            return;
        _own = _joined.Contains(saved[0]) ? _joined[saved[0]] : null;
        _joined[_next = saved[0]] = _floor;
    }

    /// <summary>After a game frame.</summary>
    public void After()
    {
        if (_active == null || _joined == null)
            return;
        var m = Game.Memory;
        int room = m.dungeon_room_index;
        bool whole = m.player_is_indoors != 0 && _active.GetValue(null) is true;
        bool fades = m.submodule_index == Stairs && m.subsubmodule_index < Dark;
        if (!whole || m.main_module_index != Play || !fades || _next != room)
            Clear();
        if (!whole || m.main_module_index != Play)
            _floor = null;
        else if (m.submodule_index == 0)
            _floor = _joined.Contains(room) ? _joined[room] : null;
        else if (fades && _floor != null && _next < 0 && !(_joined.Contains(room) && _joined[room].Equals(_floor)))
        {
            _own = _joined.Contains(room) ? _joined[room] : null;
            _joined[_next = room] = _floor;
        }
    }

    /// <summary>The next room is itself again: the screen is dark, or the game is at another place.</summary>
    public void Clear()
    {
        if (_next < 0)
            return;
        if (_own != null)
            _joined[_next] = _own;
        else
            _joined.Remove(_next);
        _next = -1;
    }
}
