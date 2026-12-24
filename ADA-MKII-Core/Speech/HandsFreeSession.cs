using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Client;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Glasses;
using ADA_MKII_Core.Logging;
using Microsoft.Extensions.Logging;

namespace ADA_MKII_Core.Speech;

/// <param name="Phrase">What wakes her.</param>
/// <param name="Culture">The language being spoken.</param>
/// <param name="TimeZoneId">Sent with each turn; see <see cref="ChatRequest.TimeZoneId"/>.</param>
public sealed record HandsFreeOptions(string Phrase, CultureInfo Culture, string? TimeZoneId);

/// <summary>
/// A spoken conversation with nothing to press: wait for the wake phrase, answer
/// aloud, stay attentive for a follow-up, go back to waiting.
///
/// It is a service rather than part of a page so that it carries on while the user
/// moves around the app, and with the screen off where the head allows it. The UI
/// only watches <see cref="Changed"/>, which may be raised on any thread.
///
/// Everything heard is handled on one loop. Whatever ADA is doing about it runs
/// beside that loop as a "turn", of which there is at most one, so she can be told
/// to stop in the middle of it.
/// </summary>
public sealed partial class HandsFreeSession(
    IUtteranceSource ears,
    ITextToSpeechService voice,
    Func<IAssistantPipeline> pipeline,
    IHandsFreeHost host,
    TimeProvider clock,
    ILogger<HandsFreeSession> logger) : IAsyncDisposable
{
    /// <summary>How long after a reply somebody can carry on without the wake phrase.</summary>
    public static readonly TimeSpan FollowUp = TimeSpan.FromSeconds(8);

    /// <summary>The end of her last word is still in the air when the speaker says it has finished.</summary>
    private static readonly TimeSpan Reverberation = TimeSpan.FromMilliseconds(250);

    private const int MaximumFailures = 3;

    /// <summary>Said while she is busy, these interrupt her without the wake phrase.</summary>
    private static readonly HashSet<string> Interruptions =
        ["stop", "stop talking", "stop it", "ok stop", "okay stop", "cancel", "cancel that", "quiet", "be quiet", "enough", "thats enough", "never mind", "nevermind"];

    /// <summary>Said to an attentive ADA, these end the exchange rather than start another.</summary>
    private static readonly HashSet<string> Dismissals =
        ["stop", "cancel", "never mind", "nevermind", "nothing", "no", "no thanks", "no thank you", "thanks", "thank you", "thats all", "thats it", "bye", "goodbye"];

    private static readonly HashSet<string> GoodNights =
        ["stop listening", "go to sleep", "turn off hands free"];

    private static readonly HashSet<string> Repeats =
        ["repeat that", "say that again", "what did you say", "repeat"];

    private static readonly HashSet<string> FreshStarts =
        ["new conversation", "start a new conversation", "start over", "new chat"];

    private readonly Lock _gate = new();

    private CancellationTokenSource? _life;
    private CancellationTokenSource? _hearing;
    private CancellationTokenSource? _turnCts;
    private TaskCompletionSource _quiet = Finished();
    private Task _run = Task.CompletedTask;
    private Task _turn = Task.CompletedTask;
    private ITimer? _attention;
    private long _attentiveUntil = long.MinValue;
    private HandsFreeOptions _options = new(WakePhrase.Default, CultureInfo.InvariantCulture, null);
    private WakePhrase _wake = new(WakePhrase.Default);
    private Guid? _conversationId;
    private string? _lastReply;
    private readonly CaptionPage _caption = new();

    public event Action? Changed;

    /// <summary>
    /// ADA used a tool, by name. Raised once the turn is over, however it ended, so
    /// that whatever the tool changed can be fetched afresh. May be on any thread.
    /// </summary>
    public event Action<string>? ToolUsed;

    /// <summary>Sees everything heard before it is treated as a request. See <see cref="AlertAnswer"/>.</summary>
    public AlertAnswer? Alerts { get; set; }

    public bool IsSupported => ears.IsSupported;

    /// <summary>Whether she can be interrupted by voice here, or only by <see cref="Attend"/>.</summary>
    public bool HearsWhileSpeaking => ears.HearsWhileSpeaking;

    /// <summary>See <see cref="IUtteranceSource.KeepsAudioOnDevice"/>.</summary>
    public bool KeepsAudioOnDevice => ears.KeepsAudioOnDevice;

    public bool IsOn { get; private set; }

    /// <summary>
    /// <see cref="VoiceSessionState.Idle"/> means waiting for the wake phrase;
    /// <see cref="VoiceSessionState.Listening"/> means anything said is for her.
    /// </summary>
    public VoiceSessionState State { get; private set; }

    /// <summary>What wakes her, for display.</summary>
    public string Phrase => _options.Phrase;

    /// <summary>What is holding things up while getting ready, such as a model download. Null once listening.</summary>
    public string? Preparing { get; private set; }

    /// <summary>The last thing said to her.</summary>
    public string? Heard { get; private set; }

    /// <summary>Her answer so far.</summary>
    public string? Reply { get; private set; }

    /// <summary>
    /// The part of her answer being spoken, a small display's worth at a time. Unlike
    /// <see cref="Reply"/> it keeps pace with her voice, not with the model.
    /// </summary>
    public string Caption => _caption.Text;

    /// <summary>The web pages her answer drew on.</summary>
    public IReadOnlyList<WebSource> Sources { get; private set; } = [];

    public string? Error { get; private set; }

    /// <summary>Starts listening. Returns at once; progress shows in <see cref="Preparing"/>.</summary>
    public void Start(HandsFreeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        lock (_gate)
        {
            if (IsOn)
            {
                return;
            }

            IsOn = true;
            _options = options;
            _wake = new WakePhrase(options.Phrase);
            _life = new CancellationTokenSource();
            _quiet = Finished();
            Preparing = "Getting ready to listen\u2026";
            Error = Heard = Reply = null;
            Sources = [];

            var previous = _run;
            var life = _life;

            // Off the caller's context: this outlives the page that started it.
            _run = Task.Run(async () =>
            {
                await previous;
                await RunAsync(life);
            });
        }

        Changed?.Invoke();
    }

    /// <summary>Stops listening, talking and thinking, and releases the microphone.</summary>
    public async Task StopAsync()
    {
        RequestStop();
        await _run;
    }

    /// <summary>
    /// Does what saying the wake phrase does, for a button: interrupts whatever is
    /// going on and listens.
    /// </summary>
    public void Attend()
    {
        if (IsOn && Preparing is null)
        {
            Begin(_ => Task.CompletedTask);
        }
    }

    /// <summary>
    /// Says something nobody asked for, once she has finished what she is doing.
    /// Completes when it has been said or interrupted. False if she is not on, so
    /// that it can be said some other way.
    ///
    /// She does not listen for a follow-up afterwards: the user did not start this,
    /// and may well be talking to somebody else.
    /// </summary>
    public async Task<bool> AnnounceAsync(string text, CancellationToken cancellationToken)
    {
        Task? saying = null;

        while (saying is null)
        {
            Task current;

            lock (_gate)
            {
                if (Preparing is not null || _life is not { IsCancellationRequested: false })
                {
                    return false;
                }

                current = _turn;

                if (current.IsCompleted)
                {
                    saying = Begin(token => AnnounceAsync(text, token, cancellationToken), attentive: false);
                    break;
                }
            }

            // Turns never throw, so only our own cancellation can end this early.
            await current.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            if (cancellationToken.IsCancellationRequested)
            {
                return true;
            }
        }

        await saying;
        return true;
    }

    private async Task AnnounceAsync(string text, CancellationToken interrupted, CancellationToken silenced)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(interrupted, silenced);

        Heard = null;
        _lastReply = text;

        try
        {
            await SayAsync(text, either.Token);
        }
        catch (OperationCanceledException) when (!interrupted.IsCancellationRequested)
        {
            // Silenced. Nothing took its place, so the turn ends in the ordinary way.
        }
    }

    private void RequestStop()
    {
        lock (_gate)
        {
            _life?.Cancel();
        }
    }

    private async Task RunAsync(CancellationTokenSource life)
    {
        host.StopRequested += RequestStop;

        try
        {
            if (!await ears.RequestPermissionAsync(life.Token))
            {
                throw new SpeechUnavailableException(
                    "ADA is not allowed to use the microphone. Allow it in this device's settings and try again.");
            }

            // Permission first, because Android refuses to start a microphone
            // service without it. Preparation after, because the service has to
            // start while the app is still in front, and a download takes minutes.
            host.Began();
            await ears.PrepareAsync(new Preparation(this), life.Token);

            Preparing = null;
            Set(VoiceSessionState.Idle);

            await ListenAsync(life.Token);
        }
        catch (OperationCanceledException) when (life.IsCancellationRequested)
        {
        }
        catch (SpeechUnavailableException ex)
        {
            Error = ex.Message;
        }
#pragma warning disable CA1031 // Nobody awaits this, so an escaped exception would
        // leave the UI claiming to listen with nothing listening.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            CoreLog.HandsFreeFailed(logger, ex);
            Error = "Hands-free listening stopped unexpectedly.";
        }
        finally
        {
            host.StopRequested -= RequestStop;

            // The turn hangs off this token, and never throws.
            await life.CancelAsync();
            await _turn;

            lock (_gate)
            {
                _attention?.Dispose();
                _attention = null;
                _attentiveUntil = long.MinValue;
                _life = null;
                life.Dispose();
            }

            host.Ended();

            Preparing = null;
            State = VoiceSessionState.Idle;
            IsOn = false;
            Changed?.Invoke();
        }
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        var failures = 0;

        while (true)
        {
            await _quiet.Task.WaitAsync(cancellationToken);

            CancellationTokenSource hearing;

            lock (_gate)
            {
                // She may have started talking since the wait above finished.
                if (!_quiet.Task.IsCompleted)
                {
                    continue;
                }

                hearing = _hearing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            }

            try
            {
                await foreach (var utterance in ears.ListenAsync(_options.Culture, _options.Phrase, hearing.Token))
                {
                    failures = 0;
                    OnHeard(utterance);
                }

                hearing.Token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("The microphone stopped.");
            }
            catch (OperationCanceledException) when (hearing.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (Exception ex) when (ex is not (SpeechUnavailableException or OperationCanceledException))
            {
                // Something as brief as a dropped connection or another app taking
                // the microphone should not end a day of listening.
                if (++failures > MaximumFailures)
                {
                    throw new SpeechUnavailableException($"ADA cannot listen at the moment. {ex.Message}", ex);
                }

                CoreLog.ListeningRetried(logger, ex, failures);
                await Task.Delay(TimeSpan.FromSeconds(1 << failures), clock, cancellationToken);
            }
            finally
            {
                lock (_gate)
                {
                    _hearing = null;
                    hearing.Dispose();
                }
            }
        }
    }

    private void OnHeard(Utterance utterance)
    {
        // Whisper labels sounds that are not speech: [BLANK_AUDIO], (door closes).
        var text = SoundLabel().Replace(utterance.Text, " ").Trim();
        var words = WakePhrase.Normalise(text);

        if (words.Length == 0)
        {
            return;
        }

        var woken = _wake.TryMatch(text, out var command);
        var attentive = _turn.IsCompleted && utterance.StartedAt <= Interlocked.Read(ref _attentiveUntil);

        // An alarm going off can be answered without the wake phrase, even while she
        // is speaking, which she mostly will be.
        if (Alerts?.Invoke(woken ? WakePhrase.Normalise(command) : words, woken || attentive) is { } answer)
        {
            Begin(
                async token =>
                {
                    if (await answer() is { } said)
                    {
                        await SayAsync(said, token);
                    }
                },
                attentive: false);
            return;
        }

        if (!_turn.IsCompleted)
        {
            // Busy. Without the wake phrase, only a plain "stop" counts: the rest is
            // the room, or her own voice.
            if (!woken && Interruptions.Contains(words))
            {
                Begin(_ => Task.CompletedTask);
                return;
            }
        }
        else if (!woken && attentive)
        {
            woken = true;
            command = text;
        }

        if (woken)
        {
            Obey(command);
        }
    }

    private void Obey(string command)
    {
        var words = WakePhrase.Normalise(command);

        if (words.Length == 0)
        {
            Begin(token => SayAsync("Yes?", token));
        }
        else if (GoodNights.Contains(words))
        {
            Begin(async token =>
            {
                await SayAsync("Okay, I'll stop listening.", token);
                RequestStop();
            });
        }
        else if (Repeats.Contains(words) && _lastReply is { } last)
        {
            Begin(token => SayAsync(last, token));
        }
        else if (FreshStarts.Contains(words))
        {
            _conversationId = null;
            _lastReply = null;
            Begin(token => SayAsync("Okay, starting fresh.", token));
        }

        // After a question, "no" is an answer and belongs to the model.
        else if (Dismissals.Contains(words) && _lastReply?.EndsWith('?') is not true)
        {
            Interlocked.Exchange(ref _attentiveUntil, long.MinValue);
            Set(VoiceSessionState.Idle);
        }
        else
        {
            Begin(token => AskAsync(command, token));
        }
    }

    /// <summary>
    /// Replaces whatever she is doing. Once <paramref name="act"/> finishes she is
    /// attentive, or waiting for the wake phrase if <paramref name="attentive"/> is false.
    /// </summary>
    private Task Begin(Func<CancellationToken, Task> act, bool attentive = true)
    {
        lock (_gate)
        {
            if (_life is not { IsCancellationRequested: false } life)
            {
                return Task.CompletedTask;
            }

            _turnCts?.Cancel();
            _turnCts = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
            return _turn = TurnAsync(_turn, act, attentive, _turnCts);
        }
    }

    private async Task TurnAsync(
        Task previous,
        Func<CancellationToken, Task> act,
        bool attentive,
        CancellationTokenSource cts)
    {
        await Task.Yield();
        await previous;

        _caption.Clear();
        var token = cts.Token;

        try
        {
            try
            {
                await act(token);
            }
            catch (Exception ex) when (ex is AdaUnreachableException or IOException or HttpRequestException)
            {
                await FailAsync("I can't reach the server right now.", token);
            }
            catch (AdaApiException ex)
            {
                await FailAsync(ex.IsAuthFailure ? "I need you to sign in again." : "The server could not do that.", token);
            }

            token.ThrowIfCancellationRequested();

            if (attentive)
            {
                BeAttentive();
            }
            else
            {
                Set(VoiceSessionState.Idle);
            }
        }
        catch (OperationCanceledException)
        {
            // Interrupted. Whatever interrupted it decides what happens next.
        }
#pragma warning disable CA1031 // A turn is never awaited for its result, and one bad
        // reply must not end the session.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            CoreLog.HandsFreeFailed(logger, ex);
            Error = "Something went wrong with that one.";
            Set(VoiceSessionState.Idle);
        }
        finally
        {
            lock (_gate)
            {
                if (_turnCts == cts)
                {
                    _turnCts = null;
                }

                cts.Dispose();
            }
        }
    }

    private async Task AskAsync(string command, CancellationToken cancellationToken)
    {
        Heard = command;
        Reply = Error = null;
        Sources = [];
        Set(VoiceSessionState.Thinking);

        var sentences = Channel.CreateUnbounded<string>();
        var speaking = SpeakAsync(sentences.Reader, cancellationToken);
        string? failure;

        try
        {
            failure = await ReadReplyAsync(command, sentences.Writer, cancellationToken);
        }
        finally
        {
            sentences.Writer.Complete();
            await speaking.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        await speaking;

        if (failure is not null)
        {
            await FailAsync(failure, cancellationToken);
        }
    }

    /// <summary>Runs the turn, passing sentences on as they complete. Returns what went wrong, if the server said so.</summary>
    private async Task<string?> ReadReplyAsync(
        string command,
        ChannelWriter<string> sentences,
        CancellationToken cancellationToken)
    {
        var splitter = new SpeechText();
        var reply = new StringBuilder();
        var used = new List<string>();

        // Stands unless the server says how the turn ended. A dropped connection
        // looks like an ordinary end of stream, and silence would leave somebody
        // without a screen wondering whether they were heard.
        string? failure = "I lost the connection before I finished.";

        var request = new ChatRequest(_conversationId, command) { TimeZoneId = _options.TimeZoneId, IsSpoken = true };

        try
        {
            await foreach (var evt in pipeline().RunAsync(request, cancellationToken))
            {
                switch (evt.Type)
                {
                    case ChatStreamEvent.DeltaType when evt.Text is { } text:
                        reply.Append(text);

                        foreach (var sentence in splitter.Push(text))
                        {
                            sentences.TryWrite(sentence);
                        }

                        Reply = reply.ToString();
                        Changed?.Invoke();
                        break;

                    case ChatStreamEvent.ToolType:
                        used.Add(evt.Text ?? string.Empty);

                        // "Let me check." is worth saying now, while the checking happens.
                        if (splitter.Finish() is { Length: > 0 } aside)
                        {
                            sentences.TryWrite(aside);
                            reply.Append(' ');
                        }

                        break;

                    case ChatStreamEvent.SourcesType when evt.Sources is { } sources:
                        Sources = [.. Sources.Concat(sources).DistinctBy(s => s.Url)];
                        Changed?.Invoke();
                        break;

                    case ChatStreamEvent.DoneType:
                        _conversationId = evt.ConversationId ?? _conversationId;
                        failure = null;
                        break;

                    case ChatStreamEvent.ErrorType:
                        failure = evt.Error ?? "The server could not do that.";
                        break;

                    default:
                        break;
                }
            }
        }
        finally
        {
            // Even if this was interrupted: the change may already have been made.
            foreach (var tool in used)
            {
                ToolUsed?.Invoke(tool);
            }
        }

        if (splitter.Finish() is { Length: > 0 } rest)
        {
            sentences.TryWrite(rest);
        }

        _lastReply = reply.ToString().Trim();
        return failure;
    }

    private async Task FailAsync(string message, CancellationToken cancellationToken)
    {
        Error = message;
        await SpeakAsync(message, cancellationToken);
    }

    private async Task SayAsync(string text, CancellationToken cancellationToken)
    {
        Reply = text;
        Error = null;
        Sources = [];
        await SpeakAsync(SpeechText.ForSpeaking(text), cancellationToken);
    }

    private async Task SpeakAsync(string text, CancellationToken cancellationToken)
    {
        var one = Channel.CreateUnbounded<string>();
        one.Writer.TryWrite(text);
        one.Writer.Complete();

        await SpeakAsync(one.Reader, cancellationToken);
    }

    /// <summary>Says each sentence as it arrives, not listening meanwhile where she would hear herself.</summary>
    private async Task SpeakAsync(ChannelReader<string> sentences, CancellationToken cancellationToken)
    {
        if (!await sentences.WaitToReadAsync(cancellationToken) || !voice.IsSupported)
        {
            return;
        }

        CoverEars();

        try
        {
            Set(VoiceSessionState.Speaking);

            await foreach (var sentence in sentences.ReadAllAsync(cancellationToken))
            {
                _caption.Add(sentence);
                Changed?.Invoke();
                await voice.SpeakAsync(sentence, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (!ears.HearsWhileSpeaking)
            {
                await Task.Delay(Reverberation, clock, cancellationToken);
            }
        }
        finally
        {
            _quiet.TrySetResult();
        }
    }

    private void CoverEars()
    {
        if (ears.HearsWhileSpeaking)
        {
            return;
        }

        lock (_gate)
        {
            _quiet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _hearing?.Cancel();
        }
    }

    private void BeAttentive()
    {
        lock (_gate)
        {
            Interlocked.Exchange(
                ref _attentiveUntil,
                clock.GetTimestamp() + (long)(FollowUp.TotalSeconds * clock.TimestampFrequency));

            _attention?.Dispose();
            _attention = clock.CreateTimer(_ => OnAttentionLapsed(), null, FollowUp, Timeout.InfiniteTimeSpan);
        }

        Set(VoiceSessionState.Listening);
    }

    /// <summary>
    /// Only what the UI shows. Whether a late follow-up counts is judged by when
    /// the person started speaking, in <see cref="OnHeard"/>.
    /// </summary>
    private void OnAttentionLapsed()
    {
        if (State == VoiceSessionState.Listening && clock.GetTimestamp() >= Interlocked.Read(ref _attentiveUntil))
        {
            Set(VoiceSessionState.Idle);
        }
    }

    private void Set(VoiceSessionState state)
    {
        State = state;
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private static TaskCompletionSource Finished()
    {
        var source = new TaskCompletionSource();
        source.SetResult();
        return source;
    }

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|\u266A")]
    private static partial Regex SoundLabel();

    /// <summary>Synchronous, unlike <see cref="Progress{T}"/>, so a late report cannot arrive after listening starts.</summary>
    private sealed class Preparation(HandsFreeSession session) : IProgress<string>
    {
        void IProgress<string>.Report(string value)
        {
            session.Preparing = value;
            session.Changed?.Invoke();
        }
    }
}
