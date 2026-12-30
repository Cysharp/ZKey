using System.Text;

namespace ZKey;

public sealed class ClipEntry(string text, long time, bool pinned)
{
    public string Text { get; } = text;
    // When it was copied or, once pinned, when it was pinned; milliseconds since the epoch.
    public long Time { get; set; } = time;
    // Pinned entries are never dropped.
    public bool Pinned { get; set; } = pinned;
}

// Texts copied while this keyboard was the active one, kept in a private file.
// Entries that are not pinned are limited in number and in age.
public sealed class ClipHistory(string path, TimeProvider? clock = null)
{
    const int FormatVersion = 1;
    const int MaxUnpinned = 20;
    const long LifetimeMs = 24L * 60 * 60 * 1000;
    // Longer texts are not kept; they can still be pasted from the chip.
    const int MaxTextLength = 10000;

    readonly List<ClipEntry> entries = [];

    // Pinned first, in the order they were pinned, so that each keeps its place;
    // then the others, newest first.
    public IReadOnlyList<ClipEntry> Entries => entries;

    public void Load()
    {
        entries.Clear();
        try
        {
            if (!File.Exists(path)) return;

            using var reader = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (reader.ReadInt32() != FormatVersion) return;
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var pinned = reader.ReadBoolean();
                var time = reader.ReadInt64();
                entries.Add(new ClipEntry(reader.ReadString(), time, pinned));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            // A damaged file only costs the history.
            entries.Clear();
        }
        Arrange(Now());
    }

    // A text that is already there moves to the top instead of being listed twice.
    public void Add(string text, long time)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxTextLength) return;

        var existing = entries.Find(e => e.Text == text);
        if (existing is not null)
        {
            // Copying a pinned text again changes nothing: it is already at hand.
            if (existing.Pinned || existing.Time >= time) return;
            existing.Time = time;
        }
        else
        {
            entries.Add(new ClipEntry(text, time, false));
        }
        Arrange(Now());
        Save();
    }

    public void TogglePin(ClipEntry entry)
    {
        entry.Pinned = !entry.Pinned;
        // Pinning puts the entry after the ones pinned before it. Unpinning starts its
        // lifetime over, or an old one would vanish at once.
        entry.Time = Now();
        Arrange(Now());
        Save();
    }

    public void Remove(ClipEntry entry)
    {
        if (!entries.Remove(entry)) return;
        Save();
    }

    public void ClearUnpinned()
    {
        if (entries.RemoveAll(e => !e.Pinned) == 0) return;
        Save();
    }

    // Drops what has expired. Returns true when something was dropped.
    public bool Prune()
    {
        var count = entries.Count;
        Arrange(Now());
        if (entries.Count == count) return false;
        Save();
        return true;
    }

    long Now() => (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();

    void Arrange(long now)
    {
        entries.RemoveAll(e => !e.Pinned && now - e.Time > LifetimeMs);
        entries.Sort((a, b) =>
        {
            if (a.Pinned != b.Pinned) return a.Pinned ? -1 : 1;
            return a.Pinned ? a.Time.CompareTo(b.Time) : b.Time.CompareTo(a.Time);
        });

        var unpinned = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Pinned || ++unpinned <= MaxUnpinned) continue;
            // Everything from here on is an older unpinned entry.
            entries.RemoveRange(i, entries.Count - i);
            break;
        }
    }

    void Save()
    {
        try
        {
            var temporary = path + ".tmp";
            using (var writer = new BinaryWriter(File.Create(temporary), Encoding.UTF8))
            {
                writer.Write(FormatVersion);
                writer.Write(entries.Count);
                foreach (var entry in entries)
                {
                    writer.Write(entry.Pinned);
                    writer.Write(entry.Time);
                    writer.Write(entry.Text);
                }
            }
            File.Move(temporary, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The history stays in memory; the next change tries again.
        }
    }
}
