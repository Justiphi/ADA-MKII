using System.Threading.Channels;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Logging;
using ADA_MKII_Core.Speech;
using Microsoft.Extensions.Logging;

namespace ADA_MKII_Core.Glasses;

/// <summary>
/// Keeps the lens showing the hands-free conversation. It only watches, as the
/// bar in the app does, so the two always agree.
/// </summary>
public sealed class GlassesDisplay : IAsyncDisposable
{
    /// <summary>
    /// The least time between two changes. A reply arrives many times a second and
    /// every change crosses Bluetooth; only the latest is worth sending.
    /// </summary>
    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(250);

    private readonly HandsFreeSession _session;
    private readonly IGlasses _glasses;
    private readonly TimeProvider _clock;
    private readonly ILogger<GlassesDisplay> _logger;
    private readonly CancellationTokenSource _life = new();

    private readonly Channel<bool> _changes = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private readonly Task _run;

    public GlassesDisplay(
        HandsFreeSession session,
        IGlasses glasses,
        TimeProvider clock,
        ILogger<GlassesDisplay> logger)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(glasses);

        _session = session;
        _glasses = glasses;
        _clock = clock;
        _logger = logger;

        if (!glasses.IsSupported)
        {
            _run = Task.CompletedTask;
            return;
        }

        session.Changed += OnChanged;
        glasses.Changed += OnChanged;
        OnChanged();
        _run = Task.Run(RunAsync);
    }

    /// <summary>What the lens should show for the conversation as it stands.</summary>
    public static GlassesScreen Compose(HandsFreeSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return session switch
        {
            { IsOn: false, Error: { } error } => new("ADA", CaptionPage.Fit(error)),
            { IsOn: false } => new("Hands-free is off", string.Empty),
            { Preparing: { } preparing } => new("ADA", CaptionPage.Fit(preparing)),

            // The question, so that a mishearing is caught before the answer to it.
            { State: VoiceSessionState.Thinking } =>
                new("Thinking\u2026", CaptionPage.Fit(session.Caption is { Length: > 0 } said ? said : session.Heard ?? string.Empty)),

            { State: VoiceSessionState.Speaking } => new("ADA", session.Caption),

            // The answer stays for as long as a follow-up may be asked about it.
            { State: VoiceSessionState.Listening } => new("Listening\u2026", session.Caption),

            // Nearly nothing: this is in front of the wearer's eye all day.
            _ => new("ADA", string.Empty),
        };
    }

    private void OnChanged() => _changes.Writer.TryWrite(true);

    private async Task RunAsync()
    {
        GlassesScreen? shown = null;

        try
        {
            await foreach (var _ in _changes.Reader.ReadAllAsync(_life.Token))
            {
                if (_glasses.State != GlassesState.Ready)
                {
                    shown = null;
                    continue;
                }

                var screen = Compose(_session);

                if (screen == shown)
                {
                    continue;
                }

                try
                {
                    await _glasses.ShowAsync(screen, _life.Token);
                    shown = screen;
                }
#pragma warning disable CA1031 // The conversation goes on without the lens.
                catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    CoreLog.GlassesNotDrawn(_logger, ex);
                }

                await Task.Delay(Pace, _clock, _life.Token);
            }
        }
        catch (OperationCanceledException) when (_life.IsCancellationRequested)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        _session.Changed -= OnChanged;
        _glasses.Changed -= OnChanged;

        await _life.CancelAsync();
        await _run;
        _life.Dispose();
    }
}
