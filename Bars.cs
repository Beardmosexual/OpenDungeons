using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Which ways shutters bar. A shutter bars its way for the zone it faces; from the other side the game lets Link in, so
/// there it does not.
/// </summary>
public sealed class Bars
{
    private readonly FloorMap _map;
    // Shutters down (true) or up, as last seen, by way and by the zone they face. One not seen yet counts as down.
    private readonly Dictionary<(int Way, int Zone), bool> _down = new();

    public Bars(FloorMap map) => _map = map;

    /// <summary>The shutters around the zone Link is in, once at rest.</summary>
    public void See(int room, int zone)
    {
        foreach (var shutter in Doors.Shutters(_map, room))
        {
            if (shutter.Way == null)
                continue;
            var key = (_map.Doorways.IndexOf(shutter.Way), shutter.Faces);
            _down[key] = Doors.IsDown(shutter.Slot);
        }
        // A shutter the room's list has that is a plain door on this side.
        for (int i = 0; i < _map.Doorways.Count; i++)
            if (_map.Doorways[i].Shutters.Contains(zone))
                _down.TryAdd((i, zone), false);
    }

    /// <summary>Whether a way is barred for Link in the zone <paramref name="here"/>.</summary>
    public bool Shut(int index, int here, int x, int y, bool inDoorway)
    {
        var way = _map.Doorways[index];
        if (inDoorway && way.IsNear(x, y))
            return false;   // the one he goes through
        if (way.Other(here) >= 0)
            return IsDown(index, here);
        return IsDown(index, way.A) || IsDown(index, way.B);
    }

    private bool IsDown(int index, int zone) =>
        _down.TryGetValue((index, zone), out bool down) ? down : _map.Doorways[index].Shutters.Contains(zone);
}
