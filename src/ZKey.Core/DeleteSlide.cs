namespace ZKey;

// The arithmetic of the Backspace slide: how much each step of the slide deletes.
public static class DeleteSlide
{
    // How many characters each step deletes, counted back from the end of the text. The
    // first entry is 0, every next one reaches a word further. breaks are the word
    // boundaries of the text as a break iterator gives them; the two ends may be among
    // them or not. Blanks go with the word after them, so no step ends right after one;
    // a line break is a word of its own.
    public static int[] Stops(string text, IEnumerable<int> breaks)
    {
        var stops = new List<int> { 0 };
        foreach (var position in breaks.Append(0).Where(p => p >= 0 && p < text.Length).Distinct().OrderDescending())
        {
            if (position > 0 && IsBlank(text[position - 1])) continue;
            // Never between the two halves of one character.
            if (position > 0 && char.IsLowSurrogate(text[position]) && char.IsHighSurrogate(text[position - 1])) continue;
            stops.Add(text.Length - position);
        }
        return [.. stops];
    }

    // The same for the text after the cursor, where the slide deletes forwards: how many
    // characters each step deletes, counted from the start of the text. Blanks go with
    // the word before them here, so no step ends right before one.
    public static int[] StopsAfter(string text, IEnumerable<int> breaks)
    {
        var stops = new List<int> { 0 };
        foreach (var position in breaks.Append(text.Length).Where(p => p > 0 && p <= text.Length).Distinct().Order())
        {
            if (position < text.Length && IsBlank(text[position])) continue;
            // Never between the two halves of one character.
            if (position < text.Length && char.IsLowSurrogate(text[position]) && char.IsHighSurrogate(text[position - 1])) continue;
            stops.Add(position);
        }
        return [.. stops];
    }

    static bool IsBlank(char c) => c is ' ' or '\t' or '\u00A0' or '\u3000';
}
