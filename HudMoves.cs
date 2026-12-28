using System.Reflection;

namespace OpenInteriors;

/// <summary>A place on the HUD, in its pixels.</summary>
public readonly record struct HudArea(int Left, int Top, int Right, int Bottom)
{
    public bool Has(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>
/// The parts of the game's HUD that show somewhere else than where the game lays them out: spread over a wide picture or moved by
/// the player (Triforge 1.0.4). They are found by name, so that the mod still runs on a version that cannot move them.
/// </summary>
public sealed class HudMoves
{
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private readonly MethodInfo _box, _shift;
    private readonly object[][] _parts;

    public HudMoves()
    {
        var part = Find("Triforge.ZeldaGame.HudPiece");
        _box = Find("Triforge.ZeldaGame.HudView")?.GetMethod("Box", Any);
        _shift = part == null ? null : Find("Triforge.Presentation.Ui.HudPlaces")?.GetMethod("Shift", Any, new[] { part });
        if (_box?.ReturnType == typeof((int, int, int, int)) && _shift?.ReturnType == typeof((int, int)))
            _parts = Enum.GetValues(part).Cast<object>().Select(p => new[] { p }).ToArray();
    }

    private static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);

    /// <summary>The places parts have left, where the game's layout still has their tiles.</summary>
    public List<HudArea> Left()
    {
        var left = new List<HudArea>();
        foreach (var part in _parts ?? Array.Empty<object[]>())
        {
            if ((ValueTuple<int, int>)_shift.Invoke(null, part) == (0, 0))
                continue;
            var (x, y, w, h) = (ValueTuple<int, int, int, int>)_box.Invoke(null, part);
            left.Add(new(x, y, x + w, y + h));
        }
        return left;
    }
}
