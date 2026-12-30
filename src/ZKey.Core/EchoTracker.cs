namespace ZKey;

// Remembers the selection reports our own edits are about to cause.
//
// InputConnection edits are asynchronous: the editor answers each one later through
// onUpdateSelection, possibly after we have already sent the next edit, and it may merge
// several answers into one. Without bookkeeping, such a late answer looks like the user or
// the app touching the text. Reports are matched by shape (length of the composing region
// and where the cursor sits inside it) rather than by absolute position, so the tracker
// stays correct even when we do not know where in the document the cursor is.
sealed class EchoTracker(TimeProvider? clock = null)
{
    // No composing region.
    public const int NoComposition = -1;

    const long ExpiryMs = 1000;
    const int MaxPending = 16;

    readonly record struct Entry(int ComposingLength, int CursorOffset, long Time);

    readonly List<Entry> pending = [];

    // True while answers to our own edits are still outstanding.
    public bool HasPending
    {
        get
        {
            Expire();
            return pending.Count > 0;
        }
    }

    public void Expect(int composingLength, int cursorOffset)
    {
        Expire();
        if (pending.Count == MaxPending) pending.RemoveAt(0);
        pending.Add(new Entry(composingLength, cursorOffset, Now()));
    }

    // Returns true when the report is the answer to one of our edits. Answers to earlier
    // edits that the editor skipped are dropped along with it.
    public bool TryConsume(int composingLength, int cursorOffset)
    {
        Expire();
        for (var i = 0; i < pending.Count; i++)
        {
            if (pending[i].ComposingLength == composingLength && pending[i].CursorOffset == cursorOffset)
            {
                pending.RemoveRange(0, i + 1);
                return true;
            }
        }
        return false;
    }

    public void Clear() => pending.Clear();

    // Editors are not required to report every edit; do not wait for them forever.
    void Expire()
    {
        var cutoff = Now() - ExpiryMs;
        var expired = 0;
        while (expired < pending.Count && pending[expired].Time < cutoff) expired++;
        if (expired > 0) pending.RemoveRange(0, expired);
    }

    // Milliseconds on a clock that only goes forward.
    long Now() => clock is null ? Environment.TickCount64 : (long)clock.GetElapsedTime(0).TotalMilliseconds;
}
