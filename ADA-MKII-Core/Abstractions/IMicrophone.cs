namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// A live microphone, supplied by the head because it is inherently platform
/// work. Everything above it - finding where speech starts and stops, the wake
/// phrase, push-to-talk - is shared, and lives in Core.
///
/// It streams rather than records, because hands-free listening has no moment at
/// which to press stop, and because recording in fixed slices cuts words in half
/// wherever a slice happens to end.
/// </summary>
public interface IMicrophone
{
    /// <summary>Samples per second in what <see cref="CaptureAsync"/> yields.</summary>
    const int SampleRate = 16_000;

    bool IsSupported { get; }

    /// <summary>
    /// Whether the platform removes ADA's own voice from what the microphone
    /// hears. Where it does not, listening pauses while she speaks, and she
    /// cannot be interrupted by voice.
    /// </summary>
    bool CancelsEcho { get; }

    Task<bool> RequestPermissionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Opens the microphone and yields 16 kHz mono 16-bit samples, in chunks of
    /// whatever size the platform delivers, until cancelled. The microphone is
    /// released by the time enumeration ends.
    /// </summary>
    /// <exception cref="SpeechUnavailableException">The microphone could not be opened.</exception>
    IAsyncEnumerable<short[]> CaptureAsync(CancellationToken cancellationToken);
}
