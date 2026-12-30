using Triforge.Api;

namespace OpenInteriors;

/// <summary>What gives a shadow of its own: enemies, people, statues, what Link throws. Not what glows, is unseen or is under the ground, nor the
/// small bugs from holes in the wall: a swarm of them would be one black patch.</summary>
public static class Bodies
{
    private const int Statue = 0x1c, Switch = 0x1e, Antifairy = 0x15, Leever = 0x71, SpikeBlock = 0x8a, Bumper = 0x93, Zoro = 0x9c, Babasu = 0x9d, Thrown = 0xec;
    private const int Near = 24;

    /// <summary>Those in sight, places from an origin. <paramref name="skip"/>: those with no body.</summary>
    public static Body[] Seen(int originX, int originY, Func<Sprite, bool> skip, Func<float, float, bool> matters)
    {
        var view = Game.World.View;
        var bodies = new List<Body>();
        var middles = Game.Actors.Sprites.Where(s => s.Exists && s.State != SpriteState.Inactive).Select(s => (s.X + 8, s.Y - s.Z + 8)).ToList();
        var link = new Lazy<Figure>(Figure.OfLink);
        foreach (var s in Game.Actors.Sprites)
        {
            int type = (int)s.GameType;
            bool has = s.Kind is ActorKind.Enemy or ActorKind.Boss or ActorKind.Npc || type is Statue or Switch or SpikeBlock or Bumper or Thrown;
            bool living = type is not (Statue or Switch or SpikeBlock or Bumper or Thrown);
            if (!has || !s.Exists || s.State is not (SpriteState.Active or SpriteState.Carried or SpriteState.Stunned) || type is Antifairy or Zoro or Babasu || Sparks.Of(s) != 0
                || type == Leever && s.AiState == 0 || skip(s))
                continue;
            int x = s.X + 8, y = s.Y + 8;
            if (x < view.X - Near || y < view.Y - Near || x > view.X + view.Width + Near || y > view.Y + view.Height + Near || !matters(x - originX, y - originY))
                continue;
            bodies.Add(new Body(x - originX, y - originY, Math.Clamp((s.HitBox.Width + s.HitBox.Height) / 4f, 6, 16), s.Slot, Figure.Of(s, middles, link), living, s.Floor == 1 ? 1 : 0));
        }
        return bodies.ToArray();
    }
}
