namespace ADA_MKII_Core.Contracts;

/// <summary>What one line of a briefing is about, so a display can weigh it.</summary>
public enum BriefingTopic
{
    Schedule = 0,

    /// <summary>Needs action or a decision: something imminent, or two events that collide.</summary>
    Attention = 1,

    Weather = 2,
    Memory = 3,
    Note = 4,
}

public sealed record BriefingLineDto(BriefingTopic Topic, string Text);

/// <summary>
/// The state of the user's day in a few sentences, written to be heard as much
/// as read: no symbols, no abbreviations a speech engine would stumble over.
/// </summary>
public sealed record BriefingDto(
    string Greeting,
    IReadOnlyList<BriefingLineDto> Lines,
    DateTimeOffset GeneratedUtc)
{
    /// <summary>The whole briefing as one utterance.</summary>
    public string ToSpeech() => string.Join(' ', Lines.Select(l => l.Text).Prepend(Greeting));
}
