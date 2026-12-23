using System.Globalization;

namespace ADA_MKII_Core.Abstractions;

/// <summary>One thing somebody said.</summary>
/// <param name="Text">The transcript.</param>
/// <param name="StartedAt">
/// When they started speaking, as a <see cref="TimeProvider.GetTimestamp"/>
/// value. Transcription takes seconds on a phone, so judging whether a follow-up
/// came in time by when its transcript arrived would reject prompt answers.
/// </param>
public sealed record Utterance(string Text, long StartedAt);

/// <summary>
/// Continuous listening: a stream of whatever is said near the device.
///
/// Distinct from <see cref="ISpeechToTextService"/>, which answers "what did the
/// user just say after pressing the button". This one never finishes, and does
/// not know or care whether anything it hears was meant for ADA.
/// </summary>
public interface IUtteranceSource
{
    bool IsSupported { get; }

    /// <summary>
    /// Whether it is worth listening while ADA is talking. False where she would
    /// only hear herself.
    /// </summary>
    bool HearsWhileSpeaking { get; }

    /// <summary>
    /// Whether what it hears stays on the device. Where it does not, the UI says so
    /// beside the switch, because this hears everything and not only the wake phrase.
    /// </summary>
    bool KeepsAudioOnDevice { get; }

    /// <summary>Asks for the microphone if need be. False when refused.</summary>
    Task<bool> RequestPermissionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gets the recogniser ready. The first run may download a model, which <paramref name="progress"/> reports.
    /// </summary>
    /// <exception cref="SpeechUnavailableException">Listening is not possible.</exception>
    Task PrepareAsync(IProgress<string>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// Yields utterances until cancelled. Cancelling discards anything half-heard.
    /// </summary>
    /// <param name="culture">The language spoken.</param>
    /// <param name="wakePhrase">
    /// Passed to the recogniser as a hint. Utterances without it are yielded all the same.
    /// </param>
    /// <param name="cancellationToken">Stops listening.</param>
    IAsyncEnumerable<Utterance> ListenAsync(CultureInfo culture, string wakePhrase, CancellationToken cancellationToken);
}
