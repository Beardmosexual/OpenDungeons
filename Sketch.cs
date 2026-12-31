using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// A room of the game drawn in steps: each <see cref="Next"/> has the game lay the room's tiles once, between its frames, and <see cref="Make"/>
/// makes the picture of them on any thread. The picture is the one <see cref="Sight.Of"/> gives.
/// </summary>
public sealed class Sketch
{
    private const int MostObjects = 2;

    private readonly int _room, _kept;
    private readonly float _darkness;
    private readonly bool _tops, _under;
    private readonly RoomDefinition _d;
    private readonly byte[] _own, _data;
    private readonly Queue<Action> _steps = new();
    private readonly List<(byte[] Data, RoomWords Words)> _laid = new();
    private RoomWords _with, _without;
    private List<(uint[] Pixels, int Width, int X, int Y)> _switches;

    /// <param name="kept">What is kept of it (see <see cref="Sight.Kept"/>).</param>
    /// <param name="darkness">How dark the tops of its walls are, in hundredths; 0 for as they are.</param>
    /// <param name="switches">With its crystal switches.</param>
    public Sketch(int room, int kept, bool turned, int darkness, bool switches = false)
    {
        (_room, _kept, _darkness, _tops) = (room, kept, darkness / 100f, darkness > 0);
        _d = Game.World.Rooms[(RoomId)room].Original;
        _own = Game.Data.Assets.Get(Sight.TileData);
        _data = Sight.Turned(_own, turned);

        // In a dark room the light of the lantern is an object like the others, on a layer of its own: it is left out. A floor that moves
        // is drawn over the walls, and is put under them.
        bool dark = _d.LightsOut && _d.Objects[1].Count is > 0 and <= MostObjects, moves = _d.Effect == RoomEffect.MovingFloor;
        // (A room's walls can be on both levels: the platforms before them are on the upper one, as in Turtle Rock's room of pipes.)
        _under = Sight.IsUpperOver(_d) || moves;
        _steps.Enqueue(() => Sight.MadeOfPattern(_room, _d));   // (while the pattern is the game's own)
        if (dark || moves)
        {
            _steps.Enqueue(() => _with = Lay(_d, _own));
            _steps.Enqueue(() =>
            {
                var d = Game.World.Rooms[(RoomId)_room].Original;
                if (dark)
                    d.Objects[1].Clear();
                _without = Lay(d, _own);
            });
        }
        // What the drawing will ask for, found out by going through it without a picture.
        foreach (var data in Sight.Asks(_d, _room, _data, _tops))
            _steps.Enqueue(() => _laid.Add((data, Lay(_d, data))));
        if (switches)
            _steps.Enqueue(() => _switches = Dwellers.Switches(_room));
    }

    private RoomWords Lay(RoomDefinition d, byte[] data)
    {
        var assets = Game.Data.Assets;
        var before = assets.Get(Sight.TileData);
        assets.Replace(Sight.TileData, data);
        try
        {
            return Sight.AsKept(_room, d, _kept, () => RoomTiles.Drawn(d));
        }
        finally
        {
            assets.Replace(Sight.TileData, before);
        }
    }

    /// <summary>Does the next step; false when all are done.</summary>
    public bool Next()
    {
        if (!_steps.TryDequeue(out var step))
            return false;
        step();
        return true;
    }

    public uint[] Make()
    {
        Dictionary<int, uint> other = null;
        if (_with != null)
        {
            var (with, without) = (_with.Picture(), _without.Picture(upperOver: _under));
            other = Enumerable.Range(0, with.Length).Where(i => with[i] != without[i]).ToDictionary(i => i, i => without[i]);
        }
        RoomWords Laid(byte[] data) => _laid.First(l => l.Data.AsSpan().SequenceEqual(data)).Words;
        var picture = Sight.Draw(_room, _d, _data, null, _tops, _darkness, other,
            (pattern, width, height) => Laid(Sight.Patterned(_data, _d, pattern)).Picture(width, height), () => Laid(_data));
        foreach (var s in _switches ?? new())
            Dwellers.Put(picture, s);
        return picture;
    }
}
