using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Speech;

namespace ADA_MKII_Core.Tests;

/// <summary>The real clock, whose timestamps can be moved forward.</summary>
internal sealed class SkippingClock : TimeProvider
{
    private long _skipped;

    public override long GetTimestamp() => System.GetTimestamp() + Interlocked.Read(ref _skipped);

    public void Skip(TimeSpan time) =>
        Interlocked.Add(ref _skipped, (long)(time.TotalSeconds * TimestampFrequency));
}

/// <summary>Somebody talking, on cue.</summary>
internal sealed class ScriptedEars(TimeProvider clock, bool hearsWhileSpeaking) : IUtteranceSource
{
    private readonly Channel<Utterance> _said = Channel.CreateUnbounded<Utterance>();

    public bool IsSupported => true;

    public bool HearsWhileSpeaking => hearsWhileSpeaking;

    public bool KeepsAudioOnDevice => true;

    public bool Permitted { get; init; } = true;

    public bool Listening { get; private set; }

    public int FailuresLeft { get; set; }

    public void Hear(string text) => _said.Writer.TryWrite(new Utterance(text, clock.GetTimestamp()));

    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) => Task.FromResult(Permitted);

    public Task PrepareAsync(IProgress<string>? progress, CancellationToken cancellationToken) => Task.CompletedTask;

    public async IAsyncEnumerable<Utterance> ListenAsync(
        CultureInfo culture,
        string wakePhrase,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (FailuresLeft > 0)
        {
            FailuresLeft--;
            throw new InvalidOperationException("The microphone was disconnected.");
        }

        Listening = true;

        try
        {
            await foreach (var utterance in _said.Reader.ReadAllAsync(cancellationToken))
            {
                yield return utterance;
            }
        }
        finally
        {
            Listening = false;
        }
    }
}

/// <summary>Records what was said. A sentence containing "forever" is still being said until silenced.</summary>
internal sealed class RecordingVoice : ITextToSpeechService
{
    public ConcurrentQueue<string> Said { get; } = new();

    /// <summary>Runs while each sentence is being spoken.</summary>
    public Action? WhileSpeaking { get; set; }

    public bool IsSupported => true;

    public async Task SpeakAsync(string text, CancellationToken cancellationToken)
    {
        Said.Enqueue(text);
        WhileSpeaking?.Invoke();

        if (text.Contains("forever", StringComparison.Ordinal))
        {
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    public Task StopAsync() => Task.CompletedTask;
}

/// <summary>Answers each message from a function, a few characters at a time as a model would.</summary>
internal sealed class ScriptedAssistant(Func<string, string> answer) : IAssistantPipeline
{
    public ConcurrentQueue<ChatRequest> Asked { get; } = new();

    public Guid Conversation { get; } = Guid.NewGuid();

    public Exception? Throws { get; set; }

    /// <summary>Stop partway, as a dropped connection does.</summary>
    public bool CutsOut { get; set; }

    public async IAsyncEnumerable<ChatStreamEvent> RunAsync(
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Asked.Enqueue(request);
        await Task.Yield();

        if (Throws is not null)
        {
            throw Throws;
        }

        foreach (var piece in answer(request.Message).Chunk(5))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return ChatStreamEvent.Delta(new string(piece));
        }

        if (CutsOut)
        {
            yield break;
        }

        yield return ChatStreamEvent.Done(Conversation, Guid.NewGuid(), new LlmUsage(1, 1));
    }
}

/// <summary>Plays recordings as though somebody were speaking them, much faster than life.</summary>
internal sealed class RecordedMicrophone(params string[] files) : IMicrophone
{
    public bool IsSupported => true;

    public bool CancelsEcho => true;

    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public async IAsyncEnumerable<short[]> CaptureAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var file in files)
        {
            yield return Room(1.0);

            foreach (var chunk in Recording.Read(file).Chunk(1600))
            {
                yield return chunk;
            }

            yield return Room(1.5);
        }

        await Task.Delay(Timeout.Infinite, cancellationToken);
    }

    /// <summary>A quiet room, which is never digital silence.</summary>
    private static short[] Room(double seconds) => Recording.Noise(seconds, 0.001);
}

internal static class Recording
{
    public static short[] Read(string name)
    {
        var path = Path.IsPathRooted(name) ? name : Path.Combine(AppContext.BaseDirectory, "Audio", name + ".wav");
        var bytes = File.ReadAllBytes(path);
        var data = bytes.AsSpan().IndexOf("data"u8) + 8;

        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes.AsSpan(data)).ToArray();
    }

    /// <summary>Noise of a given loudness, as RMS from 0 to 1. The same every time.</summary>
    public static short[] Noise(double seconds, double level)
    {
#pragma warning disable CA5394 // Not a secret.
        var random = new Random(1);
        var samples = new short[(int)(seconds * IMicrophone.SampleRate)];

        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)((random.NextDouble() * 2 - 1) * Math.Sqrt(3) * level * 32767);
        }
#pragma warning restore CA5394

        return samples;
    }
}
