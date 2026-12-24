namespace ADA_MKII_Core.Glasses;

/// <summary>
/// Everything on the lens at one moment. Two lines of thought at most: it floats
/// in front of whatever the wearer is actually doing.
/// </summary>
/// <param name="Status">A word or two on what ADA is doing.</param>
/// <param name="Text">What was said, or empty.</param>
public sealed record GlassesScreen(string Status, string Text)
{
    /// <summary>
    /// About what fits on the lens at a comfortable size. Text up to
    /// <see cref="CaptionPage.Longest"/> is shown smaller.
    /// </summary>
    public const int ComfortableLength = 160;
}
