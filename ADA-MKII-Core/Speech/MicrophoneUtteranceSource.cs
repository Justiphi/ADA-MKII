using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Core.Speech;

/// <summary>
/// Continuous listening for a head that owns a microphone: capture, cut into
/// utterances, transcribe each one. All of it on the device.
///
/// Only stretches loud enough to be speech reach the recogniser, so a quiet room
/// costs almost nothing. A room with a television on costs a transcription per
/// sentence, which is the honest limit of not having a dedicated keyword spotter.
/// </summary>
public sealed class MicrophoneUtteranceSource(
    IMicrophone microphone,
    ISpeechRecognitionEngine engine,
    SegmenterOptions segmenting,
    TimeProvider clock) : IUtteranceSource
{
    /// <summary>
    /// Utterances waiting to be transcribed. Beyond this the oldest is dropped: if
    /// recognition has fallen this far behind, what was said first is stale.
    /// </summary>
    private const int Backlog = 3;

    public bool IsSupported => microphone.IsSupported && engine.IsSupported;

    public bool HearsWhileSpeaking => microphone.CancelsEcho;

    public bool KeepsAudioOnDevice => true;

    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) =>
        microphone.RequestPermissionAsync(cancellationToken);

    public Task PrepareAsync(IProgress<string>? progress, CancellationToken cancellationToken) =>
        engine.PrepareAsync(progress, cancellationToken);

    public async IAsyncEnumerable<Utterance> ListenAsync(
        CultureInfo culture,
        string wakePhrase,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(culture);

        var segments = Channel.CreateBounded<(SpeechSegment Speech, long StartedAt)>(
            new BoundedChannelOptions(Backlog) { FullMode = BoundedChannelFullMode.DropOldest });

        // Capture runs beside transcription rather than taking turns with it, or
        // anything said while the last sentence was being worked out would be lost.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var capture = CaptureAsync(segments.Writer, stop.Token);

        try
        {
            await foreach (var (speech, startedAt) in segments.Reader.ReadAllAsync(cancellationToken))
            {
                await using var audio = WavFile.From(speech.Samples);

                await foreach (var partial in engine.TranscribeAsync(audio, culture, wakePhrase, cancellationToken))
                {
                    if (partial.IsFinal && !string.IsNullOrWhiteSpace(partial.Text))
                    {
                        yield return new Utterance(partial.Text, startedAt);
                    }
                }
            }
        }
        finally
        {
            // Not returning until the microphone is released, since the next thing
            // to happen may be opening it again.
            await stop.CancelAsync();
            await capture;
        }
    }

    private async Task CaptureAsync(
        ChannelWriter<(SpeechSegment, long)> segments,
        CancellationToken cancellationToken)
    {
        var segmenter = new UtteranceSegmenter(segmenting);

        try
        {
            await foreach (var chunk in microphone.CaptureAsync(cancellationToken))
            {
                foreach (var speech in segmenter.Push(chunk))
                {
                    var startedAt = clock.GetTimestamp() - (long)(speech.Age.TotalSeconds * clock.TimestampFrequency);
                    segments.TryWrite((speech, startedAt));
                }
            }

            segments.Complete();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            segments.Complete();
        }
#pragma warning disable CA1031 // Not swallowed: the reader rethrows it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            segments.Complete(ex);
        }
    }
}
