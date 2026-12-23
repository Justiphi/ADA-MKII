using System.Globalization;
using System.Runtime.CompilerServices;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Speech;

/// <summary>
/// Push-to-talk: turns a microphone plus a recognition engine into the
/// <see cref="ISpeechToTextService"/> the UI consumes.
///
/// It lives in Core rather than in a head because the wiring is the same
/// everywhere: record one utterance, hand the audio to whichever engine is
/// registered, surface what comes back. Only the two pieces underneath are
/// platform- or vendor-specific.
/// </summary>
public sealed class EngineSpeechToTextService(
    IMicrophone microphone,
    ISpeechRecognitionEngine engine,
    SegmenterOptions segmenting) : ISpeechToTextService
{
    /// <summary>How long to wait for somebody to start talking before giving up.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    public bool IsSupported => microphone.IsSupported && engine.IsSupported;

    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) =>
        microphone.RequestPermissionAsync(cancellationToken);

    public async IAsyncEnumerable<SpeechPartial> ListenAsync(
        CultureInfo culture,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(culture);

        // Model download or connection warm-up happens before recording, so the
        // user is not left speaking into something that is not listening yet.
        await engine.PrepareAsync(progress: null, cancellationToken);

        if (await RecordAsync(cancellationToken) is not { } speech)
        {
            yield break;
        }

        await using var audio = WavFile.From(speech.Samples);

        // Transcription must not inherit the caller's token: pressing the button
        // again means "I have finished", not "discard what I said".
        await foreach (var partial in engine.TranscribeAsync(audio, culture, expecting: null, CancellationToken.None))
        {
            yield return partial;
        }
    }

    /// <summary>Records until the speaker pauses, the caller cancels, or nobody says anything.</summary>
    private async Task<SpeechSegment?> RecordAsync(CancellationToken cancellationToken)
    {
        var segmenter = new UtteranceSegmenter(segmenting);
        var silence = 0L;

        try
        {
            await foreach (var chunk in microphone.CaptureAsync(cancellationToken))
            {
                if (segmenter.Push(chunk) is [var finished, ..])
                {
                    return finished;
                }

                silence = segmenter.InSpeech ? 0 : silence + chunk.Length;

                if (silence > Patience.TotalSeconds * IMicrophone.SampleRate)
                {
                    return null;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The button was pressed again, which is the other way to finish.
        }

        return segmenter.Flush();
    }
}
