using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// The fairies that live in a room of a joined floor. They fly towards Link wherever he is, so they would be gone before he comes: until he is
/// in their part of the room they keep to their places, and go back to them once he has left. (Those of bottles, pots and enemies are free.)
/// </summary>
public sealed class Fairies
{
    private const int Fairy = 0xe3, Around = 16, Speed = 8, Astray = 48, Margin = 32;

    private sealed record Place(int Room, int Index, int Zone, int X, int Y);

    private readonly List<Place> _places = new();
    // Whose place it is, by slot.
    private readonly Dictionary<int, Place> _known = new();
    private FloorMap _map;

    /// <summary>Before a game frame; <paramref name="active"/>: the zone Link is in.</summary>
    public void Step(FloorMap map, int originX, int originY, int active)
    {
        if (map != _map)
            Read(map);
        if (_places.Count == 0 || active < 0)
            return;
        foreach (var s in Game.Actors.Sprites)
        {
            if ((int)s.GameType != Fairy || s.State != SpriteState.Active || s.PlacementIndex < 0)
            {
                _known.Remove(s.Slot);
                continue;
            }
            // By her place in her room's list; rooms can have the same one, and she comes up in hers.
            if (!_known.TryGetValue(s.Slot, out var place) || place.Index != s.PlacementIndex)
                _known[s.Slot] = place = _places.Where(p => p.Index == s.PlacementIndex)
                    .MinBy(p => Math.Abs(originX + p.X - s.X) + Math.Abs(originY + p.Y - s.Y));
            // (One being caught holds still by herself.)
            if (place == null || place.Zone == active || s.AiState != 0)
                continue;
            int x = originX + place.X, y = originY + place.Y, dx = x - s.X, dy = y - s.Y;
            if (Math.Max(Math.Abs(dx), Math.Abs(dy)) > Astray && !Shows(s.X, s.Y) && !Shows(x, y))
                (s.X, s.Y) = (x, y);
            else
            {
                if (Math.Abs(dx) > Around)
                    s.VelocityX = Math.Sign(dx) * Speed;
                if (Math.Abs(dy) > Around)
                    s.VelocityY = Math.Sign(dy) * Speed;
            }
        }
    }

    private void Read(FloorMap map)
    {
        _map = map;
        _places.Clear();
        _known.Clear();
        foreach (var (room, list) in map.Sprites)
        {
            int index = 0;
            foreach (var p in list)
            {
                // (Neither what an enemy drops nor a spawner has a place in the game's count.)
                if (p.IsKeyDrop || p.Type != 0xe4 && p.B1 >= 0xe0)
                    continue;
                int x = map.RoomX(room) + (p.B1 << 4 & 0x1ff), y = map.RoomY(room) + (p.B0 << 4 & 0x1ff);
                if (p.Type == Fairy)
                    _places.Add(new Place(room, index, map.ZoneAt(x + 8, y + 8), x, y));
                index++;
            }
        }
    }

    private static bool Shows(int x, int y)
    {
        var v = Game.World.View;
        return x > v.X - Margin && x < v.X + v.Width + Margin && y > v.Y - Margin && y < v.Y + v.Height + Margin;
    }
}
