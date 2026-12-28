using Triforge.Api;

namespace OpenInteriors;

/// <summary>
/// Link's shots go on to the edge of a wide picture. The game ends them at the edge of its own 256 pixels, and
/// tests no walls past it. Past there its own code is run with its view moved over the shot, and what it drew is put back in place.
/// </summary>
public sealed class FarShots : Behavior
{
    private const int Across = 256, Safe = 24, Off = 16, Weapons = 10;
    private const int Pieces = 128, PieceTable = 0x800, SizeTable = 0xa20;
    private readonly byte[] _before = new byte[Pieces * 5];

    public static void Install()
    {
        var far = new FarShots();
        foreach (var id in new[] { AncillaId.FireRodShot, AncillaId.IceRodShot, AncillaId.IceRodSparkle, AncillaId.SomariaBullet, AncillaId.SwordBeam, AncillaId.BeamHit, AncillaId.Arrow, AncillaId.ArrowInTheWall })
            Game.Ancillas[id].Behavior = far;
    }

    // The ice rod's sparkles are made with the low halves of their places only, all the game itself looks at: the rest is whatever was
    // there. They start where the shot is.
    public override void Start(Actor actor)
    {
        if (actor is not Ancilla { Id: AncillaId.IceRodSparkle })
            return;
        var m = Game.Memory;
        int x = Game.Link.X, y = Game.Link.Y;
        for (int i = 0; i < Weapons; i++)
            if (m.ancilla_type[i] is (byte)AncillaId.IceRodShot or (byte)AncillaId.IceRodWallHit)
                (x, y) = (m.ancilla_x_lo[i] | m.ancilla_x_hi[i] << 8, m.ancilla_y_lo[i] | m.ancilla_y_hi[i] << 8);
        actor.X = x + (sbyte)(actor.X - x);
        actor.Y = y + (sbyte)(actor.Y - y);
    }

    public override void Update(Actor actor)
    {
        var m = Game.Memory;
        // (The view, and the view as it is drawn, shaken by a quake.)
        ushort view = m.BG2HOFS_copy2, drawn = m.BG2HOFS_copy;
        int x = (short)(actor.X - view);
        if (x is >= Safe and < Across - Safe)
        {
            actor.RunOriginal();
            return;
        }
        var shown = Game.World.View;
        if (actor.X < shown.X - Off || actor.X > shown.X + shown.Width)
        {
            // Only what flies on is ended here: the rest has its own time.
            if (actor is Ancilla { Id: AncillaId.FireRodShot or AncillaId.IceRodShot or AncillaId.SomariaBullet or AncillaId.SwordBeam or AncillaId.Arrow } shot)
                shot.Remove();
            else
                actor.RunOriginal();
            return;
        }
        int over = x - Across / 2;
        for (int i = 0; i < _before.Length; i++)
            _before[i] = m.Byte(At(i));
        (m.BG2HOFS_copy2, m.BG2HOFS_copy) = ((ushort)(view + over), (ushort)(drawn + over));
        try
        {
            actor.RunOriginal();
        }
        finally
        {
            (m.BG2HOFS_copy2, m.BG2HOFS_copy) = (view, drawn);
        }
        for (int e = 0; e < Pieces; e++)
        {
            bool changed = false;
            for (int i = 0; i < 5; i++)
                changed |= _before[e * 5 + i] != m.Byte(At(e * 5 + i));
            if (!changed)
                continue;
            int size = m.Byte(SizeTable + e), at = (m.Byte(PieceTable + e * 4) | (size & 1) << 8) + over;
            m.SetByte(PieceTable + e * 4, (byte)at);
            m.SetByte(SizeTable + e, (byte)(size & ~1 | at >> 8 & 1));
        }
    }

    // A piece's five bytes: four together, its size apart.
    private static int At(int i) => i % 5 == 4 ? SizeTable + i / 5 : PieceTable + i / 5 * 4 + i % 5;
}
