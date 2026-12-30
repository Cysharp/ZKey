using System.Text;

namespace ZKey;

// The slips of the finger a QWERTY keyboard produces, and what the keys could have been
// meant to be: a neighbouring key hit instead, a key that did not register, a key hit
// twice or brushed in passing, two keys in the wrong order.
public static class KeySlips
{
    // Key centres on the keyboard, in key widths: the row of A is set in by half a key, and
    // on this keyboard Z sits right below S.
    static readonly (string Keys, float Offset)[] keyRows = [("qwertyuiop", 0.5f), ("asdfghjkl", 1f), ("zxcvbnm", 2f)];
    static readonly Dictionary<char, string> neighbours = BuildNeighbours();

    // A key that did not register: any of these may be missing.
    const string Insertable = "aiueonkstrhmgdbzyw";
    // How much of the end of the reading is reconsidered, in characters.
    const int WindowLength = 7;

    // Where the reconsidered end of the reading begins: not inside a syllable.
    public static int WindowStart(string reading)
    {
        var start = Math.Max(0, reading.Length - WindowLength);
        while (start > 0 && (reading[start] is 'ゃ' or 'ゅ' or 'ょ' or 'ぁ' or 'ぃ' or 'ぅ' or 'ぇ' or 'ぉ' or 'ー' or 'ん' || Romaji.IsLetter(reading[start]) || Romaji.IsLetter(reading[start - 1]) || reading[start - 1] == 'っ')) start--;
        return start;
    }

    // What the keys could have been meant to be, with the slip somewhere in [from, to).
    public static IEnumerable<string> Edits(string keys, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            if (!neighbours.TryGetValue(keys[i], out var near)) continue;
            foreach (var c in near) yield return keys[..i] + c + keys[(i + 1)..];
        }
        for (var i = from; i <= to; i++)
        {
            foreach (var c in Insertable) yield return keys.Insert(i, c.ToString());
        }
        for (var i = from; i < to; i++) yield return keys.Remove(i, 1);
        for (var i = Math.Max(0, from - 1); i < to && i + 1 < keys.Length; i++)
        {
            if (keys[i] != keys[i + 1]) yield return keys[..i] + keys[i + 1] + keys[i] + keys[(i + 2)..];
        }
    }

    static Dictionary<char, string> BuildNeighbours()
    {
        var result = new Dictionary<char, string>();
        for (var row = 0; row < keyRows.Length; row++)
        {
            for (var i = 0; i < keyRows[row].Keys.Length; i++)
            {
                var near = new StringBuilder();
                for (var other = 0; other < keyRows.Length; other++)
                {
                    for (var j = 0; j < keyRows[other].Keys.Length; j++)
                    {
                        var distance = MathF.Abs(keyRows[row].Offset + i - keyRows[other].Offset - j);
                        if ((other == row && j != i && distance <= 1f) || (Math.Abs(other - row) == 1 && distance <= 0.75f)) near.Append(keyRows[other].Keys[j]);
                    }
                }
                result[keyRows[row].Keys[i]] = near.ToString();
            }
        }
        return result;
    }
}
