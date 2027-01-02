using Triforge.Api;

namespace OpenInteriors;

/// <summary>Interiors with no screen transitions: rooms joined into one floor, revealed as Link gets to them.</summary>
public sealed class OpenInteriorsMod : Mod
{
    private Progress _progress;
    private Director _director;
    private Footsteps _steps;

    public override string Id => "OpenDungeons";
    public override string Name => Options.Title;
    public override Version Version => new(2, 0, 81);
    public override string Author => "Beardmo";
    public override string Description =>
        "Walk through dungeons, caves and houses with no screen transitions. Boss rooms, stairs and ways outdoors still change screens.\n" +
        "\n" +
        "ROOMS\n" +
        "- Rooms stay black until you reach them, then fade in.\n" +
        "- Enemies wait until you enter their room.\n" +
        "- Pits show the real floor below, with its enemies.\n" +
        "- The dungeon map shows the real rooms you have found, floor by floor.\n" +
        "\n" +
        "LIGHTING\n" +
        "- Light spills through doorways, and walls, objects and enemies cast shadows.\n" +
        "- Your lantern works everywhere.\n" +
        "- Weapons, magic, fire and explosions light up the room.\n" +
        "\n" +
        "Every effect has its own switch in the options.";

    public override void LoadServer(ModServer server) { }

    public override void Load(ModContext context)
    {
        var options = new Options(context.Settings);
        var maps = !options.Joined ? new() : Floors.Find(r => Hack.Played(Game.World.Rooms[(RoomId)r].Original))
            .Select(p => new FloorMap(p, r => Hack.Played(Game.World.Rooms[(RoomId)r].Original))).ToList();
        Floors.MakeSets();
        var builder = new Builder(maps);
        var ways = new Ways(builder, maps);
        context.Log($"{maps.Sum(m => m.Plan.Rooms.Length)} rooms joined into {maps.Count}");
        if (options.Joined)
            foreach (string line in Floors.Apart(maps, r => Game.World.Rooms[(RoomId)r].Original))
                context.Log(line);
        var shade = new Shade(options);
        var tops = new Tops();
        var hand = new InHand(options);
        var sparks = new Sparks(options);
        var loaded = new Loaded();
        _progress = new Progress(context, maps);
        // (Before the director: a pattern left out is no lower level to show.)
        var below = new Below(options, r => _director.Original(r), builder.Now, loaded, new Dwellers(options, (r, i) => _director.IsDead(r, i)));
        var director = _director = new Director(maps, _progress, options, context.FileData, context.Log, ways, shade, tops, hand, sparks, loaded);
        var outside = new Outside(shade, tops, hand, sparks, options, director.Original, loaded);
        director.Left = outside.Last;
        outside.Beside = () => director.Beside;
        var known = new Known(director.Original);
        var redFloor = new RedFloor(director.Original);

        var steps = _steps = new Footsteps(maps);

        FarShots.Install();
        Beardmo.EasterEggs.DeathPose.Add();
        context.AddMenu("Settings", options.Menu);
        var leaving = director.Leaving;
        Game.Events.Game.FileStarted.Subscribe(_ => { leaving.Clear(); Floors.MakeSets(); director.Leave(); _progress.Load(); steps.Load(context.FileData); });
        var blocks = new PushBlocks(context.Log);
        Game.Events.Game.StateLoaded.Subscribe(_ => { director.Loaded(context.FileData); blocks.Loaded(); steps.Load(context.FileData); });
        Game.Events.Game.Reset.Subscribe(_ => { leaving.Clear(); director.Leave(); });
        Game.Events.World.RoomEntered.Subscribe(_ => _progress.Push());
        // (Off again only if it was this mod that put it on: another may want it too.)
        bool calm = false;
        Game.Events.Frame.Starting.Subscribe(_ =>
        {
            if (options.NoFlashes != calm)
                Game.Rules.World.NoFlashes = calm = options.NoFlashes;
        });
        Game.Events.Frame.Starting.Subscribe(_ =>
        {
            blocks.Step();
            Cues.Before();
            director.Before();
            known.Before();
            director.Send();
        });
        Game.Events.Frame.Ended.Subscribe(_ =>
        {
            leaving.After();
            director.Back();
            hand.Step(Game.World.IsPlaying || Game.Memory.main_module_index == 0x0e);
            sparks.Step(Game.World.IsPlaying || Game.Memory.main_module_index == 0x0e);
            loaded.Step();
            known.After();
            redFloor.After();
            director.After();
            if (!director.IsUp)
                outside.After();
            else if (Game.Memory.submodule_index == 0)
                outside.Pass(director.Original(Game.Memory.dungeon_room_index));
            below.After(director.Floor, director.Corner.X, director.Corner.Y);
            // (Every frame: a state kept between two of them must change nothing, for another device or a replay may keep none.)
            if (Game.Memory.main_module_index > 5)
                _progress.Push();
        });
        // (After the handlers above: theirs come first.)
        var randomized = new Randomized(builder, maps, _progress, director, context.Log);
        randomized.Listen();
        var button = new MapButton(options, director, steps, builder.Now, () => randomized.IsOn, context.Log, shade.Paint);
        button.Listen();
        var live = new LiveMap(button);
        context.AddMenu("Dungeon map", () => new LiveMapPage(live));
        var lower = new LowerMap(options, live);
        Game.Events.Frame.Ended.Subscribe(_ => lower.Step());
        options.HasLowerMap = lower.IsThere;
        // (By its name: older versions of Triforge have no such thing.)
        typeof(ModContext).GetMethod("Offer", new[] { typeof(object) })?.Invoke(context, new object[] { new ForOthers(live) });
    }

    public override void OnSaving(ModFileData data)
    {
        _progress?.Save(data);
        _director?.Save(data);
        _steps?.Save(data);
    }
}
