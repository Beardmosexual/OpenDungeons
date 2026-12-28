using System.Collections;
using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The blocks to push in the joined rooms. The game fills its list of them as Link comes into a dungeon, and a state brings its own
/// along. One from another version of the mod, or from before it, has none for these rooms: a puzzle's block would be missing. The list
/// is then filled again. (A block that fell to the floor below stays in the list, so a whole one is never short.)
/// </summary>
public sealed class PushBlocks
{
    private readonly IList _now;
    private readonly IDictionary _made;
    private readonly MethodInfo _fill;
    private readonly FieldInfo _room;
    private readonly Action<string> _log;

    public PushBlocks(Action<string> log)
    {
        _log = log;
        // (Not in the modding API. Without it the list stays as the game has it.)
        var store = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("Triforge.ZeldaGame.RoomStore")).FirstOrDefault(t => t != null);
        const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        _now = store?.GetField("Blocks", Any)?.GetValue(null) as IList;
        _made = store?.GetField("ModBlocks", Any)?.GetValue(null) as IDictionary;
        _fill = store?.GetMethod("ResetObjects", Any, Type.EmptyTypes);
        _room = typeof((ushort, ushort)).GetField("Item1");
    }

    /// <summary>Before a game frame.</summary>
    public void Step()
    {
        if (_now == null || _made == null || _fill == null || Game.Memory.player_is_indoors == 0 || IsWhole())
            return;
        _fill.Invoke(null, null);
        _log("blocks to push put back");
    }

    private int _count = -1, _rooms = -1;

    private bool IsWhole()
    {
        if (_rooms != _made.Count)
            (_rooms, _count) = (_made.Count, _made.Values.Cast<ushort[]>().Sum(t => t.Length));
        return _now.Count >= _count;
    }

    /// <summary>A state has been loaded: its blocks may be of rooms that are numbered otherwise now.</summary>
    public void Loaded()
    {
        if (_now == null || _made == null || _fill == null || _made.Count == 0)
            return;
        int known = _now.Cast<object>().Count(b => _made.Contains((int)(ushort)_room.GetValue(b)));
        if (known * 2 < _now.Count)
        {
            _fill.Invoke(null, null);
            _log("blocks to push of an older state replaced");
        }
    }
}
