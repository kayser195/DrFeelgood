using System.Text;

namespace DrFeelgood;

/// <summary>
/// Text cut into lines short enough for the Mods page's value boxes, which draw one line and do not wrap (MeitouClient's SettingsCanvas
/// DrawTextBox): the box is 328 units wide, or 212 in the narrow ("compact") layout. About 50 characters fit in the wide box, so about 32 fit in the
/// narrow one; <see cref="Max"/> keeps a margin below that for wide letters. Nothing is ever dropped: every character of the text is on a line.
/// </summary>
public static class Lines
{
    /// <summary>The longest line, in characters.</summary>
    public const int Max = 30;

    /// <summary>
    /// <paramref name="text"/> on lines of at most <paramref name="max"/> characters: broken at spaces, else after a path separator, else (a
    /// longer word) inside it. Whitespace runs become one space; an empty text gives no lines.
    /// </summary>
    public static List<string> Wrap(string text, int max = Max)
    {
        var lines = new List<string>();
        var line = new StringBuilder();
        foreach (string word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string piece in Pieces(word, max))
            {
                // A piece after a path separator joins the line without a space (it is part of the same word).
                bool continues = piece[0] == '\0';
                bool joined = continues && line.Length > 0;
                string bit = continues ? piece[1..] : piece;
                int need = line.Length == 0 ? bit.Length : line.Length + (joined ? 0 : 1) + bit.Length;
                if (need > max && line.Length > 0)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                }

                if (line.Length > 0 && !joined) line.Append(' ');
                line.Append(bit);
            }
        }

        if (line.Length > 0) lines.Add(line.ToString());
        return lines;
    }

    /// <summary>
    /// A word as pieces of at most <paramref name="max"/> characters: split after '/' or '\' where it is too long, then hard. Every piece but the
    /// first starts with '\0' (it continues the word).
    /// </summary>
    static IEnumerable<string> Pieces(string word, int max)
    {
        if (word.Length <= max)
        {
            yield return word;
            yield break;
        }

        var parts = new List<string>();
        int start = 0;
        for (int i = 0; i < word.Length; i++)
        {
            if (word[i] is not ('/' or '\\') || i == word.Length - 1) continue;
            parts.Add(word[start..(i + 1)]);
            start = i + 1;
        }
        parts.Add(word[start..]);

        bool first = true;
        foreach (string part in parts)
        {
            for (int at = 0; at < part.Length; at += max)
            {
                string chunk = part.Substring(at, Math.Min(max, part.Length - at));
                yield return first ? chunk : "\0" + chunk;
                first = false;
            }
        }
    }

    /// <summary><paramref name="text"/> in at most <paramref name="max"/> characters, ending in "…" when it was longer (for headlines only).</summary>
    public static string Fit(string text, int max = Max) => text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1).TrimEnd(), "…");
}
