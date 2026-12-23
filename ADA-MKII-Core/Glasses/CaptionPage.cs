namespace ADA_MKII_Core.Glasses;

/// <summary>
/// Captions for a small display: sentences gather on it as they are spoken, and a
/// sentence that does not fit starts a fresh page. The words on show are therefore
/// always the ones being heard, however long the whole answer is.
/// </summary>
public sealed class CaptionPage
{
    /// <summary>The longest text a page ever holds. A single sentence beyond it is cut, and still heard in full.</summary>
    public const int Longest = 320;

    public string Text { get; private set; } = string.Empty;

    public void Add(string sentence)
    {
        ArgumentNullException.ThrowIfNull(sentence);

        var together = Text.Length == 0 ? sentence : $"{Text} {sentence}";
        Text = together.Length <= GlassesScreen.ComfortableLength ? together : Fit(sentence);
    }

    public void Clear() => Text = string.Empty;

    /// <summary>Cuts at a word, with an ellipsis to show that there was more.</summary>
    public static string Fit(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length <= Longest)
        {
            return text;
        }

        var end = text.LastIndexOf(' ', Longest - 1);
        return string.Concat(text.AsSpan(0, end > 0 ? end : Longest - 1), "\u2026");
    }
}
