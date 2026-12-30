using System.Text;

namespace ZKey;

// Romaji as the keys send it, and the kana an input method makes of it.
public static class Romaji
{
    const string Vowels = "aiueo";
    const int MaxSyllableKeys = 3;

    static readonly Dictionary<string, string> kanaOf = [];
    // Two ways to spell the same kana: nobody says which one the user types.
    static readonly Dictionary<string, string> hepburnOf = [];
    static readonly Dictionary<string, string> kunreiOf = [];

    static Romaji()
    {
        (string Keys, string Kana)[] rows =
        [
            ("", "あいうえお"), ("k", "かきくけこ"), ("s", "さしすせそ"), ("t", "たちつてと"), ("n", "なにぬねの"),
            ("h", "はひふへほ"), ("m", "まみむめも"), ("r", "らりるれろ"), ("g", "がぎぐげご"), ("z", "ざじずぜぞ"),
            ("d", "だぢづでど"), ("b", "ばびぶべぼ"), ("p", "ぱぴぷぺぽ"),
        ];
        foreach (var (keys, kana) in rows)
        {
            for (var i = 0; i < Vowels.Length; i++) Add(keys + Vowels[i], kana[i].ToString());
        }

        (string Keys, char Kana)[] contracted =
        [
            ("ky", 'き'), ("gy", 'ぎ'), ("sy", 'し'), ("zy", 'じ'), ("ty", 'ち'), ("dy", 'ぢ'), ("ny", 'に'),
            ("hy", 'ひ'), ("by", 'び'), ("py", 'ぴ'), ("my", 'み'), ("ry", 'り'),
        ];
        foreach (var (keys, kana) in contracted)
        {
            Add(keys + "a", kana + "ゃ");
            Add(keys + "u", kana + "ゅ");
            Add(keys + "o", kana + "ょ");
        }

        (string Keys, string Kana)[] others =
        [
            ("ya", "や"), ("yu", "ゆ"), ("yo", "よ"), ("wa", "わ"), ("wo", "を"), ("nn", "ん"),
            ("she", "しぇ"), ("che", "ちぇ"), ("je", "じぇ"), ("fa", "ふぁ"), ("fi", "ふぃ"), ("fe", "ふぇ"), ("fo", "ふぉ"),
            ("thi", "てぃ"), ("dhi", "でぃ"), ("wi", "うぃ"), ("we", "うぇ"),
            ("xa", "ぁ"), ("xi", "ぃ"), ("xu", "ぅ"), ("xe", "ぇ"), ("xo", "ぉ"), ("xya", "ゃ"), ("xyu", "ゅ"), ("xyo", "ょ"), ("xtu", "っ"),
            ("-", "ー"), (",", "、"), (".", "。"), ("!", "！"), ("?", "？"),
        ];
        foreach (var (keys, kana) in others) Add(keys, kana);

        // The spellings that differ. Added last: from here on only one of the two takes them.
        (string Hepburn, string Kunrei, string Kana)[] variants =
        [
            ("shi", "si", "し"), ("chi", "ti", "ち"), ("tsu", "tu", "つ"), ("fu", "hu", "ふ"), ("ji", "zi", "じ"),
            ("sha", "sya", "しゃ"), ("shu", "syu", "しゅ"), ("sho", "syo", "しょ"),
            ("cha", "tya", "ちゃ"), ("chu", "tyu", "ちゅ"), ("cho", "tyo", "ちょ"),
            ("ja", "zya", "じゃ"), ("ju", "zyu", "じゅ"), ("jo", "zyo", "じょ"),
        ];
        foreach (var (hepburn, kunrei, kana) in variants)
        {
            kanaOf[hepburn] = kana;
            hepburnOf[kana] = hepburn;
            kunreiOf[kana] = kunrei;
        }

        static void Add(string keys, string kana)
        {
            kanaOf[keys] = kana;
            hepburnOf[kana] = keys;
            kunreiOf[kana] = keys;
        }
    }

    public static bool IsLetter(char c) => c is >= 'a' and <= 'z';

    // Kana, with the letters that made none left where they are, the way Mozc shows them.
    public static string ToKana(string keys)
    {
        var kana = new StringBuilder(keys.Length);
        var i = 0;
        while (i < keys.Length)
        {
            var taken = 0;
            for (var length = Math.Min(MaxSyllableKeys, keys.Length - i); length > 0 && taken == 0; length--)
            {
                if (!kanaOf.TryGetValue(keys.Substring(i, length), out var syllable)) continue;
                kana.Append(syllable);
                taken = length;
            }
            if (taken > 0)
            {
                i += taken;
                continue;
            }

            var c = keys[i];
            var next = i + 1 < keys.Length ? keys[i + 1] : '\0';
            if (c == 'n' && next != '\0' && next != 'y' && !Vowels.Contains(next)) kana.Append('ん');
            else if (IsLetter(c) && c == next && c != 'n' && !Vowels.Contains(c)) kana.Append('っ');
            else kana.Append(c);
            i++;
        }
        return kana.ToString();
    }

    // The keys for some kana, and where in them each character's syllable begins and ends.
    public readonly record struct Spelling(string Keys, int[] Starts, int[] Ends);

    // The keys for the kana, in both spellings (one entry when they agree). Letters stay as
    // they are. Empty when a character has no keys known here.
    public static Spelling[] ToKeys(string kana)
    {
        if (ToKeys(kana, hepburnOf) is not { } hepburn) return [];

        var kunrei = ToKeys(kana, kunreiOf)!.Value;
        return hepburn.Keys == kunrei.Keys ? [hepburn] : [hepburn, kunrei];
    }

    static Spelling? ToKeys(string kana, Dictionary<string, string> keysOf)
    {
        var keys = new StringBuilder(kana.Length * 2);
        var starts = new int[kana.Length];
        var ends = new int[kana.Length];
        var i = 0;
        while (i < kana.Length)
        {
            var c = kana[i];
            var from = keys.Length;
            var length = 1;
            if (IsLetter(c))
            {
                keys.Append(c);
            }
            else if (c == 'っ' && Syllable(kana, i + 1, keysOf) is { } following && IsLetter(following.Keys[0]) && !Vowels.Contains(following.Keys[0]) && following.Keys[0] is not ('n' or 'x'))
            {
                // Written by doubling the consonant that follows.
                keys.Append(following.Keys[0]);
            }
            else if (Syllable(kana, i, keysOf) is { } syllable)
            {
                keys.Append(syllable.Keys);
                length = syllable.Length;
            }
            else
            {
                return null;
            }

            for (var j = 0; j < length; j++)
            {
                starts[i + j] = from;
                ends[i + j] = keys.Length;
            }
            i += length;
        }
        return new Spelling(keys.ToString(), starts, ends);
    }

    static (string Keys, int Length)? Syllable(string kana, int index, Dictionary<string, string> keysOf)
    {
        if (index + 1 < kana.Length && keysOf.TryGetValue(kana.Substring(index, 2), out var two)) return (two, 2);
        if (index < kana.Length && keysOf.TryGetValue(kana[index].ToString(), out var one)) return (one, 1);
        return null;
    }
}
