#pragma warning disable xUnit1051
using ADA_MKII_Core.Speech;
using Whisper.net;
using Xunit;
namespace ADA_MKII_Core.Tests;
[Collection("whisper")]
public sealed class Experiment(ITestOutputHelper output)
{
    [Fact]
    public async Task Windows()
    {
        var dir = Environment.GetEnvironmentVariable("ADA_SPEECH_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(dir), "no");
        await using (var e = new ADA_MKII_UI_Shared.Speech.WhisperRecognitionEngine(new(dir!))) { await e.PrepareAsync(null, default); }
        using var f = WhisperFactory.FromPath(Path.Combine(dir!, "ggml-base.bin"));
        foreach (var file in new[] { "shopping", "calendar", "unrelated", "hey-ada" })
        foreach (var pad in new[] { false, true })
        foreach (var beam in new[] { false, true })
        foreach (var ctx in new[] { 0, 512, 768, 1024 })
        {
            short[] s = pad ? [.. Recording.Noise(0.3, 0.001), .. Recording.Read(file), .. Recording.Noise(0.9, 0.001)] : Recording.Read(file);
            var b = f.CreateBuilder().WithLanguage("en"); if (beam) { b.WithBeamSearchSamplingStrategy(); }
            if (ctx > 0) { b = b.WithAudioContextSize(ctx); }
            await using var p = b.Build(); using var w = WavFile.From(s); var t = ""; var sw = System.Diagnostics.Stopwatch.StartNew();
            await foreach (var x in p.ProcessAsync(w)) { t += x.Text; }
            output.WriteLine($"EXP {file} pad={pad} ctx={ctx} beam={beam} {sw.ElapsedMilliseconds}ms:{t}");
        }
    }
}
