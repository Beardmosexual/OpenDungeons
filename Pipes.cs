using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Turtle Rock's pipes. Something unseen waits at each mouth and rides with Link to the other end, where it stays: until the room is
/// loaded anew, the mouth he went in by takes him no more. A joined room stays loaded, so it goes back to its own mouth here.
/// </summary>
public sealed class Pipes
{
    private const int First = 0xae, Last = 0xb1, Side = 512, Near = 40, Search = 0, Waiting = 2;
    private const byte Nobody = 0xff;

    private sealed record Place(int Room, int Index, int Type, int X, int Y);

    private readonly List<Place> _places = new();
    private FloorMap _map;

    /// <summary>Before a game frame with Link in control; <paramref name="room"/>: the one the game has at hand.</summary>
    public void Step(FloorMap map, int room, int originX, int originY)
    {
        if (map != _map)
            Read(map);
        var m = Game.Memory;
        if (_places.Count == 0 || m.alt_sprite_spawned_flag[0] != Nobody || m.player_on_somaria_platform != 0)
            return;
        foreach (var s in Game.Actors.Sprites)
        {
            int type = (int)s.GameType;
            if (type is < First or > Last || s.State != SpriteState.Active || s.Frame != Waiting)
                continue;
            int x = s.X - originX, y = s.Y - originY;
            // (Never out of its room; only there are the tiles it finds its mouth by.)
            var place = _places.FirstOrDefault(p => p.Room == room && p.Index == s.PlacementIndex && p.Type == type
                && x >= map.RoomX(room) && x < map.RoomX(room) + Side && y >= map.RoomY(room) && y < map.RoomY(room) + Side);
            if (place == null || !Far(x, y, place.X, place.Y))
                continue;
            int linkX = Game.Link.X - originX, linkY = Game.Link.Y - originY;
            if (!Far(linkX, linkY, x, y) || !Far(linkX, linkY, place.X, place.Y))
                continue;
            // From its place it finds the mouth as when the room is loaded.
            (s.X, s.Y) = (originX + place.X, originY + place.Y);
            s.Frame = Search;
        }
    }

    private static bool Far(int x, int y, int x2, int y2) => Math.Max(Math.Abs(x - x2), Math.Abs(y - y2)) > Near;

    private void Read(FloorMap map)
    {
        _map = map;
        _places.Clear();
        foreach (var (room, list) in map.Sprites)
        {
            int index = 0;
            foreach (var p in list)
            {
                // (Neither what an enemy drops nor a spawner has a place in the game's count.)
                if (p.IsKeyDrop || p.Type != 0xe4 && p.B1 >= 0xe0)
                    continue;
                if (p.Type is >= First and <= Last)
                    _places.Add(new Place(room, index, p.Type, map.RoomX(room) + (p.B1 << 4 & 0x1ff), map.RoomY(room) + (p.B0 << 4 & 0x1ff)));
                index++;
            }
        }
    }
}
