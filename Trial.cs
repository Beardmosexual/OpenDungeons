using System.Reflection;
using Triforge.Api;
using Triforge.Presentation.Ui;

namespace OpenInteriors;

/// <summary>
/// The dungeon map in this mod's own benchmark. A benchmark plays recorded buttons, and a mod's screen isn't shown while
/// those play: in the section named after it the map is drawn over the game and goes through its floors by itself.
/// (Benchmarks came with a later API than the one this mod is built with: they are looked up by name.)
/// </summary>
public sealed class Trial
{
    private const string Section = "Dungeon map";

    private readonly Func<MapScreen> _open;
    private readonly Action<string> _log;
    private MapScreen _map;

    /// <summary>The map is over the game. In play nothing of this mod's is drawn under it then, so neither is it here.</summary>
    public static bool IsOver { get; private set; }
    private bool _wanted;

    private Trial(Func<MapScreen> open, Action<string> log) => (_open, _log) = (open, log);

    /// <param name="open">The map of the dungeon Link is in, null when it can't open now.</param>
    public static void Listen(Func<MapScreen> open, Action<string> log)
    {
        var trial = new Trial(open, log);
        try
        {
            if (typeof(Game).GetProperty("Benchmarks")?.GetValue(null) is not { } benchmarks)
                return;
            if (!On(benchmarks, "SectionStarted", (Action<object>)trial.Start) || !On(benchmarks, "Ended", (Action)trial.End))
                return;
        }
        catch (Exception ex) when (ex is TargetInvocationException or ArgumentException or AmbiguousMatchException)
        {
            log($"no map in benchmarks: {ex.Message}");
            return;
        }
        Game.Events.Frame.Ended.Subscribe(_ => trial.Step());
        HudPictures.AddFixed(trial.Draw);
    }

    private static bool On(object benchmarks, string name, Delegate handler)
    {
        if (benchmarks.GetType().GetProperty(name)?.GetValue(benchmarks) is not { } raised)
            return false;
        foreach (var method in raised.GetType().GetMethods().Where(m => m.Name == "Subscribe"))
        {
            var takes = method.GetParameters();
            if (takes.Length == 0 || !takes[0].ParameterType.IsInstanceOfType(handler) || takes.Skip(1).Any(t => !t.HasDefaultValue))
                continue;
            method.Invoke(raised, takes.Select((t, i) => i == 0 ? handler : t.DefaultValue).ToArray());
            return true;
        }
        return false;
    }

    private void Start(object section)
    {
        End();
        _wanted = section.GetType().GetProperty("Name")?.GetValue(section) as string == Section;
    }

    private void End()
    {
        _map?.OnClose();
        (_map, _wanted, IsOver) = (null, false, false);
    }

    private void Step()
    {
        if (!_wanted)
            return;
        if (_map == null)
            _map = _open();
        else
            _map.PlayStep();
    }

    private void Draw(UiPainter p)
    {
        if (_map is not { } map)
            return;
        IsOver = true;
        map.PlayMove();
        map.Draw(p);
    }
}
