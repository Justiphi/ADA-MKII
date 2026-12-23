using System.Globalization;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Speech;
using ADA_MKII_UI_Shared.Speech;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Whisper.net.Ggml;
using Xunit;

namespace ADA_MKII_Core.Tests;

/// <summary>
/// Real recordings through the real recogniser. Skipped unless ADA_SPEECH_MODELS
/// names a directory for the model, because the first run downloads 140 MB.
/// </summary>
[Collection("whisper")]
public sealed class RecognitionTests(ITestOutputHelper output)
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly string? Models = Environment.GetEnvironmentVariable("ADA_SPEECH_MODELS");

    /// <summary>A recording of a person, too large to keep here.</summary>
    private static readonly string? HumanVoice = Environment.GetEnvironmentVariable("ADA_SPEECH_HUMAN");

    // "Unrelated" ends "was late again this evening", but the synthetic voice says
    // "late" so badly that the full-size window hears "right" too.
    [Theory]
    [InlineData("shopping", "add milk to my shopping list")]
    [InlineData("calendar", "calendar tomorrow morning")]
    [InlineData("unrelated", "train to the city was")]
    public async Task Transcribes_a_recording(string file, string expected) =>
        WakePhrase.Normalise(await TranscribeAsync(InARoom(Recording.Read(file)))).ShouldContain(expected);

    [Fact]
    public async Task Transcribes_a_person()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(HumanVoice), "ADA_SPEECH_HUMAN is not set.");

        // Kennedy's inaugural address, 11 seconds of a 1961 recording.
        WakePhrase.Normalise(await TranscribeAsync(Recording.Read(HumanVoice!)))
            .ShouldContain("ask not what your country can do for you");
    }

    [Fact]
    public async Task Holds_a_conversation_from_audio_alone()
    {
        await using var engine = Engine();
        var clock = new SkippingClock();
        var voice = new RecordingVoice();
        var assistant = new ScriptedAssistant(_ => "Done.");
        var ears = new MicrophoneUtteranceSource(
            new RecordedMicrophone("unrelated", "shopping"), engine, new SegmenterOptions(), clock);

        await using var session = new HandsFreeSession(
            ears, voice, () => assistant, new PassiveHandsFreeHost(), clock, NullLogger<HandsFreeSession>.Instance);

        session.Start(new HandsFreeOptions("hey ada", English, null));
        await HandsFreeSessionTests.Until(() => !voice.Said.IsEmpty || session.Error is not null, seconds: 120);

        output.WriteLine($"Heard: {session.Heard}");
        session.Error.ShouldBeNull();
        WakePhrase.Normalise(assistant.Asked.ShouldHaveSingleItem().Message).ShouldBe("please add milk to my shopping list");
        voice.Said.ShouldBe(["Done."]);
    }

    /// <summary>With the moments either side that the segmenter always keeps.</summary>
    private static short[] InARoom(short[] speech) =>
        [.. Recording.Noise(0.3, 0.001), .. speech, .. Recording.Noise(0.9, 0.001)];

    [Fact]
    public async Task Hears_her_name_on_its_own() =>
        new WakePhrase(WakePhrase.Default)
            .TryMatch(await TranscribeAsync(InARoom(Recording.Read("hey-ada")), WakePhrase.Default), out _)
            .ShouldBeTrue();

    /// <summary>The hint must not make her hear her name where nobody said it.</summary>
    [Theory]
    [InlineData("calendar")]
    [InlineData("unrelated")]
    [InlineData(null)]
    public async Task Does_not_imagine_her_name(string? file)
    {
        var samples = file is null ? Recording.Noise(1, 0.01) : Recording.Read(file);

        new WakePhrase(WakePhrase.Default)
            .TryMatch(await TranscribeAsync(InARoom(samples), WakePhrase.Default), out _)
            .ShouldBeFalse();
    }

    private async Task<string> TranscribeAsync(short[] samples, string? expecting = null)
    {
        await using var engine = Engine();
        await engine.PrepareAsync(null, TestContext.Current.CancellationToken);

        var started = TimeProvider.System.GetTimestamp();
        var text = string.Empty;

        await using var wav = WavFile.From(samples);

        await foreach (var partial in engine.TranscribeAsync(wav, English, expecting, TestContext.Current.CancellationToken))
        {
            text = partial.Text;
        }

        output.WriteLine($"{samples.Length / 16000d:0.0}s of audio in {TimeProvider.System.GetElapsedTime(started).TotalSeconds:0.0}s: {text}");
        return text;
    }

    private static WhisperRecognitionEngine Engine()
    {
        Assert.SkipWhen(string.IsNullOrEmpty(Models), "ADA_SPEECH_MODELS is not set.");
        return new WhisperRecognitionEngine(new WhisperOptions(Models!, GgmlType.Base));
    }
}
