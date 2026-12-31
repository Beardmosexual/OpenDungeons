using Triforge.Api;

namespace OpenInteriors;

/// <summary>What gives light and can be turned off by itself.</summary>
public enum Effect
{
    FireRod, IceRod, Bombos, Ether, Powder, Somaria, Byrna, LanternFlame, SilverArrows, Boomerang, SwordBeam, SwordCharge,
    Explosions, Burning, EnemyFire, EnemyMagic, Antifairies, Fairies,
}

/// <summary>What the player can set.</summary>
public sealed class Options
{
    public const string Title = "Beardmo's Open Dungeons";

    private readonly ModSettings _settings;
    public Options(ModSettings settings) => _settings = settings;

    /// <summary>Read once, as the game starts.</summary>
    public bool Joined { get => On("Joined"); set => _settings.Set("Joined", value); }
    public bool Hidden { get => On("Hidden"); set => _settings.Set("Hidden", value); }
    public bool FloorBelow { get => On("FloorBelow"); set => _settings.Set("FloorBelow", value); }
    public bool DarkTops { get => On("DarkTops"); set => _settings.Set("DarkTops", value); }
    public bool HdMap { get => On("HdMap"); set => _settings.Set("HdMap", value); }
    /// <summary>The map's floors on the right and what is found on the left.</summary>
    public bool SwapMap { get => _settings.Get("SwapMap", false); set => _settings.Set("SwapMap", value); }
    /// <summary>The live map is on the Map tab of Triforge's lower screen; off: Triforge's own.</summary>
    public bool LowerMap { get => On("LowerMap"); set => _settings.Set("LowerMap", value); }
    /// <summary>This Triforge has such a tab.</summary>
    public bool HasLowerMap { get; set; }
    /// <summary>The map counts small keys with the Randomizer too.</summary>
    public bool MovedKeys { get => _settings.Get("MovedKeys", false); set => _settings.Set("MovedKeys", value); }
    public int Darkness { get => _settings.Get("Darkness", 94); set => _settings.Set("Darkness", value); }
    public bool DoorLight { get => On("DoorLight"); set => _settings.Set("DoorLight", value); }
    public bool SolidBlocks { get => On("SolidBlocks"); set => _settings.Set("SolidBlocks", value); }
    public bool LivingBlocks { get => On("LivingBlocks"); set => _settings.Set("LivingBlocks", value); }
    public bool FireLight { get => On("FireLight"); set => _settings.Set("FireLight", value); }
    public bool Lantern { get => On("Lantern"); set => _settings.Set("Lantern", value); }
    public int LanternLight { get => _settings.Get("LanternLight", 100); set => _settings.Set("LanternLight", value); }
    public bool NoFlashes { get => On("NoFlashes"); set => _settings.Set("NoFlashes", value); }

    /// <summary>Whether a light is on: it, and all of them.</summary>
    public bool Lights(Effect effect) => FireLight && Gives(effect);
    private bool Gives(Effect effect) => On("Light." + effect);

    private bool On(string name) => _settings.Get(name, true);

    public ModMenu Menu()
    {
        var menu = new ModMenu(Title)
        .Header("Rooms")
        .Toggle("Open Dungeons", () => Joined, v => Joined = v, "No screen transitions. Restart the game to apply.")
        .Toggle("Hide unexplored rooms", () => Hidden, v => Hidden = v, "Rooms stay black until you reach them.", () => Joined)
        .Toggle("Dark wall tops", () => DarkTops, v => DarkTops = v, "Shades the tops of the walls in dungeons, caves and houses.")
        .Toggle("Show floor below in pits", () => FloorBelow, v => FloorBelow = v, "Shows the room you would fall into. Applies to the next room.")
        .Toggle("HD Dungeon Maps", () => HdMap, v => HdMap = v, "The map button shows the dungeon's real rooms. Off: the game's own map.")
        .Toggle("Swap Dungeon Map Panels", () => SwapMap, v => SwapMap = v, "Puts the floors on the right and the info on the left.", () => HdMap)
        .Toggle("Show Randomizer Key Count", () => MovedKeys, v => MovedKeys = v, "Counts the small keys you have and have used. Hidden with universal keys.", () => HdMap)
        ;
        if (HasLowerMap)
            menu.Toggle("Dungeon Map on Lower Screen", () => LowerMap, v => LowerMap = v, "This map on the lower screen's Map tab. Off: Triforge's own.", () => HdMap);
        menu.Header("Light")
        .Slider("Darkness", 50, 100, () => Darkness, v => Darkness = v, 2, "How dark unlit rooms and wall tops are.", v => $"{v} %")
        .Toggle("Light through doors", () => DoorLight, v => DoorLight = v, "Lit rooms light up dark ones.", () => Joined)
        .Toggle("Solid objects block light", () => SolidBlocks, v => SolidBlocks = v, "Walls, fences, pots and statues.")
        .Toggle("Living things block light", () => LivingBlocks, v => LivingBlocks = v, "Link, enemies and people.")
        .Toggle("Lantern light outdoors", () => Lantern, v => Lantern = v, "Also in houses and lit rooms.")
        .Slider("Lantern brightness", 20, 200, () => LanternLight, v => LanternLight = v, 10, "Outdoors and in lit rooms.", v => $"{v} %", () => Lantern)
        .Toggle("No screen flashes", () => NoFlashes, v => NoFlashes = v, "Lightning never flashes the whole screen.");
        menu.Header("Lighting effects")
            .Toggle("All lighting effects", () => FireLight, v => FireLight = v, "Turns off everything below at once.");
        void Add(Effect effect, string label, string help) =>
            menu.Toggle(label, () => Gives(effect), v => _settings.Set("Light." + effect, v), help, () => FireLight);
        Add(Effect.FireRod, "Fire Rod", "Its fireballs and flames.");
        Add(Effect.IceRod, "Ice Rod", "Its shots and sparkles.");
        Add(Effect.Bombos, "Bombos Medallion", "Its pillars of fire and explosions.");
        Add(Effect.Ether, "Ether Medallion", "Its lightning and orbs.");
        Add(Effect.Powder, "Magic Powder", "The sprinkled powder.");
        Add(Effect.Somaria, "Cane of Somaria", "Its shots.");
        Add(Effect.Byrna, "Cane of Byrna", "The ring around Link.");
        Add(Effect.LanternFlame, "Lantern flame", "The flame as Link uses it, not the lantern's beam.");
        Add(Effect.SilverArrows, "Silver Arrows", "In flight and where they hit.");
        Add(Effect.Boomerang, "Magical Boomerang", "The red one only.");
        Add(Effect.SwordBeam, "Sword beam", "Shot at full health.");
        Add(Effect.SwordCharge, "Sword charge and spin", "Master Sword and up.");
        Add(Effect.Explosions, "Explosions", "Bombs, bosses and blasts.");
        Add(Effect.Burning, "Burning things", "Enemies on fire and the Skull Woods entrance.");
        Add(Effect.EnemyFire, "Enemy fire", "Fireballs, lasers, fire bars and breath.");
        Add(Effect.EnemyMagic, "Enemy magic", "Beams, ice and lightning.");
        Add(Effect.Antifairies, "Antifairies", "The sparks that fly around.");
        Add(Effect.Fairies, "Fairies", "Small ones and the great ones.");
        return menu;
    }
}
