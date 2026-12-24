using System.Globalization;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Client;
using ADA_MKII_Core.Speech;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace ADA_MKII_Core.Tests;

public sealed class HandsFreeSessionTests : IAsyncDisposable
{
    private readonly SkippingClock _clock = new();
    private readonly RecordingVoice _voice = new();
    private readonly ScriptedAssistant _assistant = new(Answer);

    private ScriptedEars _ears;
    private HandsFreeSession _session;

    public HandsFreeSessionTests()
    {
        _ears = new ScriptedEars(_clock, hearsWhileSpeaking: true);
        _session = Create(_ears);
    }

    private static string Answer(string message) => message switch
    {
        "Tell me a story." => "Once upon a time. And it went on forever.",
        "Delete my list." => "Delete the note Shopping?",
        _ => $"You said {message}",
    };

    [Fact]
    public async Task Ignores_what_was_not_meant_for_her()
    {
        await StartAsync();

        _ears.Hear("The train was late again.");
        _ears.Hear("Hey Ada, hello there.");
        await Until(() => _session.State == VoiceSessionState.Listening);

        _assistant.Asked.Select(r => r.Message).ShouldBe(["hello there."]);
    }

    [Fact]
    public async Task Answers_aloud_and_says_the_turn_was_spoken()
    {
        await StartAsync();

        _ears.Hear("Hey Ada, what's the time?");
        await Until(() => _session.State == VoiceSessionState.Listening);

        _voice.Said.ShouldBe(["You said what's the time?"]);
        _assistant.Asked.Single().IsSpoken.ShouldBeTrue();
        _assistant.Asked.Single().TimeZoneId.ShouldBe("Pacific/Auckland");
    }

    [Fact]
    public async Task Acknowledges_her_name_alone_and_takes_the_next_thing_said()
    {
        await StartAsync();

        _ears.Hear("Hey, Ada!");
        await Until(() => _session.State == VoiceSessionState.Listening);
        _voice.Said.ShouldBe(["Yes?"]);

        _ears.Hear("What's on today?");
        await Until(() => !_assistant.Asked.IsEmpty);
    }

    [Fact]
    public async Task Follow_ups_need_no_wake_phrase_and_stay_in_the_conversation()
    {
        await AskAsync("Hey Ada, first question.");
        await AskAsync("Second question.");

        _assistant.Asked.Select(r => r.ConversationId).ShouldBe([null, _assistant.Conversation]);
    }

    [Fact]
    public async Task Stops_paying_attention_after_a_while()
    {
        await AskAsync("Hey Ada, first question.");

        _clock.Skip(HandsFreeSession.FollowUp + TimeSpan.FromSeconds(1));
        _ears.Hear("Pass the salt.");
        await AskAsync("Hey Ada, second question.");

        _assistant.Asked.Select(r => r.Message).ShouldBe(["first question.", "second question."]);
    }

    [Fact]
    public async Task Can_be_told_to_stop_while_speaking()
    {
        await StartAsync();

        _ears.Hear("Hey Ada, tell me a story.".Replace("tell", "Tell", StringComparison.Ordinal));
        await Until(() => _voice.Said.Count == 2);

        _ears.Hear("That's a good story.");
        _ears.Hear("Stop.");
        await Until(() => _session.State == VoiceSessionState.Listening);

        _assistant.Asked.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Can_be_interrupted_with_another_request()
    {
        await StartAsync();

        _ears.Hear("Hey Ada, Tell me a story.");
        await Until(() => _voice.Said.Count == 2);
        _ears.Hear("Hey Ada, never mind that one.");
        await Until(() => _session.State == VoiceSessionState.Listening);

        _voice.Said.Last().ShouldBe("You said never mind that one.");
    }

    [Fact]
    public async Task Does_not_listen_to_herself_where_echo_is_not_cancelled()
    {
        await _session.DisposeAsync();
        _ears = new ScriptedEars(_clock, hearsWhileSpeaking: false);
        _session = Create(_ears);

        var listenedWhileSpeaking = false;

        _voice.WhileSpeaking = () =>
        {
            Thread.Sleep(50);
            listenedWhileSpeaking |= _ears.Listening;
        };

        await AskAsync("Hey Ada, first question.");
        await Until(() => _ears.Listening);
        await AskAsync("Second question.");

        listenedWhileSpeaking.ShouldBeFalse();
        _assistant.Asked.Count.ShouldBe(2);
    }

    [Fact]
    public async Task No_is_an_answer_when_she_asked_something_and_a_dismissal_when_she_did_not()
    {
        await AskAsync("Hey Ada, Delete my list.");
        await AskAsync("No.");
        _assistant.Asked.Last().Message.ShouldBe("No.");

        _ears.Hear("No.");
        await Until(() => _session.State == VoiceSessionState.Idle);
        _assistant.Asked.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Repeats_herself_and_starts_over_without_asking_the_model()
    {
        await AskAsync("Hey Ada, hello.");
        await SayAsync("Say that again.");
        _voice.Said.ShouldBe(["You said hello.", "You said hello."]);

        await SayAsync("New conversation.");
        await AskAsync("Hello again.");
        _assistant.Asked.Last().ConversationId.ShouldBeNull();
        _assistant.Asked.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Stops_listening_when_told()
    {
        await StartAsync();

        _ears.Hear("Hey Ada, stop listening.");
        await Until(() => !_session.IsOn);

        _ears.Listening.ShouldBeFalse();
    }

    [Fact]
    public async Task Says_so_when_the_server_is_away_and_carries_on()
    {
        await StartAsync();

        _assistant.Throws = new AdaUnreachableException("down");
        _ears.Hear("Hey Ada, hello.");
        await Until(() => _session.State == VoiceSessionState.Listening);
        _voice.Said.Single().ShouldContain("can't reach the server");

        _assistant.Throws = null;
        await AskAsync("Are you back?");
        _session.Error.ShouldBeNull();
    }

    [Fact]
    public async Task Says_so_when_the_connection_drops_partway()
    {
        _assistant.CutsOut = true;
        await AskAsync("Hey Ada, hello.");

        _voice.Said.Last().ShouldContain("lost the connection");
    }

    [Fact]
    public async Task Ignores_labels_for_sounds_that_are_not_speech()
    {
        await AskAsync("Hey Ada, hello.");

        _ears.Hear("[BLANK_AUDIO]");
        _ears.Hear("(door closes)");
        await AskAsync("Still there?");

        _assistant.Asked.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Recovers_when_the_microphone_drops_out()
    {
        _ears.FailuresLeft = 1;
        await AskAsync("Hey Ada, hello.");

        _session.IsOn.ShouldBeTrue();
    }

    [Fact]
    public async Task Explains_a_refused_microphone()
    {
        await using var session = Create(new ScriptedEars(_clock, true) { Permitted = false });

        session.Start(Options());
        await Until(() => !session.IsOn);

        session.Error!.ShouldContain("not allowed to use the microphone");
    }

    [Fact]
    public async Task Can_be_turned_off_mid_sentence_and_on_again()
    {
        await StartAsync();
        _ears.Hear("Hey Ada, Tell me a story.");
        await Until(() => _voice.Said.Count == 2);

        await _session.StopAsync();
        _session.IsOn.ShouldBeFalse();
        _ears.Listening.ShouldBeFalse();

        await AskAsync("Hey Ada, hello.");
    }

    [Fact]
    public async Task Waits_for_her_own_reply_before_announcing_something_and_then_expects_no_answer()
    {
        await StartAsync();
        _ears.Hear("Hey Ada, Tell me a story.");
        await Until(() => _voice.Said.Count == 2);

        var announcing = _session.AnnounceAsync("Your pasta timer is done.", CancellationToken.None);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        _voice.Said.Count.ShouldBe(2);

        _ears.Hear("Stop.");
        (await announcing).ShouldBeTrue();
        _voice.Said.Last().ShouldBe("Your pasta timer is done.");
        _session.State.ShouldBe(VoiceSessionState.Idle);
    }

    [Fact]
    public async Task An_alert_can_be_answered_without_the_wake_phrase_while_she_is_saying_it()
    {
        await StartAsync();
        var heard = new List<(string, bool)>();
        _session.Alerts = (words, addressed) =>
        {
            heard.Add((words, addressed));
            return words == "snooze" ? () => Task.FromResult<string?>("Snoozed for 10 minutes.") : null;
        };

        var announcing = _session.AnnounceAsync("This goes on forever.", CancellationToken.None);
        await Until(() => _voice.Said.Count == 1);
        _ears.Hear("Snooze!");
        await announcing;
        await Until(() => _voice.Said.Count == 2 && _session.State == VoiceSessionState.Idle);

        heard.ShouldBe([("snooze", false)]);
        _voice.Said.Last().ShouldBe("Snoozed for 10 minutes.");
        _assistant.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_announcement_can_be_silenced_and_is_refused_when_she_is_off()
    {
        (await _session.AnnounceAsync("Hello.", CancellationToken.None)).ShouldBeFalse();

        await StartAsync();
        using var silence = new CancellationTokenSource();
        var announcing = _session.AnnounceAsync("This goes on forever.", silence.Token);
        await Until(() => _voice.Said.Count == 1);
        await silence.CancelAsync();
        (await announcing).ShouldBeTrue();

        await AskAsync("Hey Ada, hello.");
    }

    private HandsFreeSession Create(IUtteranceSource ears) => new(
        ears, _voice, () => _assistant, new PassiveHandsFreeHost(), _clock, NullLogger<HandsFreeSession>.Instance);

    private static HandsFreeOptions Options() => new("hey ada", CultureInfo.GetCultureInfo("en-US"), "Pacific/Auckland");

    private async Task StartAsync()
    {
        _session.Start(Options());
        await Until(() => _ears.Listening);
    }

    /// <summary>Says something and waits until she has finished dealing with it.</summary>
    private async Task AskAsync(string text)
    {
        var before = _assistant.Asked.Count;
        await SayAsync(text);
        _assistant.Asked.Count.ShouldBe(before + 1);
    }

    private async Task SayAsync(string text)
    {
        if (!_session.IsOn)
        {
            await StartAsync();
        }

        var spoken = _voice.Said.Count;
        _ears.Hear(text);
        await Until(() => _voice.Said.Count > spoken && _session.State == VoiceSessionState.Listening);
    }

    internal static async Task Until(Func<bool> condition, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);

        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Waited too long.");
            }

            await Task.Delay(5);
        }
    }

    public async ValueTask DisposeAsync() => await _session.DisposeAsync();
}
