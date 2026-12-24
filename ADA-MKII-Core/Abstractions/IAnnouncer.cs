namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// What to do about something the user said, or null when it was not an answer to
/// an alert. The task's result is what ADA says back, if anything.
/// </summary>
/// <param name="words">What was said: lowercase, without punctuation.</param>
/// <param name="addressed">Whether it was certainly meant for ADA, rather than overheard.</param>
public delegate Func<Task<string?>>? AlertAnswer(string words, bool addressed);

/// <summary>Lets ADA speak without having been spoken to.</summary>
public interface IAnnouncer
{
    /// <summary>False when this device cannot speak, or the user has turned voice off.</summary>
    bool CanSpeak { get; }

    /// <summary>
    /// Says something once ADA has finished whatever she is doing, and completes when
    /// it has been said, was interrupted, or could not be. Cancelling silences it and
    /// completes normally.
    /// </summary>
    Task SayAsync(string text, CancellationToken cancellationToken);

    /// <summary>Offers everything heard to <paramref name="answer"/> before it is treated as a request.</summary>
    void AnswerWith(AlertAnswer? answer);
}
