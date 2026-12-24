using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Calendar;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Tools;
using Shouldly;
using Xunit;

namespace ADA_MKII_Core.Tests;

public sealed class ToolTests
{
    private readonly NoteShelf _notes = new();
    private readonly Diary _diary = new();
    private readonly AssistantTurnContext _turn;

    public ToolTests()
    {
        _turn = new AssistantTurnContext(new FixedClock());
        _turn.SetZone("Pacific/Auckland");
    }

    [Fact]
    public async Task Adds_a_line_to_a_note_found_by_description()
    {
        _notes.Add("Shopping", "eggs");
        _notes.Add("Work ideas", "robots");

        (await Run(new UpdateNoteTool(_notes), """{"note":"my shopping list","append":"milk"}""")).Ok.ShouldBeTrue();
        _notes.All[0].Content.ShouldBe("eggs\nmilk");
    }

    [Fact]
    public async Task Asks_which_note_when_several_match()
    {
        _notes.Add("Work ideas", "");
        _notes.Add("Party ideas", "");

        (await Run(new UpdateNoteTool(_notes), """{"note":"ideas","append":"x"}""")).Content.ShouldContain("Work ideas; Party ideas");
    }

    [Fact]
    public async Task Deletes_only_after_asking()
    {
        _notes.Add("Shopping", "eggs");
        var tool = new DeleteNoteTool(_notes, _turn);

        // A model claiming agreement in the same breath as the request.
        (await Run(tool, """{"note":"shopping","confirmed":true}""")).Content.ShouldContain("Delete the note \"Shopping\"?");
        _notes.All.Count.ShouldBe(1);

        _turn.PreviousReply = "Delete the note Shopping?";
        (await Run(tool, """{"note":"shopping"}""")).Ok.ShouldBeFalse();
        (await Run(tool, """{"note":"shopping","confirmed":true}""")).Ok.ShouldBeTrue();
        _notes.All.ShouldBeEmpty();
    }

    [Fact]
    public async Task Moves_an_event_keeping_the_date_when_given_only_a_time()
    {
        _diary.Add("Dentist", new DateTime(2026, 8, 21, 15, 0, 0));

        var result = await Run(new UpdateEventTool(_diary, _turn), """{"event":"dentist","starts_at":"16:30"}""");

        result.Content.ShouldContain("Friday 21 August at 16:30");
        Local(_diary.All.Single().StartsUtc).ShouldBe(new DateTime(2026, 8, 21, 16, 30, 0));
    }

    [Fact]
    public async Task Moves_one_of_a_repeating_event_and_leaves_the_rest()
    {
        _diary.Add("Standup", new DateTime(2026, 8, 1, 9, 0, 0), RecurrenceFrequency.Daily);
        var tool = new UpdateEventTool(_diary, _turn);

        (await Run(tool, """{"event":"standup","on":"2026-08-21","starts_at":"10:00"}""")).Content.ShouldContain("only");
        (await Run(tool, """{"event":"standup","on":"2026-08-21","starts_at":"10:00","scope":"one"}""")).Ok.ShouldBeTrue();

        (await On(21)).ShouldBe([new TimeSpan(10, 0, 0)]);
        (await On(22)).ShouldBe([new TimeSpan(9, 0, 0)]);
    }

    [Fact]
    public async Task Moves_every_one_of_a_repeating_event_across_daylight_saving()
    {
        _diary.Add("Standup", new DateTime(2026, 8, 1, 9, 0, 0), RecurrenceFrequency.Daily);

        // New Zealand's clocks go forward on 27 September 2026.
        var result = await Run(new UpdateEventTool(_diary, _turn), """{"event":"standup","on":"2026-10-05","starts_at":"10:00","scope":"all"}""");

        result.Ok.ShouldBeTrue();
        (await On(21)).ShouldBe([new TimeSpan(10, 0, 0)]);
        Local(_diary.All.Single().StartsUtc).ShouldBe(new DateTime(2026, 8, 1, 10, 0, 0));
    }

    [Fact]
    public async Task Cancels_one_of_a_repeating_event_once_confirmed()
    {
        _diary.Add("Standup", new DateTime(2026, 8, 1, 9, 0, 0), RecurrenceFrequency.Daily);
        _turn.PreviousReply = "Delete Standup on Friday?";

        var result = await Run(new CancelEventTool(_diary, _turn), """{"event":"standup","on":"2026-08-21","scope":"one","confirmed":true}""");

        result.Ok.ShouldBeTrue();
        (await On(21)).ShouldBeEmpty();
        (await On(22)).Count.ShouldBe(1);
    }

    private async Task<List<TimeSpan>> On(int day)
    {
        var from = _turn.ToInstant(new DateTime(2026, 8, day));
        var found = await _diary.ListOccurrencesAsync(from, from.AddDays(1), CancellationToken.None);
        return [.. found.Select(o => Local(o.StartsUtc).TimeOfDay)];
    }

    private DateTime Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, _turn.Zone).DateTime;

    private static Task<ToolResult> Run(IAssistantTool tool, string arguments) =>
        tool.InvokeAsync(JsonDocument.Parse(arguments).RootElement, CancellationToken.None);

    /// <summary>Thursday 20 August 2026, noon in Auckland.</summary>
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 8, 20, 0, 0, 0, TimeSpan.Zero);
    }

    private sealed class NoteShelf : INoteStore
    {
        public List<NoteDto> All { get; } = [];

        public void Add(string title, string content) =>
            All.Add(new NoteDto(Guid.NewGuid(), title, content, default, default));

        public Task<IReadOnlyList<NoteDto>> ListAsync(int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NoteDto>>([.. All]);

        public Task<NoteDto?> UpdateAsync(Guid id, UpdateNoteRequest request, CancellationToken cancellationToken)
        {
            var index = All.FindIndex(n => n.Id == id);
            All[index] = All[index] with { Title = request.Title!, Content = request.Content };
            return Task.FromResult<NoteDto?>(All[index]);
        }

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(All.RemoveAll(n => n.Id == id) > 0);

        public Task<NoteDto> CreateAsync(CreateNoteRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<NoteDto?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<NoteDto>> SearchAsync(string query, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>A calendar in memory, using the real recurrence rules.</summary>
    internal sealed class Diary : ICalendarStore
    {
        private const string Zone = "Pacific/Auckland";
        private static readonly TimeZoneInfo ZoneInfo = RecurrenceExpander.ResolveZone(Zone);

        private readonly HashSet<(Guid, DateTimeOffset)> _cancelled = [];

        public List<CalendarEventDto> All { get; } = [];

        public void Add(string title, DateTime local, RecurrenceFrequency repeats = RecurrenceFrequency.None)
        {
            var starts = new DateTimeOffset(local, ZoneInfo.GetUtcOffset(local));
            All.Add(new CalendarEventDto(Guid.NewGuid(), title, null, null, starts, starts.AddHours(1), false, true, 15,
                new RecurrenceDto(repeats, 1, null, null), Zone, default));
        }

        public Task<CalendarEventDto> CreateAsync(CreateEventRequest request, CancellationToken cancellationToken)
        {
            var created = new CalendarEventDto(Guid.NewGuid(), request.Title, request.Location, request.Notes, request.StartsUtc,
                request.EndsUtc!.Value, request.IsAllDay, request.ReminderEnabled, request.ReminderMinutesBefore,
                request.Recurrence ?? RecurrenceDto.None, request.TimeZoneId, default);
            All.Add(created);
            return Task.FromResult(created);
        }

        public Task<CalendarEventDto?> GetAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(All.Find(e => e.Id == id));

        public Task<IReadOnlyList<EventOccurrenceDto>> ListOccurrencesAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EventOccurrenceDto>>([.. All
                .SelectMany(e => RecurrenceExpander.Expand(e.StartsUtc, e.EndsUtc, e.Recurrence, ZoneInfo, fromUtc, toUtc)
                    .Where(o => !_cancelled.Contains((e.Id, o.Item1)))
                    .Select(o => new EventOccurrenceDto(e.Id, e.Title, e.Location, o.Item1, o.Item2, e.IsAllDay,
                        e.ReminderEnabled, e.ReminderMinutesBefore, e.Recurrence.Repeats, e.TimeZoneId)))
                .OrderBy(o => o.StartsUtc)]);

        public Task<CalendarEventDto?> UpdateAsync(Guid id, UpdateEventRequest request, CancellationToken cancellationToken)
        {
            var index = All.FindIndex(e => e.Id == id);
            All[index] = All[index] with { Title = request.Title, StartsUtc = request.StartsUtc, EndsUtc = request.EndsUtc!.Value };
            return Task.FromResult<CalendarEventDto?>(All[index]);
        }

        public Task<bool> CancelOccurrenceAsync(Guid eventId, DateTimeOffset occurrenceStartUtc, CancellationToken cancellationToken) =>
            Task.FromResult(_cancelled.Add((eventId, occurrenceStartUtc)));

        public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(All.RemoveAll(e => e.Id == id) > 0);

        public Task<IReadOnlyList<CalendarEventDto>> ListSeriesAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
