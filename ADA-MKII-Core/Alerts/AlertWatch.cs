using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Calendar;
using ADA_MKII_Core.Client;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Logging;
using ADA_MKII_Core.Pipeline;
using Microsoft.Extensions.Logging;

namespace ADA_MKII_Core.Alerts;

/// <summary>Where <see cref="AlertWatch"/> gets what it watches.</summary>
public sealed record AlertSources(
    IAlarmStore Alarms,
    ICalendarStore Calendar,
    IBriefingProvider Briefing,
    ISettingsStore Settings);

/// <summary>Something ADA has pointed out, kept on screen until it is over or put away.</summary>
public sealed record AlertNotice(string Key, string Text, DateTimeOffset UntilUtc);

/// <summary>
/// Watches the clock so that ADA can speak first: timers and alarms going off,
/// events about to start, and the morning briefing.
///
/// It runs in each open app and not on the server, because it is the device that
/// has a voice. The server only remembers what was set, so a timer started on the
/// phone also sounds on the PC, and answering it on either silences both. With the
/// app closed, the phone's own notifications take over; see ReminderSync.
///
/// Everything is decided on one loop. The lists it publishes are replaced and never
/// altered, and <see cref="Changed"/> may be raised on any thread.
/// </summary>
/// <param name="sources">Resolved for each use, because a client keeps the server address it was made with.</param>
public sealed partial class AlertWatch(
    Func<AlertSources> sources,
    IAnnouncer announcer,
    TimeProvider clock,
    ILogger<AlertWatch> logger) : IAsyncDisposable
{
    /// <summary>How soon a timer set on another device is known about here.</summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    /// <summary>While something sounds, so that answering it elsewhere is noticed quickly.</summary>
    private static readonly TimeSpan SoundingRefresh = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan PreferencesInterval = TimeSpan.FromMinutes(5);

    /// <summary>The pause between one announcement of an unanswered timer and the next.</summary>
    private static readonly TimeSpan RepeatInterval = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How often a ring is announced before she gives up. An alarm may have somebody
    /// to wake; a timer nobody answers is in an empty room.
    /// </summary>
    private const int TimerAnnouncements = 5;

    private const int AlarmAnnouncements = 15;

    /// <summary>The longest lead a reminder can have is a week.</summary>
    private static readonly TimeSpan EventHorizon = TimeSpan.FromDays(8);

    /// <summary>A briefing this late is no longer a morning briefing.</summary>
    private static readonly TimeSpan BriefingWindow = TimeSpan.FromHours(3);

    /// <summary>Answers that work without the wake phrase, so nothing a room says by accident.</summary>
    private static readonly HashSet<string> Stops =
    [
        "stop", "stop it", "ok stop", "okay stop", "stop the timer", "stop the alarm", "stop timer", "stop alarm",
        "turn it off", "turn off the alarm", "turn off the timer", "dismiss", "dismiss it", "alarm off", "timer off",
        "quiet", "be quiet", "silence", "enough",
    ];

    private static readonly HashSet<string> Acknowledgements =
        ["ok", "okay", "thanks", "thank you", "got it", "done", "cancel", "cancel it", "im up", "im awake", "ok thanks", "okay thanks"];

    private static readonly Dictionary<string, int> Numbers = new(StringComparer.Ordinal)
    {
        ["a"] = 1, ["an"] = 1, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6,
        ["seven"] = 7, ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["fifteen"] = 15, ["twenty"] = 20, ["thirty"] = 30,
    };

    private readonly Lock _gate = new();

    /// <summary>Rings answered here, in case the server has not caught up.</summary>
    private readonly ConcurrentDictionary<Ring, bool> _answered = new();

    private readonly ConcurrentDictionary<Ring, int> _announced = new();

    private readonly HashSet<string> _pointedOut = [];

    private CancellationTokenSource? _life;
    private CancellationTokenSource? _speech;
    private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _run = Task.CompletedTask;

    private string? _timeZoneId;
    private string? _address;
    private IReadOnlyList<EventOccurrenceDto> _events = [];
    private DateTimeOffset _nextRefresh;
    private DateTimeOffset _nextPreferences;
    private DateTimeOffset _nextAnnouncement;
    private DateTimeOffset _eventsCheckedTo;
    private DateOnly? _briefed;

    /// <summary>One occasion of one alarm going off.</summary>
    private readonly record struct Ring(Guid Id, DateTimeOffset DueUtc)
    {
        public static Ring Of(AlarmDto alarm) => new(alarm.Id, alarm.DueUtc);
    }

    /// <summary>Something to redraw.</summary>
    public event Action? Changed;

    /// <summary>What is set has changed, here or on another device.</summary>
    public event Action? AlarmsChanged;

    /// <summary>Everything set, soonest first, with those that have gone off at the front.</summary>
    public IReadOnlyList<AlarmDto> Alarms { get; private set; } = [];

    public IReadOnlyList<AlertNotice> Notices { get; private set; } = [];

    public AlertPreferences Preferences { get; private set; } = new();

    public TimeZoneInfo Zone { get; private set; } = TimeZoneInfo.Utc;

    public bool IsOn => _life is not null;

    /// <summary>Starts watching. Does nothing if already doing so.</summary>
    public void Start(string? timeZoneId)
    {
        lock (_gate)
        {
            if (_life is not null)
            {
                return;
            }

            _timeZoneId = timeZoneId;
            Zone = RecurrenceExpander.ResolveZone(timeZoneId);
            _nextRefresh = _nextPreferences = _nextAnnouncement = DateTimeOffset.MinValue;
            _eventsCheckedTo = clock.GetUtcNow();
            _briefed = null;
            _life = new CancellationTokenSource();

            var life = _life;
            _run = Task.Run(() => RunAsync(life.Token));
        }

        announcer.AnswerWith(Answer);
    }

    /// <summary>Stops, and forgets everything, so the next person to sign in sees none of it.</summary>
    public async Task StopAsync()
    {
        CancellationTokenSource? life;

        lock (_gate)
        {
            life = _life;
            _life = null;
        }

        if (life is null)
        {
            return;
        }

        announcer.AnswerWith(null);
        await life.CancelAsync();
        await _run;
        life.Dispose();

        Alarms = [];
        Notices = [];
        _events = [];
        _pointedOut.Clear();
        _answered.Clear();
        _announced.Clear();
        Changed?.Invoke();
    }

    /// <summary>Looks again now. Call it after anything that may have changed a timer, an event or the preferences.</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            _nextRefresh = _nextPreferences = DateTimeOffset.MinValue;
            _wake.TrySetResult();
        }
    }

    /// <summary>Whether it has gone off and is recent enough to be making a noise about.</summary>
    public bool IsSounding(AlarmDto alarm)
    {
        ArgumentNullException.ThrowIfNull(alarm);

        var late = clock.GetUtcNow() - alarm.DueUtc;
        return late >= TimeSpan.Zero && late <= AlarmSchedule.Grace;
    }

    /// <summary>Silences it at once here, then everywhere.</summary>
    public Task DismissAsync(AlarmDto alarm) => AnswerAsync(alarm, s => s.DismissAsync(alarm.Id, alarm.DueUtc, CancellationToken.None));

    public Task SnoozeAsync(AlarmDto alarm, int minutes) =>
        AnswerAsync(alarm, s => Snooze.Async(s, alarm, clock.GetUtcNow().AddMinutes(minutes), CancellationToken.None));

    /// <summary>Removes it altogether, whether or not it has gone off.</summary>
    public Task CancelAsync(AlarmDto alarm) => AnswerAsync(alarm, s => s.DeleteAsync(alarm.Id, CancellationToken.None));

    public void PutAway(AlertNotice notice)
    {
        Notices = [.. Notices.Where(n => n != notice)];
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private async Task AnswerAsync(AlarmDto alarm, Func<IAlarmStore, Task> act)
    {
        ArgumentNullException.ThrowIfNull(alarm);

        _answered[Ring.Of(alarm)] = true;
        Alarms = [.. Alarms.Where(a => a != alarm)];

        lock (_gate)
        {
            _speech?.Cancel();
        }

        Changed?.Invoke();

        try
        {
            await act(sources().Alarms);
        }
        catch (Exception ex) when (ex is (AdaUnreachableException or AdaApiException) && alarm.DueUtc > clock.GetUtcNow())
        {
            // Still set, so it must still go off. One already sounding stays silent:
            // whoever answered it does not want to do so again.
            _answered.TryRemove(Ring.Of(alarm), out _);
            throw;
        }
        finally
        {
            // Also tells whoever keeps the phone's own notifications, once the list is back.
            Refresh();
        }
    }

    // ---- Answers by voice ----------------------------------------------------

    private Func<Task<string?>>? Answer(string words, bool addressed)
    {
        // Not until it has been announced: "stop" before that is about something else.
        var sounding = Alarms.Where(a => IsSounding(a) && _announced.ContainsKey(Ring.Of(a))).ToList();

        if (sounding.Count == 0)
        {
            return null;
        }

        if (Stops.Contains(words) || (addressed && Acknowledgements.Contains(words)))
        {
            return () => TryAsync(sounding, DismissAsync, null);
        }

        return SnoozeMinutes(words) is { } minutes
            ? () => TryAsync(
                sounding,
                a => SnoozeAsync(a, minutes),
                $"Snoozed for {Briefing.BriefingComposer.Count(minutes, "minute")}.")
            : null;
    }

    private static async Task<string?> TryAsync(List<AlarmDto> alarms, Func<AlarmDto, Task> act, string? done)
    {
        try
        {
            foreach (var alarm in alarms)
            {
                await act(alarm);
            }

            return done;
        }
        catch (Exception ex) when (ex is AdaUnreachableException or AdaApiException)
        {
            // Quiet here regardless. Silence is what was asked for, but a snooze that
            // was not saved will never come back.
            return done is null ? null : "I could not reach the server, so I cannot snooze that.";
        }
    }

    /// <summary>"Snooze", "snooze for five minutes". Null for anything else, which the model can deal with.</summary>
    private static int? SnoozeMinutes(string words)
    {
        var match = SnoozeRequest().Match(words);

        if (!match.Success)
        {
            return null;
        }

        var number = match.Groups["n"];

        if (!number.Success)
        {
            return Snooze.DefaultMinutes;
        }

        int? value = Numbers.TryGetValue(number.Value, out var named) ? named
            : int.TryParse(number.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed
            : null;

        return value * (match.Groups["hours"].Success ? 60 : 1) is { } minutes and >= 1 and <= 24 * 60 ? minutes : null;
    }

    [GeneratedRegex(@"^snooze( it| that)?( (for )?(?<n>\w+) (minutes?|(?<hours>hours?))( please)?)?$")]
    private static partial Regex SnoozeRequest();

    // ---- The loop ------------------------------------------------------------

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                Task wake;
                bool stale;

                lock (_gate)
                {
                    stale = clock.GetUtcNow() >= _nextRefresh;

                    if (_wake.Task.IsCompleted)
                    {
                        _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    }

                    wake = _wake.Task;
                }

                if (stale)
                {
                    await RefreshAsync(cancellationToken);
                }

                if (await SpeakUpAsync(cancellationToken))
                {
                    continue;
                }

                await wake.WaitAsync(UntilNextThing(), clock, cancellationToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // Nobody awaits this, and one failure must not cost
            // the user every timer after it.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                CoreLog.AlertWatchFailed(logger, ex);

                await Task.Delay(SoundingRefresh, clock, cancellationToken)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var from = sources();
        bool preferences;

        lock (_gate)
        {
            preferences = now >= _nextPreferences;
            _nextRefresh = now + (Alarms.Any(a => IsSounding(a) && HasMoreToSay(a)) ? SoundingRefresh : RefreshInterval);

            if (preferences)
            {
                _nextPreferences = now + PreferencesInterval;
            }
        }

        try
        {
            var alarms = await from.Alarms.ListAsync(cancellationToken);
            var before = Alarms;

            Alarms = [.. alarms.Where(a => !_answered.ContainsKey(Ring.Of(a)))];

            if (!before.SequenceEqual(Alarms))
            {
                AlarmsChanged?.Invoke();
            }

            _events = await from.Calendar.ListOccurrencesAsync(now, now + EventHorizon, cancellationToken);

            if (preferences)
            {
                Preferences = await AlertPreferences.LoadAsync(from.Settings, cancellationToken);
                _address = (await Persona.LoadAsync(from.Settings, cancellationToken)).Address;
            }
        }
        catch (Exception ex) when (ex is AdaUnreachableException or AdaApiException)
        {
            // Offline. What is already known still goes off on time.
        }

        Notices = [.. Notices.Where(n => n.UntilUtc > now)];
        Changed?.Invoke();
    }

    /// <summary>Says the most pressing thing there is to say. False if there was nothing.</summary>
    private async Task<bool> SpeakUpAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var due = Alarms.Where(a => IsSounding(a) && HasMoreToSay(a)).ToList();

        if (due.Count > 0 && now >= _nextAnnouncement)
        {
            foreach (var alarm in due)
            {
                _announced.AddOrUpdate(Ring.Of(alarm), 1, (_, times) => times + 1);
            }

            // Watch closely from now on for an answer given on another device.
            lock (_gate)
            {
                _nextRefresh = Earlier(_nextRefresh, now + SoundingRefresh);
            }

            Changed?.Invoke();

            await SayAsync(Addressed(string.Join(' ', due.Select(a => AlertText.Due(a, Zone)))), Timeout.InfiniteTimeSpan, cancellationToken);
            _nextAnnouncement = clock.GetUtcNow() + RepeatInterval;
            return true;
        }

        // Never talked over by something less urgent.
        if (due.Count > 0)
        {
            return false;
        }

        // The phone may have been asleep, so this looks at everything since last time
        // and not only at this moment.
        var since = _eventsCheckedTo;
        _eventsCheckedTo = now;

        var coming = _events
            .Where(e => e.ReminderEnabled && e.StartsUtc > now && RemindAt(e) > since && RemindAt(e) <= now)
            .Where(e => _pointedOut.Add($"{e.EventId}/{e.StartsUtc.UtcTicks}"))
            .Select(e => new AlertNotice(
                $"{e.EventId}/{e.StartsUtc.UtcTicks}",
                AlertText.Upcoming(e, Local(now), Zone),
                e.StartsUtc))
            .ToList();

        var allowed = Preferences.MaySpeakAt(Local(now));

        if (coming.Count > 0)
        {
            // Shown even when it may not be said.
            Notices = [.. Notices, .. coming];
            Changed?.Invoke();

            if (allowed)
            {
                await SayAsync(Addressed(string.Join(' ', coming.Select(n => n.Text))), UntilNextAlarm(now), cancellationToken);
            }

            return true;
        }

        return allowed && await BriefAsync(now, cancellationToken);
    }

    private async Task<bool> BriefAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var local = Local(now);
        var today = DateOnly.FromDateTime(local.Date);
        var late = local.TimeOfDay - Preferences.BriefingAt.ToTimeSpan();

        if (!Preferences.Briefing
            || !announcer.CanSpeak
            || _briefed == today
            || late < TimeSpan.Zero
            || late > BriefingWindow)
        {
            return false;
        }

        var from = sources();
        var date = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        try
        {
            if (await from.Settings.GetAsync<string>(SettingKeys.LastBriefing, cancellationToken) == date)
            {
                _briefed = today;
                return false;
            }

            var briefing = await from.Briefing.GetAsync(_timeZoneId, cancellationToken);

            // Claimed before it is spoken, or every device in the house reads it out.
            await from.Settings.SetAsync(SettingKeys.LastBriefing, date, cancellationToken);
            _briefed = today;

            await SayAsync(briefing.ToSpeech(), UntilNextAlarm(now), cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is AdaUnreachableException or AdaApiException)
        {
            // Tried again at the next look, for as long as it is still morning.
            return false;
        }
    }

    /// <param name="atMost">Cut off after this long, so that a timer is not kept waiting by small talk.</param>
    private async Task SayAsync(string text, TimeSpan atMost, CancellationToken cancellationToken)
    {
        if (!announcer.CanSpeak)
        {
            return;
        }

        using var deadline = new CancellationTokenSource(atMost, clock);
        using var speech = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        lock (_gate)
        {
            _speech = speech;
        }

        try
        {
            await announcer.SayAsync(text, speech.Token);
        }
        finally
        {
            lock (_gate)
            {
                _speech = null;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private TimeSpan UntilNextThing()
    {
        var now = clock.GetUtcNow();
        DateTimeOffset next;

        lock (_gate)
        {
            next = _nextRefresh;
        }

        foreach (var alarm in Alarms)
        {
            if (alarm.DueUtc > now)
            {
                next = Earlier(next, alarm.DueUtc);
            }
            else if (IsSounding(alarm) && HasMoreToSay(alarm))
            {
                next = Earlier(next, _nextAnnouncement);
            }
        }

        foreach (var remindAt in _events.Where(e => e.ReminderEnabled).Select(RemindAt).Where(t => t > now))
        {
            next = Earlier(next, remindAt);
        }

        // A little over, never under: waking a moment early would find nothing to do.
        var wait = next - now + TimeSpan.FromMilliseconds(20);
        return wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(20);
    }

    private TimeSpan UntilNextAlarm(DateTimeOffset now)
    {
        var next = Alarms.Where(a => a.DueUtc > now).Select(a => a.DueUtc - now).DefaultIfEmpty(Timeout.InfiniteTimeSpan).Min();

        // A timer further off than anyone talks. It also keeps within what a timer accepts.
        return next > TimeSpan.FromHours(1) ? Timeout.InfiniteTimeSpan : next;
    }

    private bool HasMoreToSay(AlarmDto alarm) =>
        _announced.GetValueOrDefault(Ring.Of(alarm)) < (alarm.Kind == AlarmKind.Alarm ? AlarmAnnouncements : TimerAnnouncements);

    /// <summary>With the name the user chose, if they chose one: "Boss. Your pasta timer is done."</summary>
    private string Addressed(string text) =>
        _address is null ? text : $"{char.ToUpper(_address[0], CultureInfo.InvariantCulture)}{_address[1..]}. {text}";

    private DateTimeOffset Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone);

    private static DateTimeOffset RemindAt(EventOccurrenceDto e) => e.StartsUtc.AddMinutes(-e.ReminderMinutesBefore);

    private static DateTimeOffset Earlier(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
