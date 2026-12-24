using System.Text;

namespace ADA_MKII_Core.Speech;

/// <summary>
/// Finds ADA's name in a transcript, and what was asked after it.
///
/// Forgiving by one letter per word, because "Ada" is a short, uncommon name and a
/// recogniser writes it as Ida, Eda, Aida or Adah about as readily. The price is
/// that somebody called Adam can wake her.
/// </summary>
public sealed class WakePhrase
{
    public const string Default = "hey ada";

    private readonly string[] _words;

    public WakePhrase(string phrase)
    {
        _words = [.. Words(phrase).Select(w => w.Text)];

        if (_words.Length == 0)
        {
            _words = [.. Words(Default).Select(w => w.Text)];
        }
    }

    /// <summary>
    /// Whether the phrase was said. <paramref name="command"/> is everything after
    /// it, as transcribed, and empty when the phrase was all there was.
    /// </summary>
    public bool TryMatch(string transcript, out string command)
    {
        ArgumentNullException.ThrowIfNull(transcript);

        var heard = Words(transcript);

        for (var start = 0; start + _words.Length <= heard.Count; start++)
        {
            var matched = true;

            for (var i = 0; matched && i < _words.Length; i++)
            {
                matched = Sounds(_words[i], heard[start + i].Text);
            }

            if (matched)
            {
                command = transcript[heard[start + _words.Length - 1].End..].TrimStart(' ', ',', '.', '!', '?', ';', ':', '-').TrimEnd();
                return true;
            }
        }

        command = string.Empty;
        return false;
    }

    /// <summary>
    /// Lowercase words separated by single spaces, so that "Never mind." and
    /// "never mind" compare equal.
    /// </summary>
    public static string Normalise(string text) => string.Join(' ', Words(text).Select(w => w.Text));

    private static bool Sounds(string expected, string heard)
    {
        if (string.Equals(expected, heard, StringComparison.Ordinal))
        {
            return true;
        }

        // One edit in a two-letter word is half the word.
        return expected.Length >= 3 && heard.Length >= 3 && WithinOneEdit(expected, heard);
    }

    private static bool WithinOneEdit(string a, string b)
    {
        if (a.Length > b.Length)
        {
            (a, b) = (b, a);
        }

        if (b.Length - a.Length > 1)
        {
            return false;
        }

        var i = 0;

        while (i < a.Length && a[i] == b[i])
        {
            i++;
        }

        return a.Length == b.Length
            ? i == a.Length || a.AsSpan(i + 1).SequenceEqual(b.AsSpan(i + 1))
            : a.AsSpan(i).SequenceEqual(b.AsSpan(i + 1));
    }

    private static List<(string Text, int End)> Words(string text)
    {
        var words = new List<(string, int)>();
        var word = new StringBuilder();

        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && char.IsLetterOrDigit(text[i]))
            {
                word.Append(char.ToLowerInvariant(text[i]));
            }
            else if (i < text.Length && text[i] is '\'' or '\u2019' && word.Length > 0)
            {
                // "that's" is one word, and compares equal to "thats".
            }
            else if (word.Length > 0)
            {
                words.Add((word.ToString(), i));
                word.Clear();
            }
        }

        return words;
    }
}
