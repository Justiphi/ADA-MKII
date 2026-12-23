using System.Globalization;
using System.Runtime.CompilerServices;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Speech;

/// <summary>
/// Continuous listening built on a recogniser that hears one utterance at a time,
/// by starting it again each time it finishes. This is how a browser does it: the
/// Web Speech API owns the microphone and decides for itself when a sentence ends.
///
/// In Chrome and Edge that means everything within earshot goes to the browser
/// maker's speech service for as long as this runs, not only what follows the wake
/// phrase. The UI says so before it is turned on.
/// </summary>
public sealed class RecogniserUtteranceSource(ISpeechToTextService recogniser, TimeProvider clock) : IUtteranceSource
{
    /// <summary>
    /// A pause between sessions. Browsers end one after a few silent seconds, and
    /// one that refuses to start would otherwise be asked thousands of times a second.
    /// </summary>
    private static readonly TimeSpan Restart = TimeSpan.FromMilliseconds(250);

    public bool IsSupported => recogniser.IsSupported;

    public bool HearsWhileSpeaking => false;

    public bool KeepsAudioOnDevice => false;

    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) =>
        recogniser.RequestPermissionAsync(cancellationToken);

    /// <summary>Nothing to prepare: the browser brings its own recogniser.</summary>
    public Task PrepareAsync(IProgress<string>? progress, CancellationToken cancellationToken) => Task.CompletedTask;

    public async IAsyncEnumerable<Utterance> ListenAsync(
        CultureInfo culture,
        string wakePhrase,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            long? startedAt = null;

            await foreach (var partial in recogniser.ListenAsync(culture, cancellationToken))
            {
                startedAt ??= clock.GetTimestamp();

                if (partial.IsFinal && !string.IsNullOrWhiteSpace(partial.Text))
                {
                    yield return new Utterance(partial.Text, startedAt.Value);
                }
            }

            await Task.Delay(Restart, clock, cancellationToken);
        }
    }
}
