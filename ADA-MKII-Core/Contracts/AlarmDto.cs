namespace ADA_MKII_Core.Contracts;

/// <summary>How an alarm was asked for, which decides how ADA words it and how long she persists.</summary>
public enum AlarmKind
{
    /// <summary>Counts down: "ten minutes for the pasta".</summary>
    Timer = 0,

    /// <summary>A clock time: "wake me at seven".</summary>
    Alarm = 1,

    /// <summary>Something to be told after a while: "in twenty minutes, remind me to call Sam".</summary>
    Reminder = 2,
}

/// <summary>The days an alarm repeats on. None means it goes off once.</summary>
[Flags]
public enum AlarmDays
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Saturday = 32,
    Sunday = 64,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday,
    Weekends = Saturday | Sunday,
    All = Weekdays | Weekends,
}

/// <summary>
/// Something ADA will speak up about at a moment. Timers, alarms and spoken
/// reminders are one record, because they differ only in wording.
/// </summary>
/// <param name="Label">What it is for, such as "pasta", or null.</param>
/// <param name="DueUtc">When it next goes off, or went off if nobody has answered it yet.</param>
/// <param name="SetUtc">When it was set. A timer's length is the difference.</param>
/// <param name="TimeZoneId">Whose clock a repeating alarm keeps to. Null means UTC.</param>
public sealed record AlarmDto(
    Guid Id,
    AlarmKind Kind,
    string? Label,
    DateTimeOffset DueUtc,
    AlarmDays Days,
    string? TimeZoneId,
    DateTimeOffset SetUtc)
{
    public const int MaxLabelLength = 200;

    public bool Repeats => Days != AlarmDays.None;
}

public sealed record CreateAlarmRequest(
    AlarmKind Kind,
    string? Label,
    DateTimeOffset DueUtc,
    AlarmDays Days = AlarmDays.None,
    string? TimeZoneId = null);

/// <summary>
/// Answers one ring of an alarm. It names the ring, so that two devices answering
/// the same one cannot also skip tomorrow's.
/// </summary>
public sealed record DismissAlarmRequest(DateTimeOffset DueUtc);
