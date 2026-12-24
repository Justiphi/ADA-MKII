using System.Globalization;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Speech;

namespace ADA_MKII_Core.Glasses;

/// <param name="Received">How much audio arrived.</param>
/// <param name="Peak">The loudest sample, from 0 to 1.</param>
/// <param name="Text">What was recognised, or empty.</param>
public sealed record MicrophoneCheck(TimeSpan Received, double Peak, string Text)
{
    /// <summary>Below this there is a working connection and nothing coming down it.</summary>
    private const double Silence = 0.01;

    public bool IsSilent => Peak < Silence;
}

/// <summary>
/// Tries the glasses' lens and microphone one at a time, so that a fault can be
/// placed before a whole conversation depends on both.
/// </summary>
public sealed class GlassesCheck(IGlasses glasses, ISpeechRecognitionEngine? engine, TimeProvider clock)
{
    public static readonly TimeSpan ListeningTime = TimeSpan.FromSeconds(5);

    /// <summary>Shows 1, then changes it to 2. Glasses still showing 1 need <see cref="IGlasses.RedrawsFully"/>.</summary>
    public async Task ShowAsync(CancellationToken cancellationToken)
    {
        await glasses.ShowAsync(new GlassesScreen("Lens check", "1"), cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(2), clock, cancellationToken);
        await glasses.ShowAsync(
            new GlassesScreen("Lens check", "2\nIf you can read this comfortably, the lens is working."),
            cancellationToken);
    }

    /// <exception cref="SpeechUnavailableException">The microphone or the recogniser is not available.</exception>
    public async Task<MicrophoneCheck> ListenAsync(IProgress<string>? progress, CancellationToken cancellationToken)
    {
        if (engine is null)
        {
            throw new SpeechUnavailableException("This device cannot recognise speech.");
        }

        await engine.PrepareAsync(progress, cancellationToken);

        progress?.Report("Listening\u2026 say something.");
        await glasses.ShowAsync(new GlassesScreen("Listening\u2026", "Say something."), cancellationToken);

        var samples = new List<short>();
        using var enough = new CancellationTokenSource(ListeningTime, clock);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, enough.Token);

        try
        {
            await foreach (var chunk in glasses.CaptureAsync(stop.Token))
            {
                samples.AddRange(chunk);
            }
        }
        catch (OperationCanceledException) when (enough.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
        }

        var peak = samples.Count == 0 ? 0 : samples.Max(s => Math.Abs((int)s)) / 32768.0;
        var check = new MicrophoneCheck(TimeSpan.FromSeconds((double)samples.Count / IMicrophone.SampleRate), peak, string.Empty);

        if (!check.IsSilent)
        {
            progress?.Report("Working out what you said\u2026");
            check = check with { Text = await TranscribeAsync(engine, [.. samples], cancellationToken) };
        }

        await glasses.ShowAsync(
            new GlassesScreen("ADA heard", check.Text.Length > 0 ? CaptionPage.Fit(check.Text) : "Nothing"),
            cancellationToken);

        return check;
    }

    private static async Task<string> TranscribeAsync(
        ISpeechRecognitionEngine engine,
        short[] samples,
        CancellationToken cancellationToken)
    {
        var text = string.Empty;
        await using var audio = WavFile.From(samples);

        await foreach (var partial in engine.TranscribeAsync(audio, CultureInfo.CurrentCulture, null, cancellationToken))
        {
            if (partial.IsFinal)
            {
                text = partial.Text.Trim();
            }
        }

        return text;
    }
}
