using System.Collections.Concurrent;
using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Alerts;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;
using static ADA_MKII_Core.Tests.HandsFreeSessionTests;

namespace ADA_MKII_Core.Tests;

public sealed class AlertWatchTests : IAsyncDisposable
{
    private const string Zone = "Pacific/Auckland";

    /// <summary>Thursday 20 August 2026, noon in Auckland.</summary>
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 8, 20, 0, 0, 0, TimeSpan.Zero));

    private readonly AlarmShelf _alarms;
    private readonly ToolTests.Diary _diary = new();
    private readonly SettingsShelf _settings = new();
    private readonly Speaker _speaker = new();
    private readonly AlertWatch _watch;

    public AlertWatchTests()
    {
        _alarms = new AlarmShelf(_clock);
        _watch = new AlertWatch(
            () => new AlertSources(_alarms, _diary, new FixedBriefing(), _settings),
            _speaker,
            _clock,
            NullLogger<AlertWatch>.Instance);
    }

    [Fact]
    public async Task Says_when_a_timer_ends_and_again_until_answered()
    {
        await AddAsync(AlarmKind.Timer, "pasta", minutes: 10);
        await StartAsync();

        await PassAsync(TimeSpan.FromMinutes(9.9));
        _speaker.Said.ShouldBeEmpty();

        await PassAsync(TimeSpan.FromSeconds(10));
        _speaker.Said.ShouldBe(["Your pasta timer is done."]);

        await PassAsync(TimeSpan.FromSeconds(22));
        _speaker.Said.Count.ShouldBe(2);

        (await HearAsync("stop")).ShouldBeTrue();
        await PassAsync(TimeSpan.FromMinutes(5));
        _speaker.Said.Count.ShouldBe(2);
        _alarms.All.ShouldBeEmpty();
    }

    [Fact]
    public async Task Gives_up_on_a_timer_nobody_answers_but_still_shows_it()
    {
        await AddAsync(AlarmKind.Timer, null, minutes: 10);
        await StartAsync();

        await PassAsync(TimeSpan.FromMinutes(25));

        _speaker.Said.Count.ShouldBe(5);
        _speaker.Said.First().ShouldBe("Your 10 minute timer is done.");
        _watch.Alarms.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Falls_silent_when_answered_on_another_device()
    {
        var alarm = await AddAsync(AlarmKind.Alarm, null, minutes: 1);
        await StartAsync();
        await PassAsync(TimeSpan.FromSeconds(62));
        _speaker.Said.Count.ShouldBe(1);

        await _alarms.DismissAsync(alarm.Id, alarm.DueUtc, CancellationToken.None);
        await PassAsync(TimeSpan.FromMinutes(2));

        _speaker.Said.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("snooze", 10)]
    [InlineData("snooze for five minutes", 5)]
    [InlineData("snooze it for 20 minutes", 20)]
    [InlineData("snooze an hour", 60)]
    public async Task Snoozes_by_voice(string words, int minutes)
    {
        await AddAsync(AlarmKind.Timer, "pasta", minutes: 1);
        await StartAsync();
        await PassAsync(TimeSpan.FromSeconds(61));

        (await HearAsync(words)).ShouldBeTrue();

        var again = _alarms.All.ShouldHaveSingleItem();
        again.Label.ShouldBe("pasta");
        (again.DueUtc - _clock.GetUtcNow()).ShouldBe(TimeSpan.FromMinutes(minutes), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Leaves_everything_else_for_the_conversation()
    {
        await AddAsync(AlarmKind.Timer, "pasta", minutes: 1);
        await StartAsync();

        // Nothing has gone off yet.
        (await HearAsync("stop")).ShouldBeFalse();

        await PassAsync(TimeSpan.FromSeconds(61));
        (await HearAsync("what is the weather")).ShouldBeFalse();

        // Said by somebody in the room, to somebody else in the room.
        (await HearAsync("thanks")).ShouldBeFalse();
        (await HearAsync("thanks", addressed: true)).ShouldBeTrue();
    }

    [Fact]
    public async Task Answering_a_repeating_alarm_leaves_tomorrows()
    {
        var due = _clock.GetUtcNow().AddMinutes(1);
        await _alarms.CreateAsync(new CreateAlarmRequest(AlarmKind.Alarm, null, due, AlarmDays.All, Zone), CancellationToken.None);
        await StartAsync();
        await PassAsync(TimeSpan.FromSeconds(61));

        (await HearAsync("stop")).ShouldBeTrue();
        await Until(() => _watch.Alarms.Count == 1);

        _watch.Alarms.Single().DueUtc.ShouldBe(due.AddDays(1));
    }

    [Fact]
    public async Task Mentions_an_event_when_its_reminder_is_due_once()
    {
        _diary.Add("Dentist", new DateTime(2026, 8, 20, 12, 30, 0));
        _settings.Values[SettingKeys.PersonaAddress] = "boss";
        await StartAsync();

        await PassAsync(TimeSpan.FromMinutes(14));
        _speaker.Said.ShouldBeEmpty();

        await PassAsync(TimeSpan.FromMinutes(10));
        _speaker.Said.ShouldBe(["Boss. Dentist starts in 15 minutes."]);
        _watch.Notices.Count.ShouldBe(1);

        // It has started, so there is nothing left to point out.
        await PassAsync(TimeSpan.FromMinutes(10));
        _watch.Notices.ShouldBeEmpty();
    }

    [Fact]
    public async Task In_quiet_hours_shows_events_silently_and_still_sounds_alarms()
    {
        _diary.Add("Dentist", new DateTime(2026, 8, 20, 12, 30, 0));
        await AddAsync(AlarmKind.Alarm, null, minutes: 20);
        await new AlertPreferences { QuietFrom = new(11, 0), QuietTo = new(13, 0) }.SaveAsync(_settings, CancellationToken.None);
        await StartAsync();

        await PassAsync(TimeSpan.FromMinutes(16));
        _watch.Notices.Count.ShouldBe(1);
        _speaker.Said.ShouldBeEmpty();

        await PassAsync(TimeSpan.FromMinutes(4.1));
        _speaker.Said.ShouldBe(["This is your 12:20 pm alarm."]);
    }

    [Fact]
    public async Task Reads_the_briefing_once_a_day_on_one_device()
    {
        await new AlertPreferences { Briefing = true, BriefingAt = new(12, 5) }.SaveAsync(_settings, CancellationToken.None);
        await StartAsync();

        await PassAsync(TimeSpan.FromMinutes(4));
        _speaker.Said.ShouldBeEmpty();

        await PassAsync(TimeSpan.FromMinutes(20));
        _speaker.Said.ShouldBe(["Good morning. Nothing is scheduled."]);

        // The app restarts, or another device looks.
        await _watch.StopAsync();
        await StartAsync();
        await PassAsync(TimeSpan.FromMinutes(5));
        _speaker.Said.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_timer_does_not_wait_for_the_briefing_to_finish()
    {
        await new AlertPreferences { Briefing = true, BriefingAt = new(12, 0) }.SaveAsync(_settings, CancellationToken.None);
        await AddAsync(AlarmKind.Timer, "egg", minutes: 1);
        _speaker.NeverFinishes = "Good morning. Nothing is scheduled.";
        await StartAsync();
        await Until(() => _speaker.Said.Count == 1);

        await PassAsync(TimeSpan.FromSeconds(62));

        _speaker.Said.Last().ShouldBe("Your egg timer is done.");
    }

    private Task<AlarmDto> AddAsync(AlarmKind kind, string? label, int minutes) => _alarms.CreateAsync(
        new CreateAlarmRequest(kind, label, _clock.GetUtcNow().AddMinutes(minutes), AlarmDays.None, Zone),
        CancellationToken.None);

    private async Task StartAsync()
    {
        var looked = false;
        void Note() => looked = true;

        _watch.Changed += Note;
        _watch.Start(Zone);
        await Until(() => looked);
        _watch.Changed -= Note;
    }

    /// <summary>Lets time go by in steps small enough for the watch to keep up.</summary>
    private async Task PassAsync(TimeSpan time)
    {
        for (var left = time; left > TimeSpan.Zero; left -= TimeSpan.FromSeconds(2))
        {
            _clock.Advance(left < TimeSpan.FromSeconds(2) ? left : TimeSpan.FromSeconds(2));
            await Task.Delay(1);
        }

        await Task.Delay(50);
    }

    /// <summary>Whether it was taken as an answer.</summary>
    private async Task<bool> HearAsync(string words, bool addressed = false)
    {
        if (_speaker.Answer?.Invoke(words, addressed) is not { } act)
        {
            return false;
        }

        await act();
        return true;
    }

    public async ValueTask DisposeAsync() => await _watch.DisposeAsync();

    private sealed class Speaker : IAnnouncer
    {
        public ConcurrentQueue<string> Said { get; } = new();

        public AlertAnswer? Answer { get; private set; }

        public string? NeverFinishes { get; set; }

        public bool CanSpeak => true;

        public async Task SayAsync(string text, CancellationToken cancellationToken)
        {
            Said.Enqueue(text);

            if (text == NeverFinishes)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }

        public void AnswerWith(AlertAnswer? answer) => Answer = answer;
    }

    private sealed class FixedBriefing : IBriefingProvider
    {
        public Task<BriefingDto> GetAsync(string? timeZoneId, CancellationToken cancellationToken) =>
            Task.FromResult(new BriefingDto("Good morning.", [new(BriefingTopic.Schedule, "Nothing is scheduled.")], default));
    }
}

public sealed class AlarmTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 8, 20, 0, 0, 0, TimeSpan.Zero));
    private readonly AlarmShelf _alarms;
    private readonly SettingsShelf _settings = new();
    private readonly AssistantTurnContext _turn;

    public AlarmTests()
    {
        _alarms = new AlarmShelf(_clock);
        _turn = new AssistantTurnContext(_clock);
        _turn.SetZone("Pacific/Auckland");
    }

    [Fact]
    public void A_weekday_alarm_skips_the_weekend_and_keeps_its_time_through_daylight_saving()
    {
        // Friday 25 September 2026, 7 am. New Zealand's clocks go forward that Sunday.
        var friday = _turn.ToInstant(new DateTime(2026, 9, 25, 7, 0, 0));

        var next = AlarmSchedule.Next(friday, AlarmDays.Weekdays, "Pacific/Auckland", friday);

        TimeZoneInfo.ConvertTime(next, _turn.Zone).DateTime.ShouldBe(new DateTime(2026, 9, 28, 7, 0, 0));
        (next - friday).ShouldBe(TimeSpan.FromHours(71));
    }

    [Theory]
    [InlineData("""{"minutes":10,"name":"pasta"}""", AlarmKind.Timer, "pasta", 600)]
    [InlineData("""{"hours":"1","minutes":1.5}""", AlarmKind.Timer, null, 3690)]
    [InlineData("""{"minutes":20,"remind_to":"check the oven"}""", AlarmKind.Reminder, "check the oven", 1200)]
    public async Task Sets_a_timer(string arguments, AlarmKind kind, string? label, int seconds)
    {
        (await Run(new SetTimerTool(_alarms, _turn), arguments)).Ok.ShouldBeTrue();

        var set = _alarms.All.ShouldHaveSingleItem();
        set.Kind.ShouldBe(kind);
        set.Label.ShouldBe(label);
        (set.DueUtc - _clock.GetUtcNow()).TotalSeconds.ShouldBe(seconds);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"minutes":-5}""")]
    [InlineData("""{"hours":30}""")]
    [InlineData("""{"minutes":"NaN"}""")]
    public async Task Refuses_a_timer_without_a_sensible_length(string arguments) =>
        (await Run(new SetTimerTool(_alarms, _turn), arguments)).Ok.ShouldBeFalse();

    // It is Thursday noon.
    [Theory]
    [InlineData("""{"at":"15:30"}""", "2026-08-20T15:30", AlarmDays.None)]
    [InlineData("""{"at":"07:00"}""", "2026-08-21T07:00", AlarmDays.None)]
    [InlineData("""{"at":"00:00"}""", "2026-08-21T00:00", AlarmDays.None)]
    [InlineData("""{"at":"2026-08-25T07:00"}""", "2026-08-25T07:00", AlarmDays.None)]
    [InlineData("""{"at":"07:00","days":"weekends"}""", "2026-08-22T07:00", AlarmDays.Weekends)]
    [InlineData("""{"at":"15:00","days":"every day"}""", "2026-08-20T15:00", AlarmDays.All)]
    [InlineData("""{"at":"07:00","days":["mon","Thursdays"]}""", "2026-08-24T07:00", AlarmDays.Monday | AlarmDays.Thursday)]
    public async Task Sets_an_alarm(string arguments, string due, AlarmDays days)
    {
        (await Run(new SetAlarmTool(_alarms, _turn), arguments)).Ok.ShouldBeTrue();

        var set = _alarms.All.ShouldHaveSingleItem();
        TimeZoneInfo.ConvertTime(set.DueUtc, _turn.Zone).ToString("yyyy-MM-ddTHH:mm", null).ShouldBe(due);
        set.Days.ShouldBe(days);
    }

    [Theory]
    [InlineData("""{"at":"7ish"}""")]
    [InlineData("""{"at":"2026-08-01T07:00"}""")]
    [InlineData("""{"at":"07:00","days":"fortnightly"}""")]
    public async Task Refuses_an_alarm_it_cannot_read(string arguments)
    {
        (await Run(new SetAlarmTool(_alarms, _turn), arguments)).Ok.ShouldBeFalse();
        _alarms.All.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cancels_by_description_and_asks_when_unsure()
    {
        await Run(new SetTimerTool(_alarms, _turn), """{"minutes":10,"name":"pasta"}""");
        await Run(new SetTimerTool(_alarms, _turn), """{"minutes":5}""");
        await Run(new SetAlarmTool(_alarms, _turn), """{"at":"07:00"}""");
        var tool = new CancelTimerTool(_alarms, _turn);

        (await Run(tool, "{}")).Content.ShouldContain("Pasta timer: 10:00 left");
        (await Run(tool, """{"which":"the pasta timer"}""")).Ok.ShouldBeTrue();
        (await Run(tool, """{"which":"5 minute timer"}""")).Ok.ShouldBeTrue();
        (await Run(tool, """{"which":"7 am"}""")).Ok.ShouldBeTrue();
        _alarms.All.ShouldBeEmpty();
    }

    [Fact]
    public async Task Stays_quiet_for_a_while_when_asked()
    {
        var tool = new DoNotDisturbTool(_settings, _turn);

        (await Run(tool, """{"on":true,"minutes":60}""")).Ok.ShouldBeTrue();
        var quiet = await AlertPreferences.LoadAsync(_settings, CancellationToken.None);
        quiet.MaySpeakAt(_turn.LocalNow).ShouldBeFalse();
        quiet.MaySpeakAt(_turn.LocalNow.AddMinutes(61)).ShouldBeTrue();
        quiet.MaySpeakAt(_turn.LocalNow.AddHours(11)).ShouldBeFalse();
        quiet.MaySpeakAt(_turn.LocalNow.AddHours(18)).ShouldBeFalse();

        await Run(tool, """{"on":false}""");
        (await AlertPreferences.LoadAsync(_settings, CancellationToken.None)).MaySpeakAt(_turn.LocalNow).ShouldBeTrue();
    }

    private static Task<ToolResult> Run(IAssistantTool tool, string arguments) =>
        tool.InvokeAsync(JsonDocument.Parse(arguments).RootElement, CancellationToken.None);
}

/// <summary>Timers in memory, moving on when answered as the real store does.</summary>
internal sealed class AlarmShelf(TimeProvider clock) : IAlarmStore
{
    private ConcurrentDictionary<Guid, AlarmDto> Kept { get; } = new();

    public IReadOnlyList<AlarmDto> All => [.. Kept.Values.OrderBy(a => a.DueUtc)];

    public Task<AlarmDto> CreateAsync(CreateAlarmRequest request, CancellationToken cancellationToken)
    {
        var alarm = new AlarmDto(Guid.NewGuid(), request.Kind, request.Label, request.DueUtc, request.Days, request.TimeZoneId, clock.GetUtcNow());
        Kept[alarm.Id] = alarm;
        return Task.FromResult(alarm);
    }

    public Task<IReadOnlyList<AlarmDto>> ListAsync(CancellationToken cancellationToken) => Task.FromResult(All);

    public Task<bool> DismissAsync(Guid id, DateTimeOffset dueUtc, CancellationToken cancellationToken)
    {
        if (!Kept.TryGetValue(id, out var alarm) || alarm.DueUtc != dueUtc)
        {
            return Task.FromResult(false);
        }

        if (alarm.Repeats)
        {
            Kept[id] = alarm with { DueUtc = AlarmSchedule.Next(dueUtc, alarm.Days, alarm.TimeZoneId, clock.GetUtcNow()) };
            return Task.FromResult(true);
        }

        return DeleteAsync(id, cancellationToken);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(Kept.TryRemove(id, out _));
}

internal sealed class SettingsShelf : ISettingsStore
{
    public ConcurrentDictionary<string, string> Values { get; } = new();

    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken) =>
        Task.FromResult(Values.TryGetValue(key, out var value) ? (T?)(object?)value : default);

    public Task SetAsync<T>(string key, T value, CancellationToken cancellationToken)
    {
        Values[key] = value?.ToString() ?? string.Empty;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SettingDto>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
}
