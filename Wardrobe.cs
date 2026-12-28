using System.Collections;
using System.Reflection;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Enemies on a floor whose rooms are not all of one set of pictures (enemies shuffled): each that the floor's set does not
/// have is drawn with its own, as Triforge draws one put where the game never has it, and in the colors its room gives it.
/// (That part of Triforge is not in the API: found by name, and done without if it is not there.)
/// </summary>
public sealed class Wardrobe
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const int Play = 7;

    private readonly Action<string> _log;
    private readonly Func<SpriteId, bool> _fits, _give;
    private readonly Func<int, SpriteId, bool> _inherit;
    private readonly object _enemies;
    private readonly FieldInfo _bank;
    private readonly bool _always;
    private readonly HashSet<SpriteId> _seen = new();
    private readonly Dictionary<int, SpriteId> _slots = new();
    private FloorMap _map;
    // What Triforge asks for a sprite's own pictures, kept while none is to be asked.
    private object _asked;

    public Wardrobe(Action<string> log)
    {
        _log = log;
        try
        {
            var api = typeof(Game).Assembly;
            Type fit = api.GetType("Triforge.Modding.SpriteFit"), own = api.GetType("Triforge.Modding.OwnGraphics"), host = api.GetType("Triforge.Modding.ModHost");
            _fits = fit.GetMethod("Fits", All).CreateDelegate<Func<SpriteId, bool>>();
            _give = own.GetMethod("Give", All).CreateDelegate<Func<SpriteId, bool>>();
            _inherit = own.GetMethod("Inherit", All).CreateDelegate<Func<int, SpriteId, bool>>();
            _always = (bool)fit.GetProperty("IsOn", All).GetValue(null);
            _enemies = host.GetProperty("Enemies", All)?.GetValue(null) ?? host.GetField("Enemies", All).GetValue(null);
            _bank = _enemies.GetType().GetField("SpriteOwnBank", All);
        }
        catch (Exception e)
        {
            _log($"shuffled enemies keep their floor's pictures ({e.Message})");
        }
    }

    /// <summary>After a game frame, with the floor Link is on.</summary>
    public void Step(FloorMap map)
    {
        if (_bank == null || _always)
            return;
        if (map is not { Mixed: true })
        {
            Ask(false);
            _map = null;
            return;
        }
        if (Game.Memory.main_module_index != Play || Game.Memory.submodule_index != 0)
            return;
        if (map != _map)
        {
            _map = map;
            _seen.Clear();
            _slots.Clear();
            Ask(true);
            foreach (var p in map.Sprites.Values.SelectMany(l => l).Where(p => !p.IsKeyDrop && p.B1 < 0xe0))
                Dress((SpriteId)p.Type);
        }
        foreach (var s in Game.Actors.Sprites)
        {
            if (_slots.TryGetValue(s.Slot, out var was) && was == s.GameType)
                continue;
            _slots[s.Slot] = s.GameType;
            Dress(s.GameType);
            if (!Game.Sprites[s.GameType].Pictures.Exists)
                _inherit(s.Slot, s.GameType);
        }
        Ask(true);
    }

    private void Dress(SpriteId type)
    {
        if (_seen.Add(type) && Game.Sprites[type].Pictures.Exists && !_fits(type))
            _give(type);
    }

    private void Ask(bool on)
    {
        var now = _bank.GetValue(_enemies);
        if (now != null)
            _asked = now;
        if (on && now == null && _asked != null)
            _bank.SetValue(_enemies, _asked);
        else if (!on && now != null)
            _bank.SetValue(_enemies, null);
    }

    /// <summary>The colors a type has in any room of a floor, in all of its copies: they are asked by the room Link is in.</summary>
    public void Paint(List<FloorMap> maps)
    {
        if (typeof(SpritePalettes).GetField("s_places", All)?.GetValue(Game.Graphics.SpritePalettes) is not IDictionary places)
            return;
        foreach (var map in maps)
        {
            var own = map.Plan.Rooms.Where(r => places.Contains(r)).Select(r => (IDictionary)places[r]).ToList();
            IDictionary all = own.Count == 0 ? null : (IDictionary)Activator.CreateInstance(own[0].GetType());
            foreach (var colors in own)
                foreach (DictionaryEntry e in colors)
                    all[e.Key] = e.Value;
            foreach (int room in map.Plan.Rooms)
                if (all != null)
                    places[map.Copy(room)] = all;
                else
                    places.Remove(map.Copy(room));
        }
    }
}
