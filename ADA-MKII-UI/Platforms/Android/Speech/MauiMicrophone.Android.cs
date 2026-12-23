using System.Runtime.CompilerServices;
using ADA_MKII_Core.Abstractions;
using Android.Media;
using Android.Media.Audiofx;

namespace ADA_MKII_UI.Speech;

public sealed partial class MauiMicrophone
{
    private const int ChunkSamples = IMicrophone.SampleRate / 10;

    /// <summary>Room for the reader to fall a second behind before samples are lost.</summary>
    private const int BufferBytes = IMicrophone.SampleRate * sizeof(short);

    public bool CancelsEcho => AcousticEchoCanceler.IsAvailable;

    /// <remarks>
    /// AudioRecord directly rather than through the audio plugin, for the sake of
    /// the source: VoiceCommunication is the one Android applies echo cancellation
    /// to, and that is what lets the user talk over ADA.
    /// </remarks>
    public async partial IAsyncEnumerable<short[]> CaptureAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var record = Open();
        using var echo = CancelsEcho ? AcousticEchoCanceler.Create(record.AudioSessionId) : null;

        echo?.SetEnabled(true);
        record.StartRecording();

        // StartRecording reports nothing when another app has the microphone.
        if (record.RecordingState != RecordState.Recording)
        {
            throw new InvalidOperationException("Another app may be using the microphone.");
        }

        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var chunk = new short[ChunkSamples];
                var read = await record.ReadAsync(chunk, 0, chunk.Length);

                if (read <= 0)
                {
                    throw new InvalidOperationException("The microphone was disconnected.");
                }

                yield return read == chunk.Length ? chunk : chunk[..read];
            }
        }
        finally
        {
            record.Stop();
            record.Release();
        }
    }

    private static AudioRecord Open()
    {
        var smallest = AudioRecord.GetMinBufferSize(IMicrophone.SampleRate, ChannelIn.Mono, Encoding.Pcm16bit);

        var record = new AudioRecord(
            AudioSource.VoiceCommunication,
            IMicrophone.SampleRate,
            ChannelIn.Mono,
            Encoding.Pcm16bit,
            Math.Max(smallest, BufferBytes));

        if (record.State == State.Initialized)
        {
            return record;
        }

        record.Release();
        record.Dispose();

        throw new InvalidOperationException("The microphone could not be opened.");
    }
}
