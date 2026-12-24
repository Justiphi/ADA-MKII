using ADA_MKII_Core.Calendar;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Alerts;

/// <summary>When alarms go off.</summary>
public static class AlarmSchedule
{
    /// <summary>
    /// How long after its time an alarm is still worth making a noise about. Later
    /// than this it is something missed, to be shown and not sounded.
    /// </summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The first time after <paramref name="after"/> that a repeating alarm is due.
    /// Steps in wall-clock time, so that seven o'clock stays seven o'clock when
    /// daylight saving changes.
    /// </summary>
    public static DateTimeOffset Next(DateTimeOffset due, AlarmDays days, string? timeZoneId, DateTimeOffset after)
    {
        if (days == AlarmDays.None)
        {
            return due;
        }

        var zone = RecurrenceExpander.ResolveZone(timeZoneId);
        var time = TimeZoneInfo.ConvertTime(due, zone).TimeOfDay;

        for (var date = TimeZoneInfo.ConvertTime(after, zone).Date; ; date = date.AddDays(1))
        {
            var wall = date + time;
            var instant = new DateTimeOffset(wall, zone.GetUtcOffset(wall)).ToUniversalTime();

            if (instant > after && days.HasFlag(DayOf(date)))
            {
                return instant;
            }
        }
    }

    /// <summary>Every time an alarm will go off between two instants.</summary>
    public static IEnumerable<DateTimeOffset> Between(AlarmDto alarm, DateTimeOffset after, DateTimeOffset until)
    {
        ArgumentNullException.ThrowIfNull(alarm);

        for (var due = alarm.DueUtc; due <= until; due = Next(due, alarm.Days, alarm.TimeZoneId, due))
        {
            if (due > after)
            {
                yield return due;
            }

            if (!alarm.Repeats)
            {
                yield break;
            }
        }
    }

    public static AlarmDays DayOf(DateTime date) =>
        date.DayOfWeek == DayOfWeek.Sunday ? AlarmDays.Sunday : (AlarmDays)(1 << ((int)date.DayOfWeek - 1));
}
