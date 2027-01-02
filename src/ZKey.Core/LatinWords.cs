using System.Text;

namespace ZKey;

// Latin mode types straight into the editor: nothing is composed and nothing is changed
// unasked. What it offers is the rest of the word before the cursor, from three places:
// the user's dictionaries (their Latin spellings, and the other words written in Latin
// letters), the words the user typed before (LatinHistory), and a list of English words
// (LatinWordList). A word is looked up by its key: its letters in lower case, without the
// apostrophes, so "dont" finds "don't".
public static class LatinWords
{
    public const int MaxWordLength = 24;

    public static bool IsLetter(char c) => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z');

    public static bool IsWordChar(char c) => IsLetter(c) || c == '\'';

    // The word the text ends with, as far as it is typed: letters, with apostrophes
    // inside or at its end. Empty when there is none, and when the letters belong to
    // something that is no word: a number (3rd), a name in code (my_name).
    public static string WordAtEnd(string text)
    {
        var start = text.Length;
        while (start > 0 && IsWordChar(text[start - 1])) start--;
        if (start > 0 && IsJoined(text[start - 1])) return "";
        // An opening quote is not part of the word.
        while (start < text.Length && text[start] == '\'') start++;

        var length = text.Length - start;
        return length == 0 || length > MaxWordLength ? "" : text[start..];
    }

    // Kana and kanji are letters too, but a word can follow them directly.
    static bool IsJoined(char before) => before == '_' || (before < '\u3000' && char.IsLetterOrDigit(before));

    // Writes the key of the word and returns its length.
    public static int Key(ReadOnlySpan<char> word, Span<char> key)
    {
        var length = 0;
        foreach (var c in word)
        {
            if (c == '\'') continue;
            key[length++] = char.ToLowerInvariant(c);
        }
        return length;
    }

    // Whether the word's key begins with the key. The word can be of any length.
    public static bool Begins(ReadOnlySpan<char> key, ReadOnlySpan<char> word)
    {
        var at = 0;
        foreach (var c in word)
        {
            if (at == key.Length) return true;
            if (c == '\'') continue;
            if (char.ToLowerInvariant(c) != key[at]) return false;
            at++;
        }
        return at == key.Length;
    }

    enum Shape
    {
        AsIs,
        Capitalized,
        Upper,
    }

    // How the word is being typed says how it is to be written: "Mon" is the start of
    // "Monday" and of "Monitor", "MON" of "MONDAY".
    static Shape ShapeOf(string typed)
    {
        var letters = 0;
        var upper = 0;
        var firstUpper = false;
        foreach (var c in typed)
        {
            if (!IsLetter(c)) continue;
            if (char.IsAsciiLetterUpper(c))
            {
                upper++;
                if (letters == 0) firstUpper = true;
            }
            letters++;
        }

        if (upper == 0) return Shape.AsIs;
        if (upper == letters && letters >= 2) return Shape.Upper;
        return firstUpper && upper == 1 ? Shape.Capitalized : Shape.AsIs;
    }

    static string Shaped(string word, Shape shape) => shape switch
    {
        Shape.Upper => word.ToUpperInvariant(),
        Shape.Capitalized when char.IsAsciiLetterLower(word[0]) => char.ToUpperInvariant(word[0]) + word[1..],
        _ => word,
    };

    // The words the typed letters can become, the likeliest first, at most max of them.
    // Never the typed letters themselves: there is nothing to complete then.
    public static List<string> Complete(string typed, LatinWordList list, LatinHistory? history, UserWordIndex? user, int max)
    {
        List<string> found = [];
        Span<char> buffer = stackalloc char[MaxWordLength];
        if (typed.Length == 0 || typed.Length > MaxWordLength) return found;
        var key = buffer[..Key(typed, buffer)];
        if (key.Length == 0) return found;

        var shape = ShapeOf(typed);
        void Add(string word)
        {
            if (found.Count >= max) return;
            var shaped = Shaped(word, shape);
            if (shaped != typed && !found.Contains(shaped)) found.Add(shaped);
        }

        // The words written with the very letters typed (I, I'm, Monday) come first, unless
        // what is typed is a word as it stands: "were" is not waiting to become "we're".
        var (first, end) = list.Range(key);
        var same = first;
        while (same < end && list.KeyLength(same) == key.Length) same++;
        var isWord = false;
        for (var i = first; i < same; i++)
        {
            if (Shaped(list.Word(i), shape) == typed) isWord = true;
        }
        if (!isWord)
        {
            foreach (var index in Likeliest(list, first, same, max)) Add(list.Word(index));
        }

        // The words of the user's dictionaries are written as the user wrote them. They
        // get half of the room at most: a big dictionary has a word for every letter.
        if (user is not null)
        {
            var room = found.Count + Math.Max(1, max / 2);
            foreach (var word in user.LatinFor(key))
            {
                if (found.Count < Math.Min(max, room) && word != typed && !found.Contains(word)) found.Add(word);
            }
        }

        if (history is not null)
        {
            foreach (var word in history.WordsFor(key)) Add(word);
        }

        // Some of them are found already, or are what is typed, or differ only in a capital.
        foreach (var index in Likeliest(list, first, end, max + found.Count + 4)) Add(list.Word(index));
        return found;
    }

    // The entries of the range with the highest frequency, in that order; among equals the
    // shorter word, then the one that comes first.
    static int[] Likeliest(LatinWordList list, int first, int end, int count)
    {
        count = Math.Min(count, end - first);
        if (count <= 0) return [];

        var top = new int[count];
        var filled = 0;
        for (var i = first; i < end; i++)
        {
            if (filled == count && !Before(list, i, top[filled - 1])) continue;

            var at = filled < count ? filled++ : filled - 1;
            while (at > 0 && Before(list, i, top[at - 1]))
            {
                top[at] = top[at - 1];
                at--;
            }
            top[at] = i;
        }
        return top;
    }

    static bool Before(LatinWordList list, int a, int b)
    {
        var byFrequency = list.Frequency(b) - list.Frequency(a);
        if (byFrequency != 0) return byFrequency < 0;
        var byLength = list.KeyLength(a) - list.KeyLength(b);
        return byLength != 0 ? byLength < 0 : a < b;
    }

    // The word as it is remembered after it was typed: without the capital of a sentence's
    // first word and without the capitals of a word typed in upper case, when the list
    // knows the word in lower case. Null for what is no word to remember.
    public static string? Remembered(string typed, LatinWordList list)
    {
        var word = typed.Trim('\'');
        if (word.Length < 2 || word.Length > MaxWordLength) return null;
        foreach (var c in word)
        {
            if (!IsWordChar(c)) return null;
        }
        if (list.Contains(word)) return word;

        switch (ShapeOf(word))
        {
            case Shape.Capitalized:
                var lower = char.ToLowerInvariant(word[0]) + word[1..];
                if (list.Contains(lower)) return lower;
                break;
            case Shape.Upper:
                lower = word.ToLowerInvariant();
                if (list.Contains(lower)) return lower;
                var capitalized = word[0] + lower[1..];
                if (list.Contains(capitalized)) return capitalized;
                break;
        }
        return word;
    }
}

// The list of English words: one word a line, a tab, its frequency (0 to 255). The lines
// are in the order of the words' keys, so the words a key begins are next to each other.
// The text is kept as it was read, with an index into it: sixty thousand strings of their
// own would take twice the memory.
public sealed class LatinWordList
{
    public static readonly LatinWordList Empty = new("", [], [], []);

    readonly string text;
    readonly int[] starts;
    readonly byte[] lengths;
    readonly byte[] frequencies;

    LatinWordList(string text, int[] starts, byte[] lengths, byte[] frequencies)
    {
        this.text = text;
        this.starts = starts;
        this.lengths = lengths;
        this.frequencies = frequencies;
    }

    public int Count => starts.Length;

    public static LatinWordList Parse(string text)
    {
        var lines = 0;
        foreach (var c in text)
        {
            if (c == '\n') lines++;
        }

        var starts = new int[lines];
        var lengths = new byte[lines];
        var frequencies = new byte[lines];
        var count = 0;
        var position = 0;
        while (position < text.Length)
        {
            var lineEnd = text.IndexOf('\n', position);
            if (lineEnd < 0) break;

            var line = text.AsSpan(position, lineEnd - position).TrimEnd('\r');
            var tab = line.IndexOf('\t');
            // A line that is not a word and a number is left out.
            if (tab is > 0 and <= LatinWords.MaxWordLength && int.TryParse(line[(tab + 1)..], out var frequency))
            {
                starts[count] = position;
                lengths[count] = (byte)tab;
                frequencies[count] = (byte)Math.Clamp(frequency, 0, 255);
                count++;
            }
            position = lineEnd + 1;
        }

        if (count < lines)
        {
            Array.Resize(ref starts, count);
            Array.Resize(ref lengths, count);
            Array.Resize(ref frequencies, count);
        }
        return new LatinWordList(text, starts, lengths, frequencies);
    }

    public string Word(int index) => text.Substring(starts[index], lengths[index]);

    public int Frequency(int index) => frequencies[index];

    ReadOnlySpan<char> Span(int index) => text.AsSpan(starts[index], lengths[index]);

    public int KeyLength(int index)
    {
        var word = Span(index);
        return word.Length - word.Count('\'');
    }

    // The entries whose key begins with the key: from First up to, not including, End.
    public (int First, int End) Range(ReadOnlySpan<char> key) => (Bound(key, false), Bound(key, true));

    // The first entry that is not before the key or, past, the first one after all the
    // entries the key begins.
    int Bound(ReadOnlySpan<char> key, bool past)
    {
        var low = 0;
        var high = starts.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            var order = Compare(middle, key);
            if (order < 0 || (past && order == 0)) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    // Where the entry is in relation to the key: before it, begun by it (0), after it.
    int Compare(int index, ReadOnlySpan<char> key)
    {
        var at = 0;
        foreach (var c in Span(index))
        {
            if (c == '\'') continue;
            if (at == key.Length) return 0;
            var lower = char.ToLowerInvariant(c);
            if (lower != key[at]) return lower < key[at] ? -1 : 1;
            at++;
        }
        // The entry's key ran out first: it is shorter, which comes before.
        return at == key.Length ? 0 : -1;
    }

    // Whether the word is in the list, written exactly so.
    public bool Contains(ReadOnlySpan<char> word)
    {
        if (word.Length == 0 || word.Length > LatinWords.MaxWordLength) return false;

        Span<char> buffer = stackalloc char[LatinWords.MaxWordLength];
        var key = buffer[..LatinWords.Key(word, buffer)];
        var (first, end) = Range(key);
        // The entries with exactly this key are the first of those it begins.
        for (var i = first; i < end && KeyLength(i) == key.Length; i++)
        {
            if (Span(i).SequenceEqual(word)) return true;
        }
        return false;
    }
}

// The words typed in Latin mode, and how often. A word typed twice comes before the words
// of the list, whether the list has it or not: once can be a slip of the finger, or a
// word that is not needed again. The file is written when the keyboard goes away, not at
// every word.
public sealed class LatinHistory
{
    const int Capacity = 2000;
    // What goes when there are too many: the ones not typed for the longest time.
    const int Dropped = 200;
    const string FileName = "latin.tsv";

    // "Clear learned data" on the setup screen, which lives in the same process.
    public static event Action? Cleared;

    readonly string path;
    readonly Dictionary<string, (int Count, long Stamp)> words = new(StringComparer.Ordinal);
    long clock;
    bool dirty;

    LatinHistory(string path) => this.path = path;

    // The folder is the app's private files folder.
    public static LatinHistory Load(string filesDirectory)
    {
        var history = new LatinHistory(PathIn(filesDirectory));
        try
        {
            if (File.Exists(history.path))
            {
                foreach (var line in File.ReadAllLines(history.path, Encoding.UTF8))
                {
                    if (line.Split('\t') is not [{ Length: > 0 } word, var count, var stamp]) continue;
                    if (word.Length > LatinWords.MaxWordLength || !int.TryParse(count, out var times) || times < 1 || !long.TryParse(stamp, out var when)) continue;
                    history.words[word] = (times, when);
                    history.clock = Math.Max(history.clock, when);
                }
            }
        }
        catch (Exception ex)
        {
            CoreLog.Warn("LatinHistory", ex.Message);
        }
        return history;
    }

    public static void Clear(string filesDirectory)
    {
        File.Delete(PathIn(filesDirectory));
        Cleared?.Invoke();
    }

    public void Forget()
    {
        words.Clear();
        dirty = false;
    }

    // The word was typed, or picked from what was offered.
    public void Use(string word)
    {
        if (word.Length == 0 || word.Length > LatinWords.MaxWordLength) return;

        words[word] = (words.TryGetValue(word, out var known) ? known.Count + 1 : 1, ++clock);
        dirty = true;
        if (words.Count <= Capacity) return;

        var oldest = words.OrderBy(pair => pair.Value.Stamp).Take(Dropped).Select(pair => pair.Key).ToList();
        foreach (var old in oldest) words.Remove(old);
    }

    // How often the word was typed.
    public int Count(string word) => words.TryGetValue(word, out var known) ? known.Count : 0;

    // The word as it is kept, for one that is shown with the capitals of the moment.
    public string? Match(string shown)
    {
        if (words.ContainsKey(shown)) return shown;
        foreach (var word in words.Keys)
        {
            if (string.Equals(word, shown, StringComparison.OrdinalIgnoreCase)) return word;
        }
        return null;
    }

    // Returns false when the word was not among them.
    public bool Remove(string word)
    {
        if (!words.Remove(word)) return false;
        dirty = true;
        Save();
        return true;
    }

    // The words typed at least twice whose key begins with the key: the ones typed most
    // often first, among equals the one typed last.
    public List<string> WordsFor(ReadOnlySpan<char> key)
    {
        List<(string Word, int Count, long Stamp)> found = [];
        Span<char> buffer = stackalloc char[LatinWords.MaxWordLength];
        foreach (var (word, (count, stamp)) in words)
        {
            var wordKey = buffer[..LatinWords.Key(word, buffer)];
            if (!wordKey.StartsWith(key, StringComparison.Ordinal)) continue;
            if (count >= 2) found.Add((word, count, stamp));
        }

        found.Sort((a, b) => a.Count != b.Count ? b.Count.CompareTo(a.Count) : b.Stamp.CompareTo(a.Stamp));
        return found.ConvertAll(entry => entry.Word);
    }

    // Writes the file if anything changed since it was read or written.
    public void Save()
    {
        if (!dirty) return;
        dirty = false;
        try
        {
            if (words.Count == 0)
            {
                File.Delete(path);
                return;
            }

            var text = new StringBuilder();
            foreach (var (word, (count, stamp)) in words.OrderBy(pair => pair.Value.Stamp)) text.Append(word).Append('\t').Append(count).Append('\t').Append(stamp).Append('\n');
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            CoreLog.Warn("LatinHistory", ex.Message);
        }
    }

    static string PathIn(string filesDirectory) => Path.Combine(filesDirectory, FileName);
}
