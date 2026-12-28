using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// What the game does by a room's number, for the copies: the old man, sent away from any room but his home; the red baris of one
/// room of the Ice Palace; Aginah, who is Sahasrahla in any room but his; the statues that wake in one of the Palace of Darkness; the floors only seen as the Ether medallion strikes, while the screen does not flash (in the game's own rooms too).
/// </summary>
public sealed class Known
{
    private const int Home = 0xe4, Kind = 0xad, AtHome = 2, Baris = 0xce, Bari = 0x23, Statues = 0x1b, Green = 0x83, Red = 0x84, Aginahs = 0x10a, Elder = 0x16, AginahsColors = 11;
    private const int Copies = 0x200, Ether = 0x18, Slots = 10, FirstSeen = 0x7b, LastSeen = 0x7c, Whiter = 14, Most = 31;
    private const SpriteState SettingUp = (SpriteState)8;

    private readonly Func<int, int> _original;
    private readonly List<Sprite> _coming = new(), _baris = new(), _statues = new(), _elders = new();

    private readonly (int From, ushort To)[] _lifted = { (-1, 0), (-1, 0) };
    private int _missing;

    /// <summary><paramref name="original"/>: the game's room a number stands for.</summary>
    public Known(Func<int, int> original) => _original = original;

    /// <summary>Before a game frame.</summary>
    public void Before()
    {
        Lift();
        _coming.Clear();
        _baris.Clear();
        _statues.Clear();
        _elders.Clear();
        int room = Game.Memory.dungeon_room_index;
        if (Game.Memory.player_is_indoors == 0 || room < Copies)
            return;
        // (By where it is: joined rooms are set up at one time.)
        foreach (var s in Game.Actors.Sprites)
            if ((int)s.GameType == Bari && s.State == SettingUp && _original(room & 0xff00 | (s.Y >> 9 & 15) << 4 | s.X >> 9 & 15) == Baris)
                _baris.Add(s);
            else if ((int)s.GameType is Green or Red && s.State == SettingUp && (room & 0xff) != Statues && _original(room & 0xff00 | (s.Y >> 9 & 15) << 4 | s.X >> 9 & 15) == Statues)
                _statues.Add(s);
            else if ((int)s.GameType == Elder && s.State == SettingUp && _original(room & 0xff00 | (s.Y >> 9 & 15) << 4 | s.X >> 9 & 15) == Aginahs)
                _elders.Add(s);
        if ((_original(room) & 0x1fe) != Home)
            return;
        foreach (var s in Game.Actors.Sprites)
            if ((int)s.GameType == Kind && s.State == SettingUp)
                _coming.Add(s);
    }

    /// <summary>After it: the game has set him up, or sent him away.</summary>
    public void After()
    {
        Lower();
        Settle();
        foreach (var s in _coming)
        {
            s.State = SpriteState.Active;
            s.Subtype2 = AtHome;
            s.IgnoresProjectiles = true;
        }
        _coming.Clear();
        foreach (var s in _baris)
            s.VarC--;
        _baris.Clear();
        foreach (var s in _statues)
        {
            s.VarB++;
            if ((int)s.GameType == Green)
                s[SpriteField.DeflBits] = 0;
        }
        _statues.Clear();
        foreach (var s in _elders)
            (s.Subtype2, s.OamFlags) = (1, AginahsColors);
        _elders.Clear();
        Show();
    }

    // A joined floor's other rooms come in and are set up within one frame, by the number of the room Link is in: one who came from
    // the room beside the old man's home found him waiting to be led out, or, with the mirror or someone behind him, not there.
    private void Settle()
    {
        var m = Game.Memory;
        int room = m.dungeon_room_index;
        if (m.player_is_indoors == 0 || room < Copies || (_original(room) & 0x1fe) != Home)
            return;
        bool there = false;
        foreach (var s in Game.Actors.Sprites)
            if ((int)s.GameType == Kind && IsHome(s.X, s.Y))
            {
                there = true;
                if (s.State == SpriteState.Active && s.Subtype2 == 0 && s.AiState == 0)
                    (s.Subtype2, s.IgnoresProjectiles) = (AtHome, true);
            }
        if (there || m.submodule_index != 0)
            return;
        for (int i = 0; i < OpenInteriors.Slots.All; i++)
            if (m.sprite_type[i] == Kind && m.sprite_state[i] == 0 && IsHome(m.sprite_x_lo[i] | m.sprite_x_hi[i] << 8, m.sprite_y_lo[i] | m.sprite_y_hi[i] << 8))
            {
                (m.sprite_subtype2[i], m.sprite_ignore_projectile[i], m.sprite_state[i]) = (AtHome, 1, (byte)SpriteState.Active);
                return;
            }
    }

    private static bool IsHome(int x, int y) => ((y >> 9 & 15) << 4 | x >> 9 & 15) == Home;

    /// <summary>Whether a floor only seen in a flash is to be shown: the Ether medallion strikes over one, and the screen does not flash.</summary>
    private bool Strikes()
    {
        var m = Game.Memory;
        return m.player_is_indoors != 0 && Game.Rules.World.NoFlashes && _original(m.dungeon_room_index) is 0x3c or 0x9c or 0x9d or 0xa5
            && Enumerable.Range(0, Slots).Any(i => m.ancilla_type[i] == Ether && m.ancilla_step[i] != 0);
    }

    // In the game's own rooms Triforge lights this floor up itself, but never sends the colors to the screen (Show asks for that); and
    // with "Dim flashes" it is lit so little that it can hardly be seen. What is missing is put under it while the game's frame runs.
    private void Lift()
    {
        var m = Game.Memory;
        if (_missing > 0 && Strikes() && m.dungeon_room_index < Copies)
            for (int i = 0; i < _lifted.Length; i++)
            {
                int c = m.Get_aux_palette_buffer(FirstSeen + i);
                _lifted[i] = (c, Whitened(c, _missing));
                m.Set_aux_palette_buffer(FirstSeen + i, _lifted[i].To);
            }
    }

    private void Lower()
    {
        var m = Game.Memory;
        for (int i = 0; i < _lifted.Length; i++)
        {
            // (Not if the game has loaded other colors meanwhile.)
            if (_lifted[i] is { From: >= 0 } l && m.Get_aux_palette_buffer(FirstSeen + i) == l.To)
                m.Set_aux_palette_buffer(FirstSeen + i, (ushort)l.From);
            _lifted[i] = (-1, 0);
        }
    }

    private void Show()
    {
        var m = Game.Memory;
        if (!Strikes())
        {
            if (_missing == 0)
                return;
            // The spell is over: what was put under the floor goes off the screen too.
            _missing = 0;
            for (int i = FirstSeen; i <= LastSeen; i++)
                m.Set_main_palette_buffer(i, m.Get_aux_palette_buffer(i));
            m.flag_update_cgram_in_nmi = 1;
            return;
        }
        int lit = (m.Get_main_palette_buffer(FirstSeen) & 31) - (m.Get_aux_palette_buffer(FirstSeen) & 31);
        if (_missing == 0 && lit is > 0 and < Whiter && m.dungeon_room_index < Copies)
            _missing = Whiter - lit;
        for (int i = FirstSeen; i <= LastSeen; i++)
            m.Set_main_palette_buffer(i, Whitened(m.Get_aux_palette_buffer(i), Whiter));
        m.flag_update_cgram_in_nmi = 1;
    }

    private static ushort Whitened(int c, int by) =>
        (ushort)(Math.Min(Most, (c & 31) + by) | Math.Min(Most, (c >> 5 & 31) + by) << 5 | Math.Min(Most, (c >> 10 & 31) + by) << 10);
}
