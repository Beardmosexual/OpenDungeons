namespace OpenInteriors;

/// <summary>
/// An answer the game takes from one mod only (what a shop sells, how an item looks), passed on to the mod that gave it with the
/// game's room in place of the copy. A mod that puts its own answer over this one, and asks it in turn, is not asked twice for one
/// question: the one before it is, so that two mods never ask each other without end.
/// </summary>
internal sealed class Asked<T> where T : Delegate
{
    private const int Most = 6;

    // The others' answers, the newest first.
    private readonly List<T> _others = new();
    private int _depth;
    private T _mine;

    /// <summary>What the game should ask now, in place of <paramref name="now"/>. Null: leave it as it is.</summary>
    public T Over(T now, T mine)
    {
        _mine ??= mine;
        if (now == null || now == _mine)
            return null;
        // (One of each: a mod may make its function anew every frame, and would push the others out.)
        _others.RemoveAll(o => o.Method == now.Method);
        _others.Insert(0, now);
        if (_others.Count > Most)
            _others.RemoveAt(Most);
        return _mine;
    }

    /// <summary>The answer of the one whose turn it is; the default when all have been asked.</summary>
    public TGiven Ask<TGiven>(Func<T, TGiven> question)
    {
        if (_depth >= _others.Count)
            return default;
        var one = _others[_depth++];
        try { return question(one); }
        finally { _depth--; }
    }
}
