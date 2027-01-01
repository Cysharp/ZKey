using System.Text;

namespace ZKey;

// The words the user chose by hand over what was proposed: a candidate picked from the
// strip, a segment changed during conversion. Mozc learns these by itself; this list is
// for live conversion, which would otherwise keep showing zenz's choice for the reading.
public sealed class LearnedWords
{
    const int Capacity = 300;
    const string FileName = "learned.tsv";

    // "Clear learned data" on the setup screen, which lives in the same process.
    public static event Action? Cleared;

    readonly string path;
    // Oldest first.
    readonly List<(string Reading, string Word)> pairs = [];

    LearnedWords(string path) => this.path = path;

    // The folder is the app's private files folder.
    public static LearnedWords Load(string filesDirectory)
    {
        var learned = new LearnedWords(PathIn(filesDirectory));
        try
        {
            if (File.Exists(learned.path))
            {
                foreach (var line in File.ReadAllLines(learned.path, Encoding.UTF8))
                {
                    if (line.Split('\t') is [{ Length: > 0 } reading, { Length: > 0 } word]) learned.pairs.Add((reading, word));
                }
            }
        }
        catch (Exception ex)
        {
            CoreLog.Warn("LearnedWords", ex.Message);
        }
        return learned;
    }

    public static void Clear(string filesDirectory)
    {
        File.Delete(PathIn(filesDirectory));
        Cleared?.Invoke();
    }

    public void Forget() => pairs.Clear();

    public void Add(string reading, string word)
    {
        if (reading.Length == 0 || word.Length == 0 || reading == word) return;
        Put(reading, word);
    }

    // The kana were asked for as they are, over what was proposed for them: they are the
    // word for their reading. Not a single one: that is in every other reading.
    public void AddKana(string reading)
    {
        if (reading.Length < 2) return;
        Put(reading, reading);
    }

    void Put(string reading, string word)
    {
        // One word for a reading: the latest choice replaces the earlier one.
        pairs.RemoveAll(p => p.Reading == reading);
        pairs.Add((reading, word));
        if (pairs.Count > Capacity) pairs.RemoveRange(0, pairs.Count - Capacity);
        Save();
    }

    // Returns false when the word was not among them.
    public bool Remove(string word)
    {
        if (pairs.RemoveAll(p => p.Word == word) == 0) return false;
        Save();
        return true;
    }

    public bool Contains(string word) => pairs.Exists(p => p.Word == word);

    // The learned words whose reading occurs somewhere in the reading.
    public void Collect(string reading, List<string> found)
    {
        foreach (var (key, word) in pairs)
        {
            if (reading.Contains(key, StringComparison.Ordinal) && !found.Contains(word)) found.Add(word);
        }
    }

    void Save()
    {
        try
        {
            var text = new StringBuilder();
            foreach (var (reading, word) in pairs) text.Append(reading).Append('\t').Append(word).Append('\n');
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            CoreLog.Warn("LearnedWords", ex.Message);
        }
    }

    static string PathIn(string filesDirectory) => Path.Combine(filesDirectory, FileName);
}
