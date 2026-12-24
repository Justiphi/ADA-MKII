using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Alerts;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;

namespace ADA_MKII_Core.Tools;

/// <summary>
/// The tools whose results a device has to hear about at once, because it is the
/// device that watches the clock.
/// </summary>
public static class AlertTools
{
    public const string DoNotDisturb = "do_not_disturb";

    /// <summary>By name, which is all a client sees. A new one must keep the pattern.</summary>
    public static bool Changes(string? tool) =>
        tool == DoNotDisturb
        || tool?.EndsWith("_timer", StringComparison.Ordinal) == true
        || tool?.EndsWith("_alarm", StringComparison.Ordinal) == true;
}

/// <summary>Starts a countdown, or a reminder a while from now.</summary>
public sealed class SetTimerTool(IAlarmStore alarms, AssistantTurnContext turn) : IAssistantTool
{
    private static readonly TimeSpan Longest = TimeSpan.FromDays(1);

    public string Name => "set_timer";

    public string Description =>
        "Start a timer, or have the user told something after a while, such as \"remind me in twenty minutes "
        + "to check the oven\". You will speak up when it ends. For a clock time use set_alarm; for "
        + "anything more than a day away use create_event.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "hours": { "type": "number" },
            "minutes": { "type": "number" },
            "seconds": { "type": "number" },
            "name": { "type": "string", "description": "What is being timed, as a short noun, e.g. pasta. Only if they said." },
            "remind_to": { "type": "string", "description": "What to tell them when it ends, e.g. check the oven. Only for a reminder." }
          }
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var seconds = (ToolArgs.Number(arguments, "hours") ?? 0) * 3600
            + (ToolArgs.Number(arguments, "minutes") ?? 0) * 60
            + (ToolArgs.Number(arguments, "seconds") ?? 0);

        if (!(seconds >= 1 && seconds <= Longest.TotalSeconds))
        {
            return ToolResult.Failure("A timer needs a length between one second and 24 hours. Ask how long.");
        }

        var length = TimeSpan.FromSeconds(Math.Round(seconds));
        var reminder = TimerArgs.Label(arguments, "remind_to");

        var created = await alarms.CreateAsync(
            new CreateAlarmRequest(
                reminder is null ? AlarmKind.Timer : AlarmKind.Reminder,
                reminder ?? TimerArgs.Label(arguments, "name"),
                turn.Now + length,
                TimeZoneId: turn.Zone.Id),
            cancellationToken);

        return ToolResult.Success(string.Create(
            CultureInfo.InvariantCulture,
            $"Started: {AlertText.Name(created, turn.Zone)}. It ends at {TimeZoneInfo.ConvertTime(created.DueUtc, turn.Zone):HH:mm}."));
    }
}

/// <summary>Sets an alarm for a clock time, once or on chosen days.</summary>
public sealed partial class SetAlarmTool(IAlarmStore alarms, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "set_alarm";

    public string Description =>
        "Set an alarm for a clock time, once or repeating on chosen days: \"wake me at seven\", \"alarm at 6:30 "
        + "on weekdays\". You will speak up when it goes off. For an appointment use create_event. Give the "
        + "user's own local time - never convert it to UTC.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "at": { "type": "string", "description": "Local time as 24-hour HH:mm, e.g. 07:00, for the next time it is that o'clock. Or with a date, e.g. 2026-08-20T07:00." },
            "days": { "type": "string", "description": "Only if it repeats: \"every day\", \"weekdays\", \"weekends\", or day names such as \"monday, thursday\"." },
            "name": { "type": "string", "description": "What it is for, if they said." }
          },
          "required": ["at"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (ParseDays(arguments) is not { } days)
        {
            return ToolResult.Failure("days was not understood. Use \"every day\", \"weekdays\", \"weekends\" or day names.");
        }

        DateTimeOffset due;

        // A bare time comes back dated to the first day of the calendar, except
        // midnight, which there is indistinguishable from nothing at all.
        if (ToolArgs.WallClock(arguments, "at") is { Year: > 1 } wall)
        {
            due = turn.ToInstant(wall);

            if (due <= turn.Now)
            {
                return ToolResult.Failure("That time has already passed. Ask when they mean.");
            }
        }
        else if (TimeOnly.TryParse(ToolArgs.String(arguments, "at"), CultureInfo.InvariantCulture, out var time))
        {
            var today = turn.LocalNow.Date + time.ToTimeSpan();
            due = turn.ToInstant(today);

            if (due <= turn.Now)
            {
                due = turn.ToInstant(today.AddDays(1));
            }
        }
        else
        {
            return ToolResult.Failure("at was missing or unparseable. Use a local time, e.g. 07:00.");
        }

        if (days != AlarmDays.None)
        {
            due = AlarmSchedule.Next(due, days, turn.Zone.Id, due.AddTicks(-1));
        }

        var created = await alarms.CreateAsync(
            new CreateAlarmRequest(AlarmKind.Alarm, TimerArgs.Label(arguments, "name"), due, days, turn.Zone.Id),
            cancellationToken);

        return ToolResult.Success($"Alarm set for {EventLookup.When(created.DueUtc, turn)}{(created.Repeats ? $", then {AlertText.Days(days)}" : null)}.");
    }

    /// <summary>
    /// None when it does not repeat, null when it was meant to but cannot be read.
    /// Works from the raw JSON, because a model may well send a list.
    /// </summary>
    private static AlarmDays? ParseDays(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("days", out var value)
            || value.ValueKind == JsonValueKind.Null)
        {
            return AlarmDays.None;
        }

        var days = AlarmDays.None;
        var understood = true;

        foreach (var word in Word().Matches(value.GetRawText()).Select(m => m.Value.ToLowerInvariant()))
        {
            switch (word)
            {
                case "none" or "once" or "and" or "on" or "every" or "each":
                    break;
                case "day" or "days" or "daily" or "everyday" or "all":
                    days |= AlarmDays.All;
                    break;
                case "weekday" or "weekdays":
                    days |= AlarmDays.Weekdays;
                    break;
                case "weekend" or "weekends":
                    days |= AlarmDays.Weekends;
                    break;
                default:
                    var named = Enum.GetValues<AlarmDays>().FirstOrDefault(d => int.IsPow2((int)d)
                        && word.Length >= 3
                        && $"{d}s".StartsWith(word, StringComparison.OrdinalIgnoreCase));
                    understood &= named != AlarmDays.None;
                    days |= named;
                    break;
            }
        }

        return understood ? days : null;
    }

    [GeneratedRegex("[A-Za-z]+")]
    private static partial Regex Word();
}

/// <summary>Reads back what is set and how long is left.</summary>
public sealed class ListTimersTool(IAlarmStore alarms, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "list_timers";

    public string Description =>
        "List the user's timers, alarms and spoken reminders, with how long is left on each. Use this "
        + "for \"how long is left?\" and \"what alarms do I have?\".";

    public string JsonSchema => """{ "type": "object", "properties": {} }""";

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var all = await alarms.ListAsync(cancellationToken);

        return ToolResult.Success(all.Count == 0
            ? "No timers or alarms are set."
            : string.Join('\n', all.Select(a => "- " + TimerArgs.Describe(a, turn))));
    }
}

/// <summary>Removes a timer or alarm. Asks nothing first: it is easily set again.</summary>
public sealed class CancelTimerTool(IAlarmStore alarms, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "cancel_timer";

    public string Description =>
        "Cancel a timer, alarm or spoken reminder. A repeating alarm is removed altogether. To change one, "
        + "cancel it and set another.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "which": { "type": "string", "description": "Its name, length or time, e.g. pasta, 10 minute, 7 am. Omit if there is only one. \"all\" cancels every one, if they asked for that." }
          }
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var all = await alarms.ListAsync(cancellationToken);
        var which = ToolArgs.String(arguments, "which");

        if (all.Count == 0)
        {
            return ToolResult.Failure("No timers or alarms are set.");
        }

        var found = which switch
        {
            null => all,
            _ when string.Equals(which, "all", StringComparison.OrdinalIgnoreCase) => all,
            _ => RecordMatch.Find(all, which, a => AlertText.Name(a, turn.Zone), a => $"{a.Kind} {AlertText.Days(a.Days)}"),
        };

        if (found.Count == 0 || (found.Count > 1 && !string.Equals(which, "all", StringComparison.OrdinalIgnoreCase)))
        {
            return ToolResult.Failure(
                (found.Count == 0 ? "None of them match. " : "It is not clear which. ")
                + "Ask which one they mean: "
                + string.Join("; ", (found.Count == 0 ? all : found).Select(a => TimerArgs.Describe(a, turn))) + ".");
        }

        foreach (var alarm in found)
        {
            await alarms.DeleteAsync(alarm.Id, cancellationToken);
        }

        return ToolResult.Success("Cancelled: " + string.Join("; ", found.Select(a => AlertText.Name(a, turn.Zone))) + ".");
    }
}

/// <summary>Puts off whatever is going off now.</summary>
public sealed class SnoozeTimerTool(IAlarmStore alarms, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "snooze_timer";

    public string Description =>
        "Silence the timer or alarm that is going off now, and have it go off again shortly.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "minutes": { "type": "integer", "description": "Defaults to 10." }
          }
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var minutes = Math.Clamp(ToolArgs.Int(arguments, "minutes") ?? Snooze.DefaultMinutes, 1, 24 * 60);
        var due = (await alarms.ListAsync(cancellationToken)).Where(a => a.DueUtc <= turn.Now).ToList();

        if (due.Count == 0)
        {
            return ToolResult.Failure("Nothing is going off at the moment.");
        }

        foreach (var alarm in due)
        {
            await Snooze.Async(alarms, alarm, turn.Now.AddMinutes(minutes), cancellationToken);
        }

        return ToolResult.Success($"Snoozed for {minutes} minutes.");
    }
}

/// <summary>Turns off, or on again, everything ADA says without being asked.</summary>
public sealed class DoNotDisturbTool(ISettingsStore settings, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => AlertTools.DoNotDisturb;

    public string Description =>
        "Stop yourself speaking up unprompted, about coming events or with the morning briefing, for a while or "
        + "until told otherwise; or start again. Timers and alarms still sound.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "on": { "type": "boolean", "description": "True to stay quiet, false to speak up again." },
            "minutes": { "type": "integer", "description": "How long to stay quiet. Omit for until told otherwise." }
          },
          "required": ["on"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (ToolArgs.Bool(arguments, "on") is not { } on)
        {
            return ToolResult.Failure("Say whether to turn it on or off.");
        }

        var preferences = await AlertPreferences.LoadAsync(settings, cancellationToken);

        if (!on)
        {
            await (preferences with { Enabled = true, MutedUntilUtc = null }).SaveAsync(settings, cancellationToken);
            return ToolResult.Success("You may speak up again, outside quiet hours.");
        }

        if (ToolArgs.Int(arguments, "minutes") is { } minutes)
        {
            var until = turn.Now.AddMinutes(Math.Clamp(minutes, 1, 7 * 24 * 60));
            await (preferences with { MutedUntilUtc = until }).SaveAsync(settings, cancellationToken);
            return ToolResult.Success($"Staying quiet until {EventLookup.When(until, turn)}. Timers and alarms still sound.");
        }

        await (preferences with { Enabled = false }).SaveAsync(settings, cancellationToken);
        return ToolResult.Success("Staying quiet until told otherwise. Timers and alarms still sound.");
    }
}

internal static class TimerArgs
{
    public static string? Label(JsonElement arguments, string name) =>
        ToolArgs.String(arguments, name) is { } text
            ? text[..Math.Min(text.Length, AlarmDto.MaxLabelLength)]
            : null;

    public static string Describe(AlarmDto alarm, AssistantTurnContext turn)
    {
        var left = alarm.DueUtc - turn.Now;

        var when = left <= TimeSpan.Zero
            ? $"went off at {EventLookup.When(alarm.DueUtc, turn)} and is unanswered"
            : alarm.Kind == AlarmKind.Alarm
                ? $"next on {EventLookup.When(alarm.DueUtc, turn)}{(alarm.Repeats ? $", repeating {AlertText.Days(alarm.Days)}" : null)}"
                : $"{AlertText.Countdown(left)} left, ending at {EventLookup.When(alarm.DueUtc, turn)}";

        return $"{AlertText.Name(alarm, turn.Zone)}: {when}";
    }
}
