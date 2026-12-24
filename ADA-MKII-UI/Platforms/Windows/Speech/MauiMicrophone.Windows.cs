using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using ADA_MKII_Core.Abstractions;
using Plugin.Maui.Audio;

namespace ADA_MKII_UI.Speech;

public sealed partial class MauiMicrophone
{
    /// <summary>The desktop capture path has no echo cancellation, so listening pauses while ADA speaks.</summary>
    public bool CancelsEcho => false;

    public async partial IAsyncEnumerable<short[]> CaptureAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var streamer = AudioManager.Current.CreateStreamer();

        streamer.Options.SampleRate = IMicrophone.SampleRate;
        streamer.Options.Channels = ChannelType.Mono;
        streamer.Options.BitDepth = BitDepth.Pcm16bit;

        // Raised on an audio thread that must not be held up.
        var chunks = Channel.CreateUnbounded<short[]>();

        void OnCaptured(object? sender, AudioStreamEventArgs args) =>
            chunks.Writer.TryWrite(MemoryMarshal.Cast<byte, short>(args.Audio).ToArray());

        streamer.OnAudioCaptured += OnCaptured;

        try
        {
            await streamer.StartAsync();

            await foreach (var chunk in chunks.Reader.ReadAllAsync(cancellationToken))
            {
                yield return chunk;
            }
        }
        finally
        {
            streamer.OnAudioCaptured -= OnCaptured;
            await streamer.StopAsync();
        }
    }
}
