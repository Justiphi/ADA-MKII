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
        var clips = new Dictionary<string, short[]> { ["noise"] = Recording.Noise(1, 0.01), ["quiet"] = Recording.Noise(1, 0.001) };
        foreach (var n in new[] { "shopping", "calendar", "unrelated", "hey-ada" }) { clips[n] = Recording.Read(n); }
        clips["person"] = Recording.Read(Environment.GetEnvironmentVariable("ADA_SPEECH_HUMAN")!);
        foreach (var (file, clip) in clips)
        foreach (var prompt in new[] { "", "Hey Ada.", "Hey Ada, what's the time?", "Ada is a voice assistant." })
        {
            short[] s = [.. Recording.Noise(0.3, 0.001), .. clip, .. Recording.Noise(0.9, 0.001)];
            var b = f.CreateBuilder().WithLanguage("en").WithAudioContextSize(Math.Max(512, (s.Length / 320) + 128)); b.WithBeamSearchSamplingStrategy();
            if (prompt.Length > 0) { b.WithPrompt(prompt); }
            await using var p = b.Build(); using var w = WavFile.From(s); var t = ""; var sw = System.Diagnostics.Stopwatch.StartNew();
            await foreach (var x in p.ProcessAsync(w)) { t += x.Text; }
            output.WriteLine($"EXP {file} prompt='{prompt}' {sw.ElapsedMilliseconds}ms:{t}");
        }
    }
}
