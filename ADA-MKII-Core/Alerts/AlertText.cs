using System.Globalization;
using ADA_MKII_Core.Briefing;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Alerts;

/// <summary>What ADA says when she speaks up. Written to be heard, like the briefing.</summary>
public static class AlertText
{
    /// <summary>Beyond this, a clock time says more than a number of minutes.</summary>
    private static readonly TimeSpan CountedInMinutes = TimeSpan.FromMinutes(90);

    /// <summary>What it is, as a name: "The pasta timer", "The 7 am alarm".</summary>
    public static string Name(AlarmDto alarm, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(alarm);

        return alarm.Kind switch
        {
            AlarmKind.Reminder => $"Reminder: {alarm.Label}",
            AlarmKind.Alarm => $"{BriefingComposer.Clock(Local(alarm.DueUtc, zone))} alarm{(alarm.Label is null ? null : $", {alarm.Label}")}",
            _ => alarm.Label is null ? $"{Length(alarm.DueUtc - alarm.SetUtc)} timer" : $"{Capital(alarm.Label)} timer",
        };
    }

    /// <summary>What to say when it goes off.</summary>
    public static string Due(AlarmDto alarm, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(alarm);

        return alarm.Kind switch
        {
            AlarmKind.Reminder => $"A reminder: {Sentence(alarm.Label ?? "you asked me to speak up now")}",
            AlarmKind.Alarm => $"This is your {BriefingComposer.Clock(Local(alarm.DueUtc, zone))} alarm.{(alarm.Label is null ? null : $" {Sentence(Capital(alarm.Label))}")}",
            _ => $"Your {(alarm.Label ?? Length(alarm.DueUtc - alarm.SetUtc))} timer is done.",
        };
    }

    public static string Upcoming(EventOccurrenceDto occurrence, DateTimeOffset localNow, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(occurrence);

        var start = Local(occurrence.StartsUtc, zone);
        var place = string.IsNullOrWhiteSpace(occurrence.Location) ? null : $", {occurrence.Location.Trim()}";
        var days = (start.Date - localNow.Date).Days;

        var day = days switch
        {
            0 => "today",
            1 => "tomorrow",
            _ => start.ToString("'on' dddd", CultureInfo.InvariantCulture),
        };

        if (occurrence.IsAllDay)
        {
            return $"{occurrence.Title} is {day}{place}.";
        }

        var wait = start - localNow;

        if (wait <= CountedInMinutes)
        {
            var minutes = (int)Math.Round(wait.TotalMinutes);
            return $"{occurrence.Title} starts {(minutes < 1 ? "now" : $"in {BriefingComposer.Count(minutes, "minute")}")}{place}.";
        }

        return $"{occurrence.Title} is at {BriefingComposer.Clock(start)}{(days == 0 ? null : $" {day}")}{place}.";
    }

    /// <summary>"10 minute", "1 hour 30 minute": how a timer is described by its length.</summary>
    public static string Length(TimeSpan length)
    {
        var seconds = (int)Math.Round(length.TotalSeconds);

        (int Value, string Unit)[] parts =
            [(seconds / 3600, "hour"), (seconds / 60 % 60, "minute"), (seconds % 60, "second")];

        return string.Join(' ', parts.Where(p => p.Value > 0)
            .Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Value} {p.Unit}")));
    }

    /// <summary>"4:59", or "1:04:59" from an hour up.</summary>
    public static string Countdown(TimeSpan left)
    {
        // Rounded up, so that a timer shows 0:01 until the moment it goes off.
        var whole = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(left.TotalSeconds)));

        return whole.ToString(whole.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    }

    public static string Days(AlarmDays days) => days switch
    {
        AlarmDays.All => "every day",
        AlarmDays.Weekdays => "weekdays",
        AlarmDays.Weekends => "weekends",
        _ => string.Join(", ", Enum.GetValues<AlarmDays>()
            .Where(d => int.IsPow2((int)d) && days.HasFlag(d))
            .Select(d => d.ToString())),
    };

    private static DateTimeOffset Local(DateTimeOffset instant, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(instant, zone);

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private static string Sentence(string text) => ".!?".Contains(text[^1], StringComparison.Ordinal) ? text : text + ".";
}
