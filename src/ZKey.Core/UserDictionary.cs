using System.Text;
using ZKey.Mozc;

namespace ZKey;

// One word of a user dictionary. Pos is Mozc's user_dictionary.UserDictionary.PosType, or
// one of the two kinds of our own for a Latin spelling (see UserDictionaryStore).
public readonly record struct UserWord(string Reading, string Word, int Pos, string Comment);

public sealed class UserDictionary(long id, string name)
{
    public long Id { get; } = id;
    public string Name { get; set; } = name;
    public bool Enabled { get; set; } = true;
    public List<UserWord> Words { get; } = [];
}

public readonly record struct ImportResult(int Added, int Duplicates, int Invalid);

// What the keyboard itself looks up while typing: the words whose reading is kana, by
// reading, and the Latin spellings, by the keys typed.
public sealed class UserWordIndex
{
    public static readonly UserWordIndex Empty = new();

    // More than one word for a reading: joined with tabs. An imported dictionary can hold
    // a hundred thousand readings, so there is no list for each.
    readonly Dictionary<string, string> words = [];
    readonly Dictionary<string, (string Spelling, bool Automatic)> spellings = [];
    // The registered words that begin with a Latin letter, whatever their reading: Latin
    // mode completes to them (see LatinWords).
    readonly HashSet<string> latin = [];
    int maxReadingLength;

    public int MaxSpellingLength { get; private set; }

    public bool HasWords => words.Count > 0;

    public bool HasSpellings => spellings.Count > 0;

    public void Add(UserWord word)
    {
        if (UserDictionaryStore.IsSpelling(word.Pos))
        {
            spellings[word.Reading] = (word.Word, word.Pos == UserDictionaryStore.PosSpellingAutomatic);
            MaxSpellingLength = Math.Max(MaxSpellingLength, word.Reading.Length);
            return;
        }
        if (word.Pos == UserDictionaryStore.PosSuppression) return;
        Add(word.Reading, word.Word);
    }

    public void Add(string reading, string word)
    {
        if (!words.TryGetValue(reading, out var known)) words[reading] = word;
        else if (Array.IndexOf(known.Split('\t'), word) < 0) words[reading] = known + "\t" + word;
        maxReadingLength = Math.Max(maxReadingLength, reading.Length);
        if (word.Length >= 2 && LatinWords.IsLetter(word[0])) latin.Add(word);
    }

    public bool TryGetSpelling(ReadOnlySpan<char> keys, out string spelling, out bool automatic)
    {
        var found = spellings.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(keys, out var entry);
        spelling = entry.Spelling ?? "";
        automatic = entry.Automatic;
        return found;
    }

    // Whether the keys are the beginning of a longer spelling.
    public bool ContinuesSpelling(ReadOnlySpan<char> keys)
    {
        foreach (var spelling in spellings.Keys)
        {
            if (spelling.Length > keys.Length && spelling.AsSpan().StartsWith(keys, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    // What Latin mode can complete the typed letters to. First the Latin spellings whose
    // keys, or whose own letters, begin with them: the shortest keys first. Then the other
    // registered words that are written so (MessagePack, whatever its reading is): the
    // shortest first. The key is lower case, without apostrophes (see LatinWords).
    public List<string> LatinFor(ReadOnlySpan<char> key)
    {
        List<(string Keys, string Spelling)> found = [];
        foreach (var (keys, (spelling, _)) in spellings)
        {
            if (keys.AsSpan().StartsWith(key, StringComparison.Ordinal) || LatinWords.Begins(key, spelling)) found.Add((keys, spelling));
        }
        found.Sort((a, b) => a.Keys.Length != b.Keys.Length ? a.Keys.Length.CompareTo(b.Keys.Length) : string.CompareOrdinal(a.Keys, b.Keys));
        var result = found.ConvertAll(entry => entry.Spelling);

        List<string> written = [];
        foreach (var word in latin)
        {
            if (LatinWords.Begins(key, word) && !result.Contains(word)) written.Add(word);
        }
        written.Sort((a, b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b));
        result.AddRange(written);
        return result;
    }

    // The registered words whose reading occurs somewhere in the reading.
    public void Collect(string reading, List<string> found)
    {
        if (words.Count == 0) return;

        var lookup = words.GetAlternateLookup<ReadOnlySpan<char>>();
        for (var start = 0; start < reading.Length; start++)
        {
            var longest = Math.Min(maxReadingLength, reading.Length - start);
            for (var length = 1; length <= longest; length++)
            {
                if (!lookup.TryGetValue(reading.AsSpan(start, length), out var known)) continue;
                foreach (var word in known.Split('\t'))
                {
                    if (!found.Contains(word)) found.Add(word);
                }
            }
        }
    }
}

// The user's dictionaries. They are kept as one tab-separated file each in the app's
// files; Mozc gets the enabled ones as its own user_dictionary.db, and the keyboard an
// index of them (UserWordIndex).
public sealed class UserDictionaryStore
{
    // user_dictionary.UserDictionary.PosType, the ones the code names.
    public const int PosNoun = 1;
    public const int PosSuppression = 44;
    // Our own: a spelling in Latin letters, looked up by the keys typed in Japanese mode.
    // It is only a candidate, or it takes the place of the composition while typing.
    public const int PosSpelling = 100;
    public const int PosSpellingAutomatic = 101;

    // Dictionaries up to this size are the user's own words: live conversion looks at them.
    public const int MaxIndexedWords = 5000;

    const int MaxFieldLength = 300;
    const string Header = "# ZKey user dictionary";
    const string DirectoryName = "dictionaries";
    const string MozcFileName = "user_dictionary.db";

    // Mozc's names for its parts of speech, as its own dictionary tool reads and writes
    // them. The index is the PosType.
    static readonly string[] PosNames =
    [
        "品詞なし", "名詞", "短縮よみ", "サジェストのみ", "固有名詞", "人名", "姓", "名", "組織", "地名",
        "名詞サ変", "名詞形動", "数", "アルファベット", "記号", "顔文字", "副詞", "連体詞", "接続詞", "感動詞",
        "接頭語", "助数詞", "接尾一般", "接尾人名", "接尾地名", "動詞ワ行五段", "動詞カ行五段", "動詞サ行五段", "動詞タ行五段", "動詞ナ行五段",
        "動詞マ行五段", "動詞ラ行五段", "動詞ガ行五段", "動詞バ行五段", "動詞ハ行四段", "動詞一段", "動詞カ変", "動詞サ変", "動詞ザ変", "動詞ラ変",
        "形容詞", "終助詞", "句読点", "独立語", "抑制単語",
    ];
    const string SpellingName = "英字表記";
    const string SpellingAutomaticName = "英字表記（自動）";

    // The kinds a word can be given on the editing screen, most used first.
    public static readonly int[] CommonPos = [1, 5, 6, 7, 9, 8, 4, 2, 3, 15, 14, 10, 11, 44, PosSpelling, PosSpellingAutomatic];

    // The dictionaries changed, or which of them are enabled. The keyboard lives in the
    // same process and on the same thread, so it hears of it at once.
    public static event Action? Changed;

    readonly string directory;
    readonly string mozcPath;

    public List<UserDictionary> Dictionaries { get; } = [];

    UserDictionaryStore(string filesDirectory)
    {
        directory = Path.Combine(filesDirectory, DirectoryName);
        mozcPath = Path.Combine(filesDirectory, "mozc", MozcFileName);
    }

    public static bool IsSpelling(int pos) => pos is PosSpelling or PosSpellingAutomatic;

    public static string PosName(int pos) => pos switch
    {
        PosSpelling => SpellingName,
        PosSpellingAutomatic => SpellingAutomaticName,
        >= 0 and < 45 => PosNames[pos],
        _ => PosNames[PosNoun],
    };

    // The folder is the app's private files folder.
    public static UserDictionaryStore Load(string filesDirectory)
    {
        var store = new UserDictionaryStore(filesDirectory);
        if (Directory.Exists(store.directory))
        {
            foreach (var path in Directory.GetFiles(store.directory, "*.tsv"))
            {
                try
                {
                    if (ReadFile(path) is { } dictionary) store.Dictionaries.Add(dictionary);
                }
                catch (Exception ex)
                {
                    CoreLog.Warn("UserDictionary", $"{path}: {ex.Message}");
                }
            }
        }
        store.Dictionaries.Sort((a, b) => a.Id.CompareTo(b.Id));
        return store;
    }

    // The index of the enabled dictionaries, for the keyboard. Read straight from the
    // files: the keyboard has no use for the dictionaries themselves, and a big imported
    // one would only pass through its memory.
    public static UserWordIndex LoadIndex(string filesDirectory)
    {
        var index = new UserWordIndex();
        var directory = Path.Combine(filesDirectory, DirectoryName);
        if (!Directory.Exists(directory)) return index;

        var words = new List<UserWord>();
        foreach (var path in Directory.GetFiles(directory, "*.tsv"))
        {
            try
            {
                AddToIndex(index, path, words);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // One file that cannot be read does not cost the words of the others.
                CoreLog.Warn("UserDictionary", $"{path}: {ex.Message}");
            }
        }
        return index;
    }

    static void AddToIndex(UserWordIndex index, string path, List<UserWord> words)
    {
        using var reader = new StreamReader(path, Encoding.UTF8);
        if (reader.ReadLine()?.Split('\t') is not [Header, "1", _]) return;

        // A big imported dictionary has everyday words too: in the index it would make
        // live conversion follow Mozc wherever the two differ. Mozc itself has it all.
        words.Clear();
        var big = false;
        while (reader.ReadLine() is { } line)
        {
            if (ParseLine(line) is not { } word) continue;
            if (IsSpelling(word.Pos)) index.Add(word);
            else if (!big) words.Add(word);

            if (words.Count > MaxIndexedWords)
            {
                big = true;
                words.Clear();
            }
        }
        foreach (var word in words) index.Add(word);
    }

    public UserDictionary Create(string name)
    {
        var id = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        while (Dictionaries.Exists(d => d.Id == id)) id++;

        var dictionary = new UserDictionary(id, name);
        Dictionaries.Add(dictionary);
        return dictionary;
    }

    // Writes the dictionary to its file. Publish it afterwards (WriteForMozc, then the
    // engine and NotifyChanged) to let Mozc and the keyboard know.
    public void Save(UserDictionary dictionary)
    {
        Directory.CreateDirectory(directory);
        var path = PathOf(dictionary);
        var temporary = path + ".tmp";
        using (var writer = new StreamWriter(temporary, false, new UTF8Encoding(false)))
        {
            writer.Write(Header);
            writer.Write('\t');
            writer.Write(dictionary.Enabled ? '1' : '0');
            writer.Write('\t');
            writer.Write(dictionary.Name);
            writer.Write('\n');
            foreach (var word in dictionary.Words) WriteWord(writer, word, word.Pos.ToString());
        }
        File.Move(temporary, path, overwrite: true);
    }

    public void Delete(UserDictionary dictionary)
    {
        Dictionaries.Remove(dictionary);
        File.Delete(PathOf(dictionary));
    }

    // Writes the enabled dictionaries as the user_dictionary.db Mozc reads. The Latin
    // spellings are our own: Mozc does not get them.
    public void WriteForMozc()
    {
        var storage = new ProtoWriter();
        foreach (var dictionary in Dictionaries)
        {
            if (!dictionary.Enabled) continue;

            // user_dictionary.UserDictionary { id = 1; name = 3; repeated Entry entries = 4; }
            var message = new ProtoWriter();
            message.WriteVarint(1, (ulong)dictionary.Id);
            message.WriteString(3, dictionary.Name);
            foreach (var word in dictionary.Words)
            {
                if (IsSpelling(word.Pos)) continue;

                // Entry { key = 1; value = 2; comment = 4; pos = 5; }
                var entry = new ProtoWriter();
                entry.WriteString(1, word.Reading);
                entry.WriteString(2, word.Word);
                if (word.Comment.Length > 0) entry.WriteString(4, word.Comment);
                entry.WriteVarint(5, (ulong)word.Pos);
                message.WriteMessage(4, entry);
            }
            // UserDictionaryStorage { repeated UserDictionary dictionaries = 2; }
            storage.WriteMessage(2, message);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(mozcPath)!);
        var temporary = mozcPath + ".tmp";
        File.WriteAllBytes(temporary, storage.ToArray());
        File.Move(temporary, mozcPath, overwrite: true);
    }

    // Tells the keyboard that the dictionaries are not what they were.
    public static void NotifyChanged() => Changed?.Invoke();

    // Adds the words of a dictionary file. Understood: the tab-separated text of Mozc and
    // Google Japanese Input (reading, word, part of speech, comment), the same with fewer
    // columns, Microsoft IME's and ATOK's text exports, and Gboard's personal dictionary
    // (shortcut, word, locale). UTF-8, UTF-16 with a byte order mark, or Shift_JIS.
    public static ImportResult Import(Stream stream, UserDictionary target)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var text = Decode(buffer.ToArray());

        var known = new HashSet<UserWord>(target.Words.Count);
        foreach (var word in target.Words) known.Add(word with { Comment = "" });

        var added = 0;
        var duplicates = 0;
        var invalid = 0;
        var gboard = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line[0] == '#')
            {
                if (line.StartsWith("# Gboard Dictionary", StringComparison.Ordinal)) gboard = true;
                continue;
            }
            // The header lines of Microsoft IME's and ATOK's exports.
            if (line[0] == '!') continue;

            var fields = line.Split('\t');
            if (fields.Length < 2)
            {
                invalid++;
                continue;
            }

            // Gboard has no part of speech; its third column is the language.
            var pos = gboard || fields.Length < 3 ? PosNoun : ParsePos(fields[2].Trim());
            var comment = !gboard && fields.Length >= 4 ? fields[3].Trim() : "";
            if (Normalize(fields[0], fields[1], pos, comment) is not { } word)
            {
                invalid++;
                continue;
            }
            if (!known.Add(word with { Comment = "" }))
            {
                duplicates++;
                continue;
            }
            target.Words.Add(word);
            added++;
        }
        return new ImportResult(added, duplicates, invalid);
    }

    // The dictionary as the tab-separated text Mozc's and Google Japanese Input's
    // dictionary tools import: reading, word, part of speech, comment. UTF-8.
    public static void Export(UserDictionary dictionary, Stream stream)
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        foreach (var word in dictionary.Words) WriteWord(writer, word, PosName(word.Pos));
    }

    // The word as it can be stored, or null when it cannot: the reading has to be kana (or,
    // for a Latin spelling, the letters typed), and neither field may be empty or too long.
    public static UserWord? Normalize(string reading, string word, int pos, string comment)
    {
        word = Clean(word);
        comment = Clean(comment);
        reading = NormalizeReading(Clean(reading));
        if (reading.Length == 0 || word.Length == 0) return null;
        if (Encoding.UTF8.GetByteCount(reading) > MaxFieldLength || Encoding.UTF8.GetByteCount(word) > MaxFieldLength) return null;
        if (comment.Length > MaxFieldLength) comment = comment[..MaxFieldLength];

        if (IsSpelling(pos))
        {
            reading = reading.ToLowerInvariant();
            foreach (var c in reading)
            {
                if (c is < 'a' or > 'z') return null;
            }
            return reading.Length < 2 ? null : new UserWord(reading, word, pos, comment);
        }

        foreach (var c in reading)
        {
            if (!IsReadingCharacter(c)) return null;
        }
        return new UserWord(reading, word, pos is >= 0 and < 45 ? pos : PosNoun, comment);
    }

    // What Mozc accepts in a reading (user_dictionary_util.cc).
    static bool IsReadingCharacter(char c) => c is (>= '\u0021' and <= '\u007E') or (>= '\u3041' and <= '\u3096') or '\u309B' or '\u309C'
        or '\u30FB' or '\u30FC' or '\u3001' or '\u3002' or (>= '\u300C' and <= '\u300F') or '\u301C';

    // Full-width letters and digits become half-width, katakana hiragana.
    static string NormalizeReading(string reading) => string.Create(reading.Length, reading, (span, source) =>
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = source[i];
            span[i] = c switch
            {
                >= '\uFF01' and <= '\uFF5E' => (char)(c - 65248),
                >= '\u30A1' and <= '\u30F6' => (char)(c - 96),
                _ => c,
            };
        }
    });

    static string Clean(string field) => field.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

    // The part of speech by its name in Mozc, or by the nearest one for the names other
    // input methods use. A noun when nothing fits.
    static int ParsePos(string name)
    {
        if (name.Length == 0) return PosNoun;
        if (name == SpellingName) return PosSpelling;
        if (name == SpellingAutomaticName) return PosSpellingAutomatic;
        if (int.TryParse(name, out var number)) return number is (>= 0 and < 45) or PosSpelling or PosSpellingAutomatic ? number : PosNoun;

        var exact = Array.IndexOf(PosNames, name);
        if (exact >= 0) return exact;

        if (name.Contains("抑制")) return PosSuppression;
        if (name.Contains("短縮")) return 2;
        if (name.Contains("サジェスト")) return 3;
        if (name.Contains("顔文字")) return 15;
        if (name.Contains("人名")) return 5;
        if (name.Contains("地名")) return 9;
        if (name.Contains("組織")) return 8;
        if (name.Contains('姓')) return 6;
        if (name.Contains("固有")) return 4;
        if (name.Contains("サ変") || name.Contains("さ変")) return 10;
        if (name.Contains("形動")) return 11;
        if (name.Contains("記号")) return 14;
        if (name.Contains("副詞")) return 16;
        if (name.Contains("形容詞")) return 40;
        return PosNoun;
    }

    static string Decode(byte[] data)
    {
        if (data.Length >= 3 && data[0] == 239 && data[1] == 187 && data[2] == 191) return Encoding.UTF8.GetString(data, 3, data.Length - 3);
        if (data.Length >= 2 && data[0] == 255 && data[1] == 254) return Encoding.Unicode.GetString(data, 2, data.Length - 2);
        if (data.Length >= 2 && data[0] == 254 && data[1] == 255) return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2);

        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(data);
        }
        catch (DecoderFallbackException)
        {
            // Not UTF-8: the older exports are Shift_JIS.
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(932).GetString(data);
        }
    }

    static void WriteWord(TextWriter writer, UserWord word, string pos)
    {
        writer.Write(word.Reading);
        writer.Write('\t');
        writer.Write(word.Word);
        writer.Write('\t');
        writer.Write(pos);
        if (word.Comment.Length > 0)
        {
            writer.Write('\t');
            writer.Write(word.Comment);
        }
        writer.Write('\n');
    }

    static UserDictionary? ReadFile(string path)
    {
        if (!long.TryParse(Path.GetFileNameWithoutExtension(path), out var id)) return null;

        using var reader = new StreamReader(path, Encoding.UTF8);
        var header = reader.ReadLine()?.Split('\t');
        if (header is not [Header, var enabled, var name]) return null;

        var dictionary = new UserDictionary(id, name) { Enabled = enabled == "1" };
        while (reader.ReadLine() is { } line)
        {
            if (ParseLine(line) is { } word) dictionary.Words.Add(word);
        }
        return dictionary;
    }

    static UserWord? ParseLine(string line)
    {
        var fields = line.Split('\t');
        if (fields.Length < 3 || !int.TryParse(fields[2], out var pos)) return null;
        return new UserWord(fields[0], fields[1], pos, fields.Length >= 4 ? fields[3] : "");
    }

    string PathOf(UserDictionary dictionary) => Path.Combine(directory, dictionary.Id + ".tsv");
}
