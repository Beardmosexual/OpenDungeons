using System.Diagnostics;
using Triforge.Api;

namespace OpenInteriors;

/// <summary>A dungeon's map as it is for the player now: what is known of its rooms, and what is found in them.</summary>
public sealed class DungeonMap
{
    /// <summary>How small keys are counted: by the places the game has them in, by the ones Link has and has used, or not.</summary>
    public enum KeyCount { Places, Held, Hidden }

    /// <summary>The stats, from the top.</summary>
    public enum Row { Rooms, Chests, Keys, Doors, Boss }
    public const int Rows = 5;

    private const int BossBeaten = 0x800, AgahnimGone = 3, Tower = 4, LastDungeon = 13, Pyramid = 0x5b, Hole = 0x20;

    public readonly MapPlan Plan;
    public readonly MapScene Scene;
    public readonly bool HasMap, HasCompass, HasBigKey;
    public readonly KeyCount KeysBy;
    private readonly Tally _held;
    /// <summary>The floor Link is on, -1 for none, and his place on it.</summary>
    public readonly int Here = -1, HereX, HereY;
    public readonly bool BossDone;
    public int BossFloor => Plan.FloorOf(Plan.Boss);
    /// <summary>For each floor and row; the rooms' only once all of it is worked out.</summary>
    public readonly Tally[,] Found;
    public readonly bool[] Counted;
    /// <summary>Goes up as more of it is there to see.</summary>
    public int Version { get; private set; }

    private sealed class Work
    {
        public int Floor;
        public MapRoom Room;
        public uint[] Picture;
        public Task<MapShape> Shape;
        public Task<MapTile> Tile;
        public bool Counted, Done;
    }

    private readonly List<Work> _work = new();
    private readonly MapArt _art;
    private readonly Func<int, int> _kept;
    private readonly Func<int, int> _been;
    private (long R, long G, long B, long Count) _edge;

    /// <param name="kept">What is kept of a room of the game.</param>
    /// <param name="keysOf">The dungeons its small keys are for: the castle and its sewers share theirs.</param>
    /// <param name="been">The quarters of it he has been in.</param>
    public DungeonMap(MapPlan plan, MapArt art, MapPictures pictures, Func<int, int> kept, Func<int, int> been, (int Room, int X, int Y) link, KeyCount keys, IReadOnlyList<MapPlan> keysOf)
    {
        (Plan, _art, _kept, _been, KeysBy) = (plan, art, kept, been, keys);
        var m = Game.Memory;
        int bit = 0x8000 >> plan.Dungeon;
        (HasMap, HasCompass, HasBigKey) = ((m.link_dungeon_map & bit) != 0, (m.link_compass & bit) != 0, (m.link_bigkey & bit) != 0);
        BossDone = plan.Dungeon switch
        {
            Tower => m.sram_progress_indicator >= AgahnimGone,
            LastDungeon => (m.Get_save_ow_event_info(Pyramid) & Hole) != 0,
            _ => plan.Boss >= 0 && (kept(plan.Boss) & BossBeaten) != 0,
        };
        if (keys == KeyCount.Held)
            _held = Held(keysOf, kept);
        Scene = new MapScene(plan.Width, plan.Height, plan.Floors.Count);
        Found = new Tally[plan.Floors.Count, Rows];
        Counted = new bool[plan.Floors.Count];

        int shown = plan.Shown(link.Room);
        Here = plan.FloorOf(shown);
        var facts = plan.Floors.SelectMany(f => f.Rooms).ToDictionary(r => r.Room, r => new MapFacts(r.Room, Game.World.Rooms[(RoomId)r.Room].Original));
        for (int f = 0; f < plan.Floors.Count; f++)
        {
            var level = Scene.Levels[f];
            var box = (X0: int.MaxValue, Y0: int.MaxValue, X1: 0, Y1: 0);
            foreach (var room in plan.Floors[f].Rooms)
            {
                int x = (room.X - plan.Column) * MapShape.Side, y = (room.Y - plan.Row) * MapShape.Side, now = kept(room.Room);
                bool known = been(room.Room) != 0;
                Found[f, (int)Row.Chests] += facts[room.Room].Opened(now);
                Found[f, (int)Row.Keys] += facts[room.Room].Keys(now);
                Found[f, (int)Row.Doors] += facts[room.Room].Doors(facts.GetValueOrDefault, kept);
                int marks = level.Marks.Count;
                if (HasCompass && !known)
                {
                    for (int i = 0; i < facts[room.Room].Chests.Count; i++)
                        if (!facts[room.Room].IsOpen(i, now))
                        {
                            var c = facts[room.Room].Chests[i];
                            level.Marks.Add(c.Big ? new(x + c.X + 16, y + c.Y + 12, pictures.BigChest, 52) : new(x + c.X + 8, y + c.Y + 8, pictures.Chest, 30));
                        }
                    if (room.Room == plan.Boss && !BossDone)
                        level.Marks.Add(new(x + plan.BossX, y + plan.BossY, pictures.Skull, 44));
                }
                if (room.Room == shown)
                {
                    (HereX, HereY) = shown == link.Room ? (x + link.X, y + link.Y) : (x + MapShape.Side / 2, y + MapShape.Side / 2);
                    level.Marks.Add(new(HereX, HereY, pictures.Link, 40));
                }
                if (known || HasMap || level.Marks.Count > marks)
                    for (int q = 0; q < 4; q++)
                        if ((room.Quarters & 8 >> q) != 0)
                        {
                            int qx = x + q % 2 * 256, qy = y + q / 2 * 256;
                            box = (Math.Min(box.X0, qx), Math.Min(box.Y0, qy), Math.Max(box.X1, qx + 256), Math.Max(box.Y1, qy + 256));
                        }
                _work.Add(new Work { Floor = f, Room = room });
            }
            if (box.X1 > 0)
                level.Box = box;
            if (f == BossFloor)
                Found[f, (int)Row.Boss] = new(BossDone ? 1 : 0, 1);
        }
    }

    // The small keys Link has here and the doors he opened with one, of all there are. (Where they were found is not known.)
    private static Tally Held(IReadOnlyList<MapPlan> plans, Func<int, int> kept)
    {
        const int NoKeys = 0xff;
        var facts = plans.SelectMany(p => p.Floors).SelectMany(f => f.Rooms).Select(r => r.Room).Distinct()
            .ToDictionary(r => r, r => new MapFacts(r, Game.World.Rooms[(RoomId)r].Original));
        int all = facts.Values.Sum(f => f.Keys(0).All), used = facts.Values.Sum(f => f.Doors(facts.GetValueOrDefault, kept, true).Got);
        int has = Game.Memory.link_num_keys is var n && n == NoKeys ? 0 : n;
        return new(Math.Min(all, has + used), all);
    }

    public Tally Total(Row row) => row == Row.Keys && KeysBy == KeyCount.Held ? _held : Enumerable.Range(0, Plan.Floors.Count).Aggregate(new Tally(), (sum, f) => sum + Found[f, (int)row]);
    public bool AllCounted => Counted.All(c => c);

    /// <summary>Goes on with its rooms for some milliseconds, from the chosen floor down, then the ones above.</summary>
    public void Step(int chosen, double milliseconds)
    {
        var clock = Stopwatch.StartNew();
        foreach (var work in _work.Where(w => !w.Done))
            Finish(work);
        foreach (var work in _work.Where(w => w.Picture == null && !w.Done).OrderBy(w => w.Floor >= chosen ? w.Floor - chosen : 100 + chosen - w.Floor).ToList())
        {
            if (clock.Elapsed.TotalMilliseconds >= milliseconds)
                return;
            work.Shape ??= _art.Shape(work.Room);
            if (_been(work.Room.Room) != 0 && clock.Elapsed.TotalMilliseconds < milliseconds)
                work.Picture = _art.Now(work.Room.Room, _kept(work.Room.Room));
        }
    }

    private void Finish(Work work)
    {
        if (work.Shape is not { IsCompleted: true })
            return;
        int been = _been(work.Room.Room);
        var shape = work.Shape.Result;
        if (!work.Counted)
        {
            work.Counted = true;
            Found[work.Floor, (int)Row.Rooms] += new Tally(shape.Quarters.Count(q => (q & been) != 0), shape.Quarters.Count);
            Counted[work.Floor] = _work.TrueForAll(w => w.Floor != work.Floor || w.Counted);
        }
        if (been == 0 && !HasMap)
            work.Done = true;
        else if (been == 0 || work.Picture != null)
        {
            bool lowest = work.Floor == Plan.Floors.Count - 1;
            work.Tile ??= Task.Run(() => new MapTile(shape, work.Picture, i => (shape.Quarters[i] & been) != 0, HasMap, lowest));
            if (!work.Tile.IsCompleted)
                return;
            var tile = work.Tile.Result;
            Scene.Levels[work.Floor].Tiles[work.Room.X - Plan.Column, work.Room.Y - Plan.Row] = tile;
            _edge = (_edge.R + tile.Edge.R, _edge.G + tile.Edge.G, _edge.B + tile.Edge.B, _edge.Count + tile.Edge.Count);
            if (_edge.Count > 0)
                foreach (var level in Scene.Levels)
                    level.Edge = ((int)(_edge.R / _edge.Count), (int)(_edge.G / _edge.Count), (int)(_edge.B / _edge.Count));
            work.Done = true;
            Version++;
        }
    }

    public bool IsReady => _work.TrueForAll(w => w.Done);
}
