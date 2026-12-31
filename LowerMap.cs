using System.Reflection;
using Microsoft.Xna.Framework;
using Triforge.Api;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// The live map on the Map tab of Triforge's lower screen, in the dungeons it has a map of; anywhere else that tab is Triforge's.
/// The lower screen came with Triforge 1.13.0, and what the fingers do on it later still: all of it is looked up by its name.
/// </summary>
public sealed class LowerMap
{
    private readonly Options _options;
    private readonly LiveMap _map;
    private readonly object _screen, _tab;
    private readonly PropertyInfo _isShown, _isReplaced, _painter, _place;
    private readonly Action _restore;
    private readonly MethodInfo _replace, _onTouch, _onFingers, _drawAgain;
    private bool _ours, _failed;
    private int _room = -1, _since;

    public LowerMap(Options options, LiveMap map)
    {
        (_options, _map) = (options, map);
        _screen = Game.Ui.GetType().GetProperty("LowerScreen")?.GetValue(Game.Ui);
        _tab = _screen?.GetType().GetProperty("Map")?.GetValue(_screen);
        _replace = _tab?.GetType().GetMethod("Replace");
        if (_replace?.GetParameters() is not { Length: 2 } wants || !wants[0].ParameterType.IsGenericType)
            return;
        var page = wants[0].ParameterType.GetGenericArguments()[0];
        (_isShown, _isReplaced) = (_screen.GetType().GetProperty("IsShown"), _tab.GetType().GetProperty("IsReplaced"));
        (_painter, _place, _onTouch) = (page.GetProperty("Painter"), page.GetProperty("Place"), page.GetMethod("OnTouch"));
        (_onFingers, _drawAgain) = (page.GetMethod("OnFingers"), page.GetMethod("DrawAgain"));
        _restore = _tab.GetType().GetMethod("Restore")?.CreateDelegate<Action>(_tab);
        IsThere = _isShown != null && _isReplaced != null && _painter != null && _place != null && _onTouch != null && _restore != null;
    }

    /// <summary>This Triforge lets a mod draw that tab.</summary>
    public bool IsThere { get; }

    /// <summary>After a frame of the game's: the tab is this mod's or Triforge's.</summary>
    public void Step()
    {
        if (!IsThere)
            return;
        bool taken = (bool)_isReplaced.GetValue(_tab);
        if (_ours && !taken)
            // (It threw, and Triforge took it back: not again before the next room.)
            (_ours, _failed) = (false, true);
        int room = Game.Memory.dungeon_room_index;
        if (room != _room)
            (_room, _failed) = (room, false);
        else if (++_since % 8 != 0)
            return;
        bool wants = _options.LowerMap && !_failed && (bool)_isShown.GetValue(_screen) && _map.Refresh();
        if (wants == _ours || wants && taken)
            return;
        if (wants)
            _replace.Invoke(_tab, new object[] { Delegate.CreateDelegate(_replace.GetParameters()[0].ParameterType, this, ((Action<object>)Draw).Method), null });
        else
            _restore();
        _ours = wants;
    }

    private void Draw(object page)
    {
        var p = (UiPainter)_painter.GetValue(page);
        var place = (Rectangle)_place.GetValue(page);
        _map.Jumps = _drawAgain == null;
        if (!_map.Draw(p, place))
            p.Fill(place, Color.Black);
        if (_onFingers == null)
            foreach (var (area, act) in _map.Boxes)
                _onTouch.Invoke(page, new object[] { area, act });
        else
        {
            _follow ??= Delegate.CreateDelegate(_onFingers.GetParameters()[0].ParameterType, this,
                GetType().GetMethod(nameof(Follow), BindingFlags.Instance | BindingFlags.NonPublic).MakeGenericMethod(_onFingers.GetParameters()[0].ParameterType.GetGenericArguments()));
            _onFingers.Invoke(page, new object[] { _follow });
        }
        if (_map.Moves)
            _drawAgain?.Invoke(page, null);
    }

    private Delegate _follow;

    private void Follow<T>(T fingers)
    {
        TValue Of<TValue>(string name) => (TValue)typeof(T).GetProperty(name).GetValue(fingers);
        var at = Of<Vector2>("At");
        bool down = Of<bool>("IsDown");
        if (Of<bool>("Two"))
        {
            float by = Of<float>("Pinch");
            Vector2 from = Of<Vector2>("PinchFrom"), to = Of<Vector2>("PinchTo");
            if (by != 1 || from != to)
                _map.Near(by, from.X, from.Y, to.X, to.Y);
            if (Of<int>("FloorSwipe") is not 0 and var floors)
                _map.Turn(floors);
            if (down)
                return;
        }
        _map.Touch(at.X, at.Y, down);
    }
}
