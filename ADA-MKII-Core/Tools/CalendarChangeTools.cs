using System.Globalization;
using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Calendar;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;

namespace ADA_MKII_Core.Tools;

/// <summary>Moves or edits something in the calendar.</summary>
public sealed class UpdateEventTool(ICalendarStore calendar, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "update_event";

    public string Description =>
        "Change something already in the user's calendar: move it, rename it, or change its length, "
        + "place or reminder. Give only what changes. Give starts_at as the user's own local time - "
        + "never convert it to UTC.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "event": { "type": "string", "description": "Which event: its title, or words from it." },
            "on": { "type": "string", "description": "Local date it is on now, e.g. 2026-08-20, if they said. Otherwise the next one is used." },
            "scope": { "type": "string", "enum": ["one", "all"], "description": "For a repeating event: only that date, or every one. Ask if they did not say." },
            "starts_at": { "type": "string", "description": "New local start, e.g. 2026-08-20T15:00, or just 15:00 to keep the date." },
            "duration_minutes": { "type": "integer" },
            "new_title": { "type": "string" },
            "location": { "type": "string" },
            "reminder_minutes_before": { "type": "integer" }
          },
          "required": ["event"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (target, problem) = await EventLookup.FindAsync(calendar, turn, arguments, cancellationToken);

        if (target is null)
        {
            return problem!;
        }

        var series = await calendar.GetAsync(target.EventId, cancellationToken);

        if (series is null)
        {
            return ToolResult.Failure("That event no longer exists.");
        }

        // The event's own zone, so that moving a repeating one keeps its clock time
        // through daylight saving, just as creating it did.
        var zone = series.TimeZoneId is null ? turn.Zone : RecurrenceExpander.ResolveZone(series.TimeZoneId);
        var oldStart = TimeZoneInfo.ConvertTime(target.StartsUtc, turn.Zone).DateTime;
        var newStart = oldStart;

        if (ToolArgs.String(arguments, "starts_at") is not null)
        {
            if (ToolArgs.WallClock(arguments, "starts_at") is not { } wall)
            {
                return ToolResult.Failure("starts_at was unparseable. Use local time, e.g. 2026-08-20T15:00 or 15:00.");
            }

            // A bare time parses onto the first day of the calendar.
            newStart = wall.Year == 1 ? oldStart.Date + wall.TimeOfDay : wall;
        }

        var length = ToolArgs.Int(arguments, "duration_minutes") is { } minutes
            ? TimeSpan.FromMinutes(Math.Clamp(minutes, 0, 1440))
            : target.EndsUtc - target.StartsUtc;

        var title = ToolArgs.String(arguments, "new_title") ?? series.Title;
        var location = ToolArgs.String(arguments, "location") ?? series.Location;
        var reminder = ToolArgs.Int(arguments, "reminder_minutes_before");
        var reminderOn = series.ReminderEnabled || reminder is not null;
        var reminderMinutes = Math.Clamp(reminder ?? series.ReminderMinutesBefore, 0, 60 * 24 * 7);
        var starts = turn.ToInstant(newStart);

        if (target.IsRecurring && EventLookup.OnlyOne(arguments))
        {
            // Create before cancelling: if the second step fails there are two of
            // them, which is easier to notice than none.
            await calendar.CreateAsync(
                new CreateEventRequest(title, starts, starts + length, location, series.Notes,
                    series.IsAllDay, reminderOn, reminderMinutes, null, series.TimeZoneId),
                cancellationToken);

            await calendar.CancelOccurrenceAsync(series.Id, target.StartsUtc, cancellationToken);
        }
        else
        {
            // Everything in the series shifts by as much as this one did.
            var first = TimeZoneInfo.ConvertTime(series.StartsUtc, zone).DateTime
                + (TimeZoneInfo.ConvertTime(starts, zone).DateTime - TimeZoneInfo.ConvertTime(target.StartsUtc, zone).DateTime);
            var firstInstant = new DateTimeOffset(first, zone.GetUtcOffset(first));

            await calendar.UpdateAsync(
                series.Id,
                new UpdateEventRequest(title, firstInstant, firstInstant + length, location, series.Notes,
                    series.IsAllDay, reminderOn, reminderMinutes, series.Recurrence, series.TimeZoneId),
                cancellationToken);
        }

        var scope = target.IsRecurring ? EventLookup.OnlyOne(arguments) ? " Only that one changed." : " Every one changed." : string.Empty;

        return ToolResult.Success($"\"{title}\" is now {EventLookup.When(starts, turn)}, for {length.TotalMinutes:0} minutes.{scope}");
    }
}

/// <summary>Takes something out of the calendar, once the user has confirmed.</summary>
public sealed class CancelEventTool(ICalendarStore calendar, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "cancel_event";

    public string Description =>
        "Remove something from the user's calendar, or skip one date of a repeating event. The first "
        + "call only finds the event and tells you what to ask; call again with confirmed once they "
        + "have said yes. To move an event, use update_event instead.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "event": { "type": "string", "description": "Which event: its title, or words from it." },
            "on": { "type": "string", "description": "Local date it is on, e.g. 2026-08-20, if they said. Otherwise the next one is used." },
            "scope": { "type": "string", "enum": ["one", "all"], "description": "For a repeating event: only that date, or every one. Ask if they did not say." },
            "confirmed": { "type": "boolean", "description": "True only if the user has just said yes to removing this event." }
          },
          "required": ["event"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (target, problem) = await EventLookup.FindAsync(calendar, turn, arguments, cancellationToken);

        if (target is null)
        {
            return problem!;
        }

        var one = target.IsRecurring && EventLookup.OnlyOne(arguments);
        var what = target.IsRecurring && !one
            ? $"every \"{target.Title}\", including past ones"
            : $"\"{target.Title}\" on {EventLookup.When(target.StartsUtc, turn)}";

        if (RecordMatch.NeedsConfirmation(arguments, turn, what) is { } ask)
        {
            return ask;
        }

        var done = one
            ? await calendar.CancelOccurrenceAsync(target.EventId, target.StartsUtc, cancellationToken)
            : await calendar.DeleteAsync(target.EventId, cancellationToken);

        return done
            ? ToolResult.Success($"Removed {what}.")
            : ToolResult.Failure("That event no longer exists.");
    }
}

internal static class EventLookup
{
    private const int DaysAhead = 366;

    public static bool OnlyOne(JsonElement arguments) => ToolArgs.String(arguments, "scope") == "one";

    public static string When(DateTimeOffset instant, AssistantTurnContext turn) =>
        TimeZoneInfo.ConvertTime(instant, turn.Zone).ToString("dddd d MMMM 'at' HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The occurrence meant by the "event" and "on" arguments, or what to tell the
    /// model instead. Also insists on a scope for anything that repeats.
    /// </summary>
    public static async Task<(EventOccurrenceDto? Target, ToolResult? Problem)> FindAsync(
        ICalendarStore calendar,
        AssistantTurnContext turn,
        JsonElement arguments,
        CancellationToken cancellationToken)
    {
        if (ToolArgs.String(arguments, "event") is not { } description)
        {
            return (null, ToolResult.Failure("Say which event."));
        }

        var on = ToolArgs.WallClock(arguments, "on")?.Date;

        if (on is null && ToolArgs.String(arguments, "on") is not null)
        {
            return (null, ToolResult.Failure("on was unparseable. Use a local date, e.g. 2026-08-20."));
        }

        var from = on ?? turn.LocalNow.Date;
        var to = from.AddDays(on is null ? DaysAhead : 1);
        var occurrences = await calendar.ListOccurrencesAsync(turn.ToInstant(from), turn.ToInstant(to), cancellationToken);

        // One entry per event, being its soonest occurrence.
        var events = occurrences.OrderBy(o => o.StartsUtc).DistinctBy(o => o.EventId);
        var found = RecordMatch.Find(events, description, o => o.Title, o => o.Location);

        if (found is not [var target])
        {
            return (null, ToolResult.Failure(found.Count == 0
                ? $"Nothing in the calendar matches \"{description}\"{(on is null ? " in the coming year" : " on that date")}."
                : "Several events match. Ask which one they mean: "
                    + string.Join("; ", found.Take(6).Select(o => $"{o.Title}, {When(o.StartsUtc, turn)}")) + "."));
        }

        if (target.IsRecurring && ToolArgs.String(arguments, "scope") is not ("one" or "all"))
        {
            return (null, ToolResult.Failure(
                $"\"{target.Title}\" repeats. Ask whether they mean only {When(target.StartsUtc, turn)} or every one, then set scope."));
        }

        return (target, null);
    }
}
