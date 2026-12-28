using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Where Link has been in the dungeons, by quarters of rooms. The game keeps that as well, but in rooms joined into one floor it also
/// marks the ones beside him.
/// </summary>
public sealed class Footsteps
{
    private const int GameRooms = 0x100, Half = 256, Inside = 24;
    private const string Known = "Been";

    private readonly HashSet<int> _been = new();
    private readonly HashSet<int> _joined;

    public Footsteps(List<FloorMap> maps) => _joined = maps.SelectMany(m => m.Plan.Rooms).ToHashSet();

    public void Load(ModFileData data)
    {
        _been.Clear();
        // (The first number only says that there is a list.)
        var kept = data.Get(Known, Array.Empty<int>());
        if (kept.Length > 0)
            _been.UnionWith(kept.Where(k => k >= 0));
        else
            for (int room = 0; room < GameRooms; room++)
                Add(room, Game.Memory.Get_save_dung_info(room));
    }

    public void Save(ModFileData data) => data.Set(Known, _been.Order().Prepend(-1).ToArray());

    private void Add(int room, int quarters)
    {
        for (int q = 0; q < 4; q++)
            if ((quarters & 8 >> q) != 0)
                _been.Add(room * 4 + q);
    }

    /// <summary>After a frame he was played in: the game's room he is in, his place in it, and the walled part of it that is around him
    /// (all in its pixels). In a doorway he is not there yet.</summary>
    public void Step(int room, int x, int y, (int X0, int Y0, int X1, int Y1) part)
    {
        if (room >= 0 && room < GameRooms && x >= part.X0 + Inside && x < part.X1 - Inside && y >= part.Y0 + Inside && y < part.Y1 - Inside)
            _been.Add(room * 4 + y / Half * 2 + x / Half);
    }

    /// <summary>The quarters of a room he has been in: 8, 4, 2, 1 from the top left.</summary>
    public int In(int room) => Enumerable.Range(0, 4).Where(q => _been.Contains(room * 4 + q)).Sum(q => 8 >> q)
        | (_joined.Contains(room) ? 0 : Game.Memory.Get_save_dung_info(room) & 15);
}
