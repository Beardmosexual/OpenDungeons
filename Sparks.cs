using Triforge.Api;

namespace OpenInteriors;

/// <summary>What a light on something comes from. All but the first two are attacks, by their color.</summary>
[Flags]
public enum Glow { Lamp = 1, Door = 2, Fire = 4, Ice = 8, Beam = 16, Bolt = 32, Fairy = 64, Blast = 128, Blade = 256, Star = 512, Red = 1024, Gold = 2048, Ether = 4096, Shot = 8192, Sword = 16384, All = 32767 }

/// <summary>A fireball's, a spell's or a fairy's light: its place, what it is of, how much there is of it, the level it is on, the game's object it goes with (-1: none), whether that is still there or its light is going out, how far it reaches, whether it is one of a beam's many: those are one light together, which shot's it is with the balls behind it (0: no shot's): those run into each other.</summary>
public readonly record struct Spark(int X, int Y, Glow Of, float Much, int Level, int Thing, bool Here, int Reach, bool Bead = false, int Shot = 0);

/// <summary>The fire and the magic in the air, each with a small light around it that comes up and goes out in a few frames.</summary>
public sealed class Sparks
{
    /// <summary>The most at once: the nearest to the middle of the picture.</summary>
    public const int Most = 32;
    // Two of one kind closer than this are one light: a stream of flames.
    private const int Close = 18;
    private const float In = 1 / 4f, Out = 1 / 8f;
    // The game's objects as its motion smoothing numbers them.
    private const int FirstSprite = 1, FirstAncilla = 17, Slots = 16, Weapons = 10, Trails = 30, SnakeTail = 1, ShotTail = 8;

    // A silver arrow's glow, and the light where it hits.
    private const int ArrowReach = 18, BeamReach = 32, BurstReach = Light.SparkLength / 2, SparkleReach = 14;
    // What a statue or a zora spits: a small shot that shines, no lamp.
    private const int ShotReach = 16, Shot = 0x55;
    private const double BallX = 2.5, BallY = 2.75;
    // The balls it leaves behind, smaller and smaller until they are gone.
    private const int TailLasts = 11;
    private const float LeastReach = 8;
    // Whose each is: the shot's slot from 1, its light's color, its level.
    private readonly (int Shot, Glow Of, int Level)[] _tails = new (int, Glow, int)[Trails];
    // What flies round with a charged sword: close to it, too.
    private const int SpinSparkReach = 18;
    // An explosion's, a boss's many or an enemy's bomb.
    private const int BombReach = 72, SmallReach = 56;
    private const float Burst = 2;

    private readonly Options _options;
    // By where each comes from: a sprite, a weapon, a trail, a column of the Bombos spell.
    private readonly Dictionary<int, Spark> _lit = new();
    private readonly HashSet<int> _now = new();
    // What each is of. One turned off stays with no light: the flame itself is still never in the dark.
    private readonly Dictionary<int, Effect> _from = new();
    private Effect _effect;
    // The silver arrows in the air, by their slots.
    private readonly bool[] _arrows = new bool[Weapons];
    // What a sparkle came from, by its slot.
    private readonly Effect?[] _sparkles = new Effect?[Weapons];
    private int _beat, _vane;

    public Sparks(Options options) => _options = options;

    /// <summary>The light a sprite gives, none for most. Those that do cast no shadow.</summary>
    public static Glow Of(Sprite s) => (int)s.GameType switch
    {
        0x55 => s.VarE != 0 ? Colored(s, Glow.Shot) switch { Glow.Red => Glow.Shot, var of => of } : 0,                 // a fireball, not the zora itself (told apart as the game does)
        0x70 or 0x7e or 0x7f or 0x80 or 0x87 => Glow.Fire,               // the Helmasaur King's, fire bars, fire snakes, a kodongo's
        0x5b or 0x5c => Glow.Red,                                        // what runs along the walls: red and blue by turns, too fast for a light
        0xce => s.VarA >= 0x80 ? Glow.Fire : 0,                          // Blind's laser, or Blind
        0x61 => s.VarC != 0 ? Glow.Fire : 0,                             // a beamos' laser, or the beamos
        >= 0x95 and <= 0x98 => s.VarA != 0 ? Glow.Fire : 0,              // an eye's laser, or the eye
        0xa5 or 0xa6 => s.VarB != 0 ? Glow.Fire : 0,                     // what a zazak spits, or the zazak
        0xc9 => Game.Memory.Get_sprite_anim_clock(s.Slot) is >= 3 and <= 5 ? Glow.Fire : 0,   // Ganon's bats of fire, or a tektite
        0x9b => s.VarC != 0 ? Glow.Beam : 0,                             // a wizzrobe's beam, or the wizzrobe
        0x7b => s.VarB != 0 ? Glow.Star : Glow.Fire,                     // Agahnim's: the one that parts, the one that can be struck back
        0x89 => Colored(s, Glow.Fire),                                   // Mothula's
        0x15 or 0x77 or 0x82 => Glow.Red,                                // antifairies, alone and in a ring
        0xd1 => s.AiState != 0 && Game.Memory.player_is_indoors != 0 ? Glow.Gold : 0,   // what turns Link into a rabbit, once it flies
        0x23 => Shocks(s) ? Glow.Gold : 0,                              // a bari while it can shock
        0x24 => Shocks(s) ? Glow.Bolt : 0,
        0x0d => s.Timer2 != 0 ? Glow.Bolt : 0,                           // a buzzblob as it does
        0x40 => s.Frame != 4 ? Glow.Gold : 0,                            // the castle tower's barrier
        0x3a => Game.Memory.Get_sprite_head_dir(s.Slot) != 0 ? Glow.Bolt : 0,   // the Mad Batter's bolts, or the bat
        0xe3 when s.VarE != 0 => 0,                                      // one in a tree, not seen until he runs into it
        0xe3 or 0xc8 => Glow.Fairy,                                      // fairies, the great one
        0xbf => Glow.Bolt,
        _ => 0,
    };

    private static bool Shocks(Sprite s) => s.AiState == 1 && s.Timer != 0;

    // By the colors the game draws it with: one kind of shot is of several.
    private static Glow Colored(Sprite s, Glow otherwise) => (s.OamFlags >> 1 & 7) switch
    {
        1 => Glow.Fire,
        2 => Glow.Star,
        3 => Glow.Red,
        _ => otherwise,
    };

    private static Effect EffectOf(int type, Glow glow) => type switch
    {
        0x15 or 0x77 or 0x82 => Effect.Antifairies,
        0xe3 or 0xc8 => Effect.Fairies,
        0x7b or 0x89 or 0x9b => Effect.EnemyMagic,
        _ => glow is Glow.Fire or Glow.Red || type is 0x55 or 0x5b or 0x5c ? Effect.EnemyFire : Effect.EnemyMagic,
    };

    private static Effect EffectOfWeapon(int type) => type switch
    {
        0x02 => Effect.FireRod,
        0x2f => Effect.LanternFlame,
        0x32 => Effect.Explosions,
        0x34 => Effect.Burning,
        0x0b or 0x11 or 0x13 => Effect.IceRod,
        0x01 => Effect.Somaria,
        0x1a => Effect.Powder,
        0x30 or 0x31 => Effect.Byrna,
        _ => Effect.SwordBeam,
    };

    private static Glow OfWeapon(int type) => type switch
    {
        0x02 or 0x2f or 0x32 or 0x34 => Glow.Fire,                       // the fire rod's, the lamp's flame, a blast's fires
        0x0b or 0x11 => Glow.Ice,
        0x13 => Glow.Ice,                                                // the ice rod's sparkles
        0x0c or 0x04 => Glow.Beam,                                       // the sword's beam, where it hits
        0x30 or 0x31 => Glow.Fire,                                       // Byrna's
        0x01 => Glow.Fire,                                               // Somaria's
        0x1a => Glow.Bolt,                                               // the powder, of all colors
        0x3c => Glow.Bolt,                                               // a silver arrow's sparkles
        _ => 0,
    };

    private static Glow OfTrail(int type) => type switch
    {
        0x01 or 0x0e or 0x10 or 0x11 => Glow.Fire,                       // a fire snake's tail, Trinexx's breath, the flames of Ganon's bats
        0x0c => Glow.Ice,
        0x09 => Glow.Bolt,
        _ => 0,
    };

    // Link cannot move for a moment, but it is still the same place: something in the room changes, or he climbs out of a pit.
    private static bool Stays(GameMemory m) => (m.main_module_index, m.submodule_index) is (0x07, 0x03 or 0x04 or 0x05 or 0x09 or 0x14 or 0x16 or 0x17) or (0x09, 0x2a);

    /// <summary>Once a frame. <paramref name="shown"/>: the game is on the floor or outdoors, not in a menu's place.</summary>
    public void Step(bool shown)
    {
        _beat++;
        SwordColor = Chosen();
        if (!shown && Stays(Game.Memory))
            return;
        if (!shown)
        {
            _lit.Clear();
            _from.Clear();
            return;
        }
        // Under a text or the item menu everything stays as it is.
        if (Game.Memory.main_module_index == 0x0e)
            return;
        _now.Clear();
        var m = Game.Memory;
        foreach (var s in Game.Actors.Sprites)
        {
            if (!s.Exists)
                continue;
            int type = (int)s.GameType, thing = s.Slot < Slots ? FirstSprite + s.Slot : -1;
            // Whatever burns gives light, and so does what is on fire.
            _effect = Effect.EnemyFire;
            if (s.State == SpriteState.Burning)
            {
                _effect = Effect.Burning;
                Set(s.Slot, s.X + 8, s.Y + 8 - s.Z, Glow.Fire, s.Floor, thing);
            }
            else if (s.State == SpriteState.Exploding && s.VarA != 0)
                Blast(s.Slot, s.X + 8, s.Y + 8, 1 - s.Timer / 32f, SmallReach, s.Floor, thing);
            else if (type == 0x4a && s.VarC >= 2)   // a soldier's bomb
                Blast(s.Slot, s.X + 8, s.Y + 8, 1 - s.Timer2 / 32f, SmallReach, s.Floor, thing);
            else if (s.State is not (SpriteState.Active or SpriteState.Carried or SpriteState.Stunned))
                continue;
            else if (type == Zirro && s.VarA != 0)   // what it drops, once it bursts
            {
                if (s.AiState == 1)
                    Blast(s.Slot, s.X + 8, s.Y + 8, 1 - s.Timer / 19f, SmallReach, s.Floor, thing);
            }
            else if (type == Poe)   // the lantern in its hand
            {
                const int Lantern = 13, Right = 9, Left = -1;
                Set(s.Slot, s.X + (Game.Memory.Get_sprite_D(s.Slot) == 0 ? Right : Left) + 4, s.Y + Lantern - s.Z, Glow.Gold, s.Floor, thing, BeamReach);
            }
            else if (type == Barrier && Of(s) != 0)
                for (int part = -1; part <= 1; part++)
                    Set(700 + s.Slot * 3 + part + 1, s.X + 8 + part * BarrierWide, s.Y + 8, Glow.Gold, s.Floor, thing, reach: Light.SparkLength, bead: true);
            else if (type is 0x7e or 0x7f)
            {
                // A bar's four balls, around its middle.
                double turn = (s.VarA | s.VarB << 8) * Math.PI / 256;
                for (int ball = 1; ball <= 4; ball++)
                    Set(500 + s.Slot * 4 + ball, s.X + 8 + (int)(Math.Sin(turn) * 16 * ball), s.Y + 8 + (int)(Math.Cos(turn) * 16 * ball), Glow.Fire, s.Floor, thing);
            }
            else if (type == Statue && s.VarC == 1)
                StatueBeam(m, s);
            else if (type is Statue or >= 0x95 and <= 0x98 or 0xce && Of(s) != 0)
                Set(s.Slot, s.X + 4, s.Y + 4, Glow.Fire, s.Floor, thing, BeamReach, true);
            else if (Of(s) is not 0 and var glow)
            {
                _effect = EffectOf(type, glow);
                if (type == Shot)
                {
                    // Its ball is drawn before it flies on: where it was a frame ago. The ball is a little up and left in its picture.
                    int x = s.X + (int)Math.Round(BallX - s.VelocityX / 16.0), y = s.Y + (int)Math.Round(BallY - s.VelocityY / 16.0);
                    Set(s.Slot, x, y - s.Z, glow, s.Floor, thing, ShotReach);
                    _lit[s.Slot] = _lit[s.Slot] with { Shot = s.Slot + 1 };
                }
                else
                    Set(s.Slot, s.X + 8, s.Y + 8 - s.Z, glow, s.Floor, thing);
            }
        }
        for (int i = 0; i < Weapons; i++)
        {
            int type = m.ancilla_type[i], level = m.ancilla_floor[i];
            if (type == 0x19)
                Bombos(m, m.ancilla_step[i]);
            else if (type == 0x18)
                Ether(m, i, level);
            int x = m.ancilla_x_lo[i] | m.ancilla_x_hi[i] << 8, y = m.ancilla_y_lo[i] | m.ancilla_y_hi[i] << 8;
            int stage = m.ancilla_item_to_link[i];
            if (type == 0x07 && stage != 0)
                Blast(200 + i, x, y - (sbyte)m.ancilla_z[i], (stage - 1) / 10f, BombReach, level, FirstAncilla + i);
            else if (type == 0x3a)
                Blast(200 + i, x, y, stage / 11f, Light.BlastLength, level, FirstAncilla + i);
            else if (type == 0x33)
                BlastWall(m);
            else if (type == 0x37)
            {
                // The village's weathervane, blown up as its bird comes out.
                const int VaneX = 0x208, VaneY = 0x7a8, Frames = 24;
                _vane = m.ancilla_step[i] == 0 ? 0 : _vane + 1;
                if (_vane is > 0 and < Frames)
                    Blast(200 + i, VaneX, VaneY, _vane / (float)Frames, BombReach, 0, -1);
            }
            else if (type == 0x05 && m.link_item_boomerang >= 2)   // the magic one, not the plain one
            {
                _effect = Effect.Boomerang;
                Set(200 + i, x + 8, y + 8, Glow.Red, level, FirstAncilla + i);
            }
            else if (type is 0x2a or 0x2b)
            {
                // What flies round as the sword spins.
                const double Round = Math.PI / 32;
                double angle = m.swordbeam_arr[0] * Round;
                var (sx, sy) = type == 0x2b && m.ancilla_L[i] == 0 ? ((int)(m.swordbeam_temp_x + Math.Sin(angle) * m.swordbeam_var2), (int)(m.swordbeam_temp_y - Math.Cos(angle) * m.swordbeam_var2)) : (x + 4, y + 4);
                _effect = Effect.SwordCharge;
                if (Mighty(m))
                    Set(200 + i, sx, sy, Glow.Blade, level, FirstAncilla + i, SpinSparkReach);
            }
            else if (type == 0x3c && Sparkle(m, i, x, y) == Effect.SwordCharge && !Mighty(m))
            {
            }
            else if (type == 0x30 && m.ancilla_item_to_link[i] == 0)
            {
                // Byrna's, not there yet.
            }
            else if (OfWeapon(type) is not 0 and var glow)
            {
                // The sword's beam turns around its place; where Somaria's hits is of its color.
                _effect = type == 0x04 && _from.TryGetValue(200 + i, out var before) ? before : type == 0x3c ? _sparkles[i].Value : EffectOfWeapon(type);
                bool own = _effect == Effect.SwordBeam && IsBeamOwn();
                if (own && type == 0x04)
                {
                    // Its light ends with it: the burst has its own.
                    _lit.Remove(200 + i);
                    _now.Add(200 + i);
                    continue;
                }
                if (own)
                    glow = SwordColor != null ? Glow.Sword : m.link_sword_type switch { 3 => Glow.Red, 4 => Glow.Gold, _ => Glow.Beam };
                int middle = type is 0x0c or 0x30 ? 0 : type is 0x04 or 0x3c or 0x31 ? 4 : 8;
                // (The powder's cloud is drawn up and left of its place.)
                var (mx, my) = type == 0x1a ? (-2, -9) : (middle, middle);
                Set(200 + i, x + mx, y + my, type == 0x04 && _lit.TryGetValue(200 + i, out var was) ? was.Of : glow, level, FirstAncilla + i, type is 0x13 or 0x3c ? SparkleReach : Light.SparkLength);
            }
            bool arrow = type == 0x09 && m.link_item_bow >= 3, across = (m.ancilla_dir[i] & 2) != 0;
            _effect = Effect.SilverArrows;
            if (arrow)
                Set(250 + i, x + (across ? 8 : 4), y + (across ? 4 : 8), Glow.Bolt, level, FirstAncilla + i, ArrowReach);
            else if (_arrows[i] && _lit.TryGetValue(250 + i, out var hit))
                _lit[280 + i] = hit with { Much = _options.Lights(_effect) ? Burst : 0, Thing = -1, Here = false, Reach = BurstReach };
            _arrows[i] = arrow;
            if (type != 0x3c)
                _sparkles[i] = null;
        }
        Blade(m);
        for (int i = 0; i < Trails; i++)
        {
            Trail(m, i);
            Tail(m, i);
        }
        for (int i = 0; i < Trails; i++)
            if (OfTrail(m.Get_garnish_type(i)) is not 0 and var glow)
            {
                _effect = glow == Glow.Fire ? Effect.EnemyFire : Effect.EnemyMagic;
                Set(300 + i, (m.Get_garnish_x_lo(i) | m.Get_garnish_x_hi(i) << 8) + 8, (m.Get_garnish_y_lo(i) | m.Get_garnish_y_hi(i) << 8) - 8, glow, m.Get_garnish_type(i) == SnakeTail ? m.Get_garnish_floor(i) : m.link_is_on_lower_level, -1);
            }
        foreach (int key in _lit.Keys.Where(k => !_now.Contains(k)).ToList())
        {
            var gone = _lit[key];
            if (gone.Much <= Out)
            {
                _lit.Remove(key);
                _from.Remove(key);
            }
            else
                _lit[key] = gone with { Much = gone.Much - Out, Thing = -1, Here = false };
        }
    }

    private const int Statue = 0x61, Zirro = 0xa8, Poe = 0x19, Barrier = 0x40, BarrierWide = 28;

    // A statue's laser: the game keeps the last places it was at, and draws it at all of them.
    private void StatueBeam(GameMemory m, Sprite s)
    {
        const int Places = 32, Every = 10;
        if (m.sprite_delay_aux1[s.Slot] != 0)
            return;
        for (int back = 0; back < Places; back += Every)
        {
            int at = m.sprite_graphics[s.Slot] * Places + (m.sprite_subtype2[s.Slot] - 1 - back & Places - 1);
            Set(600 + s.Slot * 4 + back / Every, (m.Get_beamos_x_lo(at) | m.beamos_x_hi[at] << 8) + 4, (m.Get_beamos_y_lo(at) | m.beamos_y_hi[at] << 8) + 4, Glow.Fire, s.Floor, -1, BeamReach, true);
        }
    }

    // A ball behind a shot: as bright as the one in front, and the smaller it is the less far its light goes.
    private void Tail(GameMemory m, int i)
    {
        int left = m.Get_garnish_countdown(i), from = m.Get_garnish_sprite(i);
        if (m.Get_garnish_type(i) != ShotTail || left > TailLasts)
        {
            _tails[i] = default;
            return;
        }
        // (The shot can be gone before them. A new one takes the place of an old one's at its largest.)
        if ((_tails[i].Shot == 0 || left >= TailLasts - 1) && _lit.TryGetValue(from, out var front) && front.Shot != 0)
            _tails[i] = (front.Shot, front.Of, front.Level);
        if (_tails[i] is not { Shot: > 0 } of)
            return;
        _effect = Effect.EnemyFire;
        int x = m.Get_garnish_x_lo(i) | m.Get_garnish_x_hi(i) << 8, y = (m.Get_garnish_y_lo(i) | m.Get_garnish_y_hi(i) << 8) - 16;
        int reach = (int)Math.Round(LeastReach + (ShotReach - LeastReach) * left / TailLasts);
        Flash(300 + i, x + (int)Math.Round(BallX), y + (int)Math.Round(BallY), of.Of, 1, reach, of.Level, -1);
        _lit[300 + i] = _lit[300 + i] with { Shot = of.Shot };
    }

    // What an eye's laser and Blind's leave behind them for a moment is the beam: a light for every few pieces of it.
    private void Trail(GameMemory m, int i)
    {
        const int OfEye = 0x04, OfBlind = 0x0f, Piece = 7, Every = 3;
        int type = m.Get_garnish_type(i);
        if (type is not (OfEye or OfBlind))
            return;
        int x = m.Get_garnish_x_lo(i) | m.Get_garnish_x_hi(i) << 8, y = (m.Get_garnish_y_lo(i) | m.Get_garnish_y_hi(i) << 8) - 16;
        if (type == OfEye ? (m.Get_garnish_oam_flags(i) == 0 ? x : y) % (Piece * Every) >= Piece : i % Every != 0)
            return;
        _effect = Effect.EnemyFire;
        Set(300 + i, x + 4, y + 4, Glow.Fire, type == OfEye ? m.Get_garnish_floor(i) : m.link_is_on_lower_level, -1, BeamReach, true);
    }

    // The game has one sparkle for the arrows, the boomerang and the sword: what it came from, the nearest as it appears.
    private Effect Sparkle(GameMemory m, int slot, int x, int y)
    {
        const int Arrow = 0x09, Boomerang = 0x05;
        if (_sparkles[slot] is { } known)
            return known;
        var (from, near) = (Effect.SwordCharge, int.MaxValue);
        for (int i = 0; i < Weapons && !Charging(m); i++)
        {
            int far = Math.Abs((m.ancilla_x_lo[i] | m.ancilla_x_hi[i] << 8) - x) + Math.Abs((m.ancilla_y_lo[i] | m.ancilla_y_hi[i] << 8) - y);
            if (m.ancilla_type[i] is Arrow or Boomerang && far < near)
                (from, near) = (m.ancilla_type[i] == Arrow ? Effect.SilverArrows : Effect.Boomerang, far);
        }
        _sparkles[slot] = from;
        return from;
    }

    private void Bombos(GameMemory m, int last)
    {
        const int Done = 13, Burst = 8, Columns = 10, Bursts = 16;
        _effect = Effect.Bombos;
        if (m.bombos_var4 != 2)
        {
            for (int i = 0; i < Columns; i++)
                if (m.bombos_arr2[i] != Done && (m.bombos_var4 != 0 || i <= last))
                    Set(400 + i, (m.bombos_x_lo[i] | m.bombos_x_hi[i] << 8) + 8, m.bombos_y_lo[i] | m.bombos_y_hi[i] << 8, Glow.Fire, m.link_is_on_lower_level, -1);
            return;
        }
        for (int i = 0; i <= last && i < Bursts; i++)
            if (m.bombos_arr3[i] != Burst)
                Set(420 + i, m.bombos_x_coord[i], m.bombos_y_coord[i], Glow.Fire, m.link_is_on_lower_level, -1);
    }

    // Beardmo's Immersive Hyrule draws the sword's beam in the sword's color and says so. The game's own is blue with every sword.
    private static bool IsBeamOwn() => (AppContext.GetData("ImmersiveHyrule.IsSwordBeamOwn") as Func<bool>)?.Invoke() == true;

    /// <summary>The light of the sword he holds, if the player gave it other colors and a mod that draws its light in them says so; else null.</summary>
    public static (int Red, int Green, int Blue)? SwordColor { get; private set; }

    // As bright as those of the game's swords, whichever the color is: white and yellow have more of it than red or blue.
    private static (int, int, int)? Chosen()
    {
        const float Most = 112, Whole = 230;
        if ((AppContext.GetData("ImmersiveHyrule.SwordColor") as Func<float[]>)?.Invoke() is not { Length: >= 3 } c)
            return null;
        float red = Math.Clamp(c[0], 0, 1), green = Math.Clamp(c[1], 0, 1), blue = Math.Clamp(c[2], 0, 1), all = red + green + blue;
        float much = all * Most > Whole ? Whole / all : Most;
        return ((int)(red * much), (int)(green * much), (int)(blue * much));
    }

    // The Master Sword and those after it.
    private static bool Mighty(GameMemory m) => m.link_sword_type is >= 2 and <= 4;

    private const int ChargeStarts = 6, Charged = 48, Held = 9;

    private static bool Charging(GameMemory m) => m.button_b_frames == Held && m.link_spin_attack_step_counter >= ChargeStarts;

    // The sword as Link holds it back: a small glow that grows, all of the blade once it is charged, and a light that goes round with it
    // as he spins.
    private void Blade(GameMemory m)
    {
        const int Spinning = 3, SmallReach = 10, FullReach = 24, SpinReach = 30;
        bool spin = m.link_player_handler_state == Spinning, charging = Charging(m);
        _effect = Effect.SwordCharge;
        // (Turned off, the sword is as any other thing.)
        if (!_options.Lights(_effect) || !Mighty(m) || !spin && !charging || Flames.Sword(m) is not var (x, y))
            return;
        float much = Math.Clamp((m.link_spin_attack_step_counter - ChargeStarts) / (float)(Charged - ChargeStarts), 0, 1);
        int level = m.link_is_on_lower_level;
        if (spin)
            Flash(520, x, y, Glow.Blade, 1.6f, SpinReach, level, 0);
        else if (much >= 1)
            Flash(520, x, y, Glow.Blade, 1.15f + 0.15f * MathF.Sin(_beat * 0.3f), FullReach, level, 0);
        else
        {
            Flash(520, x, y, Glow.Blade, 0.45f + 0.35f * much, (int)(SmallReach + (FullReach - SmallReach) * 0.6f * much), level, 0);
            // (Not all of the blade yet.)
            _lit[520] = _lit[520] with { Here = false };
        }
    }

    // The Ether spell: the lightning comes down on Link, is a great orb there, and that parts into eight that fly around him and off.
    private void Ether(GameMemory m, int slot, int level)
    {
        const int Down = 0, Orb = 1, Segment = 16, Balls = 8, StrikeReach = 60;
        _effect = Effect.Ether;
        int step = m.ancilla_step[slot], left = (sbyte)m.ancilla_arr25[slot];
        if (step is Down or Orb)
        {
            int x = (m.ancilla_x_lo[slot] | m.ancilla_x_hi[slot] << 8) + 8, y = (short)(m.ancilla_y_lo[slot] | m.ancilla_y_hi[slot] << 8) + 8;
            // (A light for every two pieces of it.)
            for (int i = 0; i <= left; i += 2)
                Rise(460 + i, x, y - i * Segment, Glow.Ether, 1.8f, StrikeReach, level, -1);
            if (step == Orb)
                Rise(480, m.ether_x + 8, m.ether_y + 15, Glow.Ether, 2.4f, BombReach, level, -1);
            return;
        }
        for (int i = 0; i < Balls; i++)
        {
            // (All alike and evenly round him: their light stays in place as they fly, or the floor beneath would flicker.)
            double angle = i * 2 * Math.PI / Balls;
            Rise(490 + i, m.ether_x2 + (int)Math.Round(Math.Sin(angle) * m.ether_var2), m.ether_y3 - (int)Math.Round(Math.Cos(angle) * m.ether_var2), Glow.Ether, 1.8f, StrikeReach, level, -1);
        }
    }

    // The two walls of a blast, four at a time.
    private void BlastWall(GameMemory m)
    {
        const int Walls = 2, Each = 4, Stages = 11;
        for (int wall = 0; wall < Walls; wall++)
            if (m.Get_blastwall_var5(wall) is not 0 and var stage)
                for (int i = wall * Each; i < (wall + 1) * Each; i++)
                    Blast(440 + i, m.Get_blastwall_var11(i), m.Get_blastwall_var10(i), stage / (float)Stages, SmallReach, m.link_is_on_lower_level, -1);
    }

    // A flash: at once and at its brightest, then less and less. (gone: how far on it is, 0 to 1.)
    private void Blast(int key, int x, int y, float gone, int reach, int level, int thing)
    {
        _effect = Effect.Explosions;
        Flash(key, x, y, Glow.Blast, 2 - 1.5f * Math.Clamp(gone, 0, 1), reach, level, thing);
    }

    // A light that is there at once.
    private void Flash(int key, int x, int y, Glow of, float much, int reach, int level, int thing)
    {
        _now.Add(key);
        _from[key] = _effect;
        _lit[key] = new Spark(x, y, of, _options.Lights(_effect) ? much : 0, level == 1 ? 1 : 0, thing, true, reach);
    }

    // A light that swells, for what would dazzle all at once.
    private void Rise(int key, int x, int y, Glow of, float much, int reach, int level, int thing)
    {
        const int Frames = 16;
        float was = _lit.TryGetValue(key, out var old) && old.Of == of ? old.Much : 0;
        Flash(key, x, y, of, Math.Min(much, was + much / Frames), reach, level, thing);
    }

    private void Set(int key, int x, int y, Glow of, int level, int thing, int reach = Light.SparkLength, bool bead = false)
    {
        _now.Add(key);
        _from[key] = _effect;
        float much = _lit.TryGetValue(key, out var was) && was.Of == of ? was.Much : 0;
        _lit[key] = new Spark(x, y, of, _options.Lights(_effect) ? Math.Min(1, much + In) : 0, level == 1 ? 1 : 0, thing, true, reach, bead);
    }

    /// <summary>Those that reach the picture, places from an origin.</summary>
    public Spark[] Seen(int originX, int originY, Func<int, int, bool> matters)
    {
        if (_lit.Count == 0)
            return Array.Empty<Spark>();
        var view = Game.World.View;
        int midX = view.X + view.Width / 2, midY = view.Y + view.Height / 2;
        // (Indoors the game goes from room to room by the colors: on a black picture nothing shines.)
        float fade = Game.Memory.player_is_indoors != 0 ? Below.Fade : 1;
        var seen = new List<Spark>();
        foreach (var (key, s) in _lit.OrderBy(p => p.Value.Much <= 0).ThenBy(p => p.Value.Reach < Light.SparkLength / 2).ThenBy(p => p.Value.Shot > 0 && p.Value.Thing < 0).ThenBy(p => Math.Abs(p.Value.X - midX) + Math.Abs(p.Value.Y - midY)).ThenBy(p => p.Key))
        {
            if (seen.Count == Most)
                break;
            if (s.X < view.X - s.Reach || s.Y < view.Y - s.Reach || s.X > view.X + view.Width + s.Reach || s.Y > view.Y + view.Height + s.Reach)
                continue;
            var at = s with { X = s.X - originX, Y = s.Y - originY, Much = s.Much * fade * Light.Flicker(_beat * 2 + (s.Shot > 0 ? s.Shot : key) * 7) };
            if (matters(at.X, at.Y) && (s.Shot > 0 || !seen.Exists(o => o.Of == at.Of && o.Reach >= at.Reach && o.Much >= at.Much * 0.7f && Math.Abs(o.X - at.X) + Math.Abs(o.Y - at.Y) < Close)))
                seen.Add(at);
        }
        return seen.ToArray();
    }
}
