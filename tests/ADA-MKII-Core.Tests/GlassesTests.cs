using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Glasses;
using ADA_MKII_Core.Speech;
using ADA_MKII_UI.Glasses;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;
using static ADA_MKII_Core.Tests.HandsFreeSessionTests;

namespace ADA_MKII_Core.Tests;

public sealed class GlassesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Captions_gather_until_the_page_is_full_then_start_again()
    {
        var page = new CaptionPage();

        page.Add("You have two things on today.");
        page.Add("The first is at nine.");
        page.Text.ShouldBe("You have two things on today. The first is at nine.");

        page.Add(new string('x', GlassesScreen.ComfortableLength - 10));
        page.Text.ShouldStartWith("xxx");

        page.Add(string.Join(' ', Enumerable.Repeat("word", 200)));
        page.Text.Length.ShouldBeLessThanOrEqualTo(CaptionPage.Longest);
        page.Text.ShouldEndWith("word\u2026");
    }

    [Fact]
    public async Task Listening_moves_to_the_glasses_and_back()
    {
        var phone = new Tap(1);
        var glasses = new PretendGlasses { Microphone = new Tap(2) };
        var routed = new RoutedMicrophone(phone, glasses);
        var heard = new ConcurrentQueue<short>();

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var listening = Task.Run(async () =>
        {
            await foreach (var chunk in routed.CaptureAsync(stop.Token))
            {
                heard.Enqueue(chunk[0]);
            }
        }, Token);

        await Until(() => heard.Contains((short)1));
        routed.CancelsEcho.ShouldBeTrue();

        glasses.Become(GlassesState.Ready);
        await Until(() => heard.Contains((short)2));
        phone.Open.ShouldBeFalse();
        routed.CancelsEcho.ShouldBeFalse();

        // Out of range: the stream breaks as well as the state changing.
        heard.Clear();
        glasses.Become(GlassesState.Waiting);
        await Until(() => heard.Contains((short)1));
        glasses.Microphone.Open.ShouldBeFalse();

        await stop.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(listening);
        phone.Open.ShouldBeFalse();
    }

    [Fact]
    public async Task A_microphone_that_fails_while_the_glasses_are_there_is_reported()
    {
        var glasses = new PretendGlasses { Microphone = new Tap(2) { Breaks = true } };
        glasses.Become(GlassesState.Ready);

        await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in new RoutedMicrophone(new Tap(1), glasses).CaptureAsync(Token))
            {
            }
        });
    }

    [Fact]
    public async Task The_lens_follows_the_conversation()
    {
        var clock = new SkippingClock();
        var ears = new ScriptedEars(clock, hearsWhileSpeaking: false);
        var spoken = new TaskCompletionSource();
        var glasses = new PretendGlasses();
        glasses.Become(GlassesState.Ready);

        await using var session = new HandsFreeSession(
            ears,
            new SlowVoice(spoken.Task),
            () => new ScriptedAssistant(_ => "It is sunny and twenty degrees."),
            new PassiveHandsFreeHost(),
            clock,
            NullLogger<HandsFreeSession>.Instance);
        await using var display = new GlassesDisplay(session, glasses, clock, NullLogger<GlassesDisplay>.Instance);

        await Until(() => glasses.Lens == new GlassesScreen("Hands-free is off", string.Empty));

        session.Start(new HandsFreeOptions("Hey Ada", CultureInfo.InvariantCulture, null));
        await Until(() => glasses.Lens == new GlassesScreen("ADA", string.Empty));

        ears.Hear("Hey Ada, what's the weather?");
        await Until(() => glasses.Lens == new GlassesScreen("ADA", "It is sunny and twenty degrees."));

        spoken.SetResult();
        await Until(() => glasses.Lens == new GlassesScreen("Listening\u2026", "It is sunny and twenty degrees."));

        // Taken off and put back on: what was there is drawn again.
        glasses.Become(GlassesState.Waiting);
        glasses.Lens = null;
        await Task.Delay(400, Token);
        glasses.Become(GlassesState.Ready);
        await Until(() => glasses.Lens is not null);
    }

    [Fact]
    public async Task The_check_says_what_the_glasses_heard()
    {
        var glasses = new PretendGlasses { Microphone = new Tap(8000) };
        glasses.Become(GlassesState.Ready);

        var check = await new GlassesCheck(glasses, new FixedEngine("Testing."), TimeProvider.System).ListenAsync(null, Token);

        check.Text.ShouldBe("Testing.");
        check.Peak.ShouldBe(8000 / 32768.0);
        glasses.Lens.ShouldBe(new GlassesScreen("ADA heard", "Testing."));
    }

    [Fact]
    public async Task The_check_tells_silence_from_no_sound_at_all()
    {
        var glasses = new PretendGlasses { Microphone = new Tap(0) };
        glasses.Become(GlassesState.Ready);

        var check = await new GlassesCheck(glasses, new FixedEngine("Thank you."), TimeProvider.System).ListenAsync(null, Token);

        check.IsSilent.ShouldBeTrue();
        check.Received.ShouldBeGreaterThan(TimeSpan.Zero);

        // Recognisers invent words for silence, so it is not asked.
        check.Text.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(2, 4, new short[] { 2, -1 })]
    [InlineData(16000, 1, new short[] { 1, 2, -1 })]
    public void Sound_is_read_whatever_the_two_numbers_mean(int first, int second, short[] expected) =>
        RokidAudio.ToSamples([1, 0, 2, 0, 255, 255], first, second).ShouldBe(expected);

    [Fact]
    public void The_view_follows_Rokids_layout_language()
    {
        var screen = new GlassesScreen("ADA", "She said \"hello\"\nand left \u2014 caf\u00e9.");

        using var open = JsonDocument.Parse(RokidView.Open(screen));
        var lines = open.RootElement.GetProperty("children").EnumerateArray().ToList();

        open.RootElement.GetProperty("type").GetString().ShouldBe("LinearLayout");
        lines.Select(l => l.GetProperty("type").GetString()).ShouldBe(["TextView", "TextView"]);
        lines.Select(l => l.GetProperty("props").GetProperty("text").GetString()).ShouldBe([screen.Status, screen.Text]);

        using var update = JsonDocument.Parse(RokidView.Update(screen));

        foreach (var (change, line) in update.RootElement.EnumerateArray().Zip(lines))
        {
            change.GetProperty("action").GetString().ShouldBe("update");
            change.GetProperty("id").GetString().ShouldBe(line.GetProperty("props").GetProperty("id").GetString());
            change.GetProperty("props").GetProperty("text").GetString()
                .ShouldBe(line.GetProperty("props").GetProperty("text").GetString());
        }
    }
}

/// <summary>A microphone hearing the same thing for ever.</summary>
internal sealed class Tap(short sample) : IMicrophone
{
    public bool IsSupported => true;

    public bool CancelsEcho => true;

    public bool Open { get; private set; }

    public bool Breaks { get; init; }

    public Task<bool> RequestPermissionAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public async IAsyncEnumerable<short[]> CaptureAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Open = true;

        try
        {
            while (true)
            {
                await Task.Delay(2, cancellationToken);
                yield return [sample];

                if (Breaks)
                {
                    throw new InvalidOperationException("The microphone was disconnected.");
                }
            }
        }
        finally
        {
            Open = false;
        }
    }
}

internal sealed class PretendGlasses : IGlasses
{
    public Tap Microphone { get; init; } = new(0);

    public GlassesScreen? Lens { get; set; }

    public bool IsSupported => true;

    public GlassesState State { get; private set; }

    public string? Problem => null;

    public int? Battery => null;

    public bool RedrawsFully { get; set; }

    public event Action? Changed;

    public void Become(GlassesState state)
    {
        State = state;
        Changed?.Invoke();
    }

    public Task ConnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task RestoreAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task DisconnectAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task ShowAsync(GlassesScreen screen, CancellationToken cancellationToken)
    {
        Lens = screen;
        return Task.CompletedTask;
    }

    public IAsyncEnumerable<short[]> CaptureAsync(CancellationToken cancellationToken) =>
        Microphone.CaptureAsync(cancellationToken);
}

/// <summary>Still talking until told it has finished.</summary>
internal sealed class SlowVoice(Task finished) : ITextToSpeechService
{
    public bool IsSupported => true;

    public Task SpeakAsync(string text, CancellationToken cancellationToken) => finished.WaitAsync(cancellationToken);

    public Task StopAsync() => Task.CompletedTask;
}

internal sealed class FixedEngine(string text) : ISpeechRecognitionEngine
{
    public string Name => "Fixed";

    public bool IsSupported => true;

    public bool SupportsInterimResults => false;

    public Task PrepareAsync(IProgress<string>? progress, CancellationToken cancellationToken) => Task.CompletedTask;

    public async IAsyncEnumerable<SpeechPartial> TranscribeAsync(
        Stream wavPcm16k,
        CultureInfo culture,
        string? expecting,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        yield return new SpeechPartial(text, true);
    }
}
