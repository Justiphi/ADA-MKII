using System.Text;
using System.Text.RegularExpressions;

namespace ADA_MKII_Core.Speech;

/// <summary>
/// Turns a written reply into something that can be said, a sentence at a time.
///
/// Feeding a synthesiser whole sentences as they arrive means ADA starts talking
/// after the first one rather than after the last, which on a long answer is the
/// difference between a conversation and a wait.
/// </summary>
public sealed partial class SpeechText
{
    /// <summary>A sentence shorter than this is joined to the next, so "Dr. Lee" and "3. Milk" stay whole.</summary>
    private const int ShortestSentence = 12;

    private readonly StringBuilder _pending = new();

    /// <summary>Takes the next piece of a reply and returns any sentences now ready to say.</summary>
    public IReadOnlyList<string> Push(string text)
    {
        _pending.Append(text);

        List<string>? ready = null;
        var from = 0;
        var buffer = _pending.ToString();

        for (var i = 0; i < buffer.Length - 1; i++)
        {
            // The character after must have arrived, or "3.5" would split when the
            // stream happens to pause at the point.
            var ends = buffer[i] == '\n' || (buffer[i] is '.' or '!' or '?' or '\u2026' && char.IsWhiteSpace(buffer[i + 1]));

            if (!ends || (buffer[i] != '\n' && i - from < ShortestSentence))
            {
                continue;
            }

            var sentence = ForSpeaking(buffer[from..(i + 1)]);
            from = i + 1;

            if (sentence.Length > 0)
            {
                (ready ??= []).Add(sentence);
            }
        }

        if (from > 0)
        {
            _pending.Remove(0, from);
        }

        return ready ?? (IReadOnlyList<string>)[];
    }

    /// <summary>Whatever is left once the reply is complete.</summary>
    public string Finish()
    {
        var rest = ForSpeaking(_pending.ToString());
        _pending.Clear();
        return rest;
    }

    /// <summary>
    /// Removes what reads well and sounds terrible: Markdown, web addresses, emoji.
    /// Returns an empty string when nothing sayable is left.
    /// </summary>
    public static string ForSpeaking(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = Link().Replace(text, "$1");
        text = WebAddress().Replace(text, "a link");
        text = text.Replace("\u00B0C", " degrees", StringComparison.Ordinal).Replace("\u00B0", " degrees", StringComparison.Ordinal);
        text = LineMarker().Replace(text, string.Empty);
        text = Emphasis().Replace(text, string.Empty);
        text = Unspeakable().Replace(text, " ");
        text = Whitespace().Replace(text, " ").Trim();

        return text.Any(char.IsLetterOrDigit) ? text : string.Empty;
    }

    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"https?://[^\s)]+")]
    private static partial Regex WebAddress();

    /// <summary>Headings, bullets and quotes. Numbered items keep their number, which is worth hearing.</summary>
    [GeneratedRegex(@"^\s*(#{1,6}|[-*+\u2022]|>)\s+", RegexOptions.Multiline)]
    private static partial Regex LineMarker();

    /// <summary>Underscores only at the edge of a word: my_file is a name, not emphasis.</summary>
    [GeneratedRegex(@"[*`~|]+|(?<!\w)_+|_+(?!\w)")]
    private static partial Regex Emphasis();

    /// <summary>Emoji and pictographs. Currency and maths symbols are left: synthesisers know them.</summary>
    [GeneratedRegex(@"[\p{Cs}\p{So}\uFE0F\u200D]+")]
    private static partial Regex Unspeakable();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
