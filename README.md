![Beardmo's Open Dungeons](docs/banner.webp)

# Beardmo's Open Dungeons

**Walk through the dungeons, caves and houses of A Link to the Past with no screen transitions.** A mod for [Triforge](https://github.com/Lejiww/Triforge).

184 rooms are joined into 72 open floors, with new lighting and an HD dungeon map made of the real rooms.

[Watch the showcase](#watch-the-showcase) · [What it does](#what-it-does) · [Install](#install) · [Settings](#settings) · [With the Randomizer](#with-the-randomizer) · [With Parallel Worlds](#with-parallel-worlds) · [Report a problem](#report-a-problem) · [Build it yourself](#build-it-yourself) · [Changes](CHANGELOG.md)

## Watch the showcase

[![Watch the showcase of Beardmo's Open Dungeons on YouTube](docs/video.jpg)](https://www.youtube.com/watch?v=JJl2QooQ6H4)

## What it does

### No more screen transitions

![Link walks from room to room with no transition](docs/walk.webp)

- Dungeon and cave rooms join into one floor that you walk through freely.
- Rooms stay black until you reach them, then fade in.
- Enemies wait until you enter their room.

Boss rooms, stairs and the ways outdoors still use the game's transitions.

### Pits show the real floor below

![The floor below, seen through the pits of the Tower of Hera](docs/pits.webp)

Look down a pit and you see the room you would fall into, as it is now and with its enemies. Fall in, and that's where you land.

![Link falls through a pit onto the floor below](docs/fall.webp)

### Light and shadow

![Link's lantern in a dark maze, with the light blocked by walls](docs/lantern.webp)

- Light spills through doorways, and walls, pots, statues and enemies cast shadows.
- Your lantern works everywhere, and walls block its light.
- Weapons, magic, fire and explosions light up what's around them.

![A bomb and its explosion light up a dark room](docs/bombs.webp)

![Six kinds of weapons and magic, each with its own light](docs/magic.jpg)

![Trinexx's fire and ice breath light up the room](docs/boss.webp)

### The HD dungeon map

![The HD map of the Tower of Hera, with its floors stacked](docs/map.webp)

The map button (X) shows the dungeon's real rooms as you have explored them, with the floors below stacked underneath.

- The Map outlines rooms you have not explored. The Compass shows their chests and the boss.
- It counts rooms, chests, keys, locked doors and the boss, for each floor and for the whole dungeon.
- Up and down change the floor, L and R zoom, X closes it.

## Install

1. Get [Triforge](https://github.com/Lejiww/Triforge), and set it up with your own copy of the game.
2. Open the mod browser in Triforge's launcher and look for **Beardmo's Open Dungeons**.
3. Add it to your profile, and play.

Back up your save first.

## Settings

Options > Mods > Beardmo's Open Dungeons > Settings. Every part has its own switch.

| Setting | What it does |
|---|---|
| Open Dungeons | Joins the rooms. Restart the game to apply. |
| Hide unexplored rooms | Rooms stay black until you reach them. |
| Dark wall tops | Shades the tops of walls in dungeons, caves and houses, and of the pillars in them. |
| Show floor below in pits | Shows the room you would fall into. |
| HD Dungeon Maps | Off brings back the game's own map. |
| Swap Dungeon Map Panels | Puts the floors on the right and the info on the left. |
| Show Randomizer Key Count | Counts the small keys you have and have used. |
| Darkness | How dark unlit rooms and wall tops are. |
| Light through doors | Lit rooms light up dark ones. |
| Solid objects block light | Walls, fences, pots and statues. |
| Living things block light | Link, enemies and people. |
| Lantern light outdoors | Also in houses and lit rooms, with its own brightness. |
| No screen flashes | Lightning never flashes the whole screen. |
| Lighting effects | A switch for each weapon, spell and fire, and one for all of them. |

Leave any dungeon before you turn off Open Dungeons or remove the mod. Save states made in a joined room need it on.

## With the Randomizer

Both can be on together, with shuffled enemies and pots too.

- The map leaves out the count of small keys, as they may have moved, and chests never show what is inside. "Show Randomizer Key Count" brings the count back, except with universal keys.
- Start a new game file. A chest opened with an older version has already given the game's own item.

## With Parallel Worlds

Open Dungeons also runs with the Parallel Worlds hack, once your Triforge has it as a game version. Its rooms are joined by what is in them:

- Rooms with a boss, small ones too, stay on their own.
- Its dungeons have no map, so the HD dungeon map stays closed.

## Report a problem

Open an [issue](../../issues) here, with `mods.log`, a screenshot or a short video, and the other mods you have on.

## Build it yourself

You need Windows, the .NET 9 SDK, and Triforge set up with your own copy of the game.

- `dotnet run` plays it.
- `dotnet publish -p:PublishProfile=Triforge` makes the `.tfmod` in `.triforge\Packages`.

Never share the `.triforge` folder: it holds your game data.

Each published version is a commit here with its number in the name, such as "Beardmo's Open Dungeons 2.0.22". The published packages are built against version 14.3 of Triforge's modding API, so they also run on older versions of Triforge.

## License

The code is under the [MIT license](LICENSE).

Fan-made, and not made, approved or supported by Nintendo. No game data is included: the mod reads everything from your own copy while it runs. The pictures here show the mod being played.
