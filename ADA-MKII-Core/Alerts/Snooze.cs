using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Alerts;

public static class Snooze
{
    public const int DefaultMinutes = 10;

    /// <summary>
    /// Ends this ring and sets a one-off for later, so that snoozing a repeating
    /// alarm leaves its other days alone. In that order of risk: should the second
    /// step fail it rings twice, which beats not at all.
    /// </summary>
    public static async Task Async(
        IAlarmStore alarms,
        AlarmDto alarm,
        DateTimeOffset until,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alarms);
        ArgumentNullException.ThrowIfNull(alarm);

        // A snoozed "10 minute timer" is measured afresh, so without a name it would
        // come back described by the length of the snooze.
        var label = alarm.Label ?? (alarm.Kind == AlarmKind.Timer ? AlertText.Length(alarm.DueUtc - alarm.SetUtc) : null);

        await alarms.CreateAsync(
            new CreateAlarmRequest(alarm.Kind, label, until, AlarmDays.None, alarm.TimeZoneId),
            cancellationToken);

        await alarms.DismissAsync(alarm.Id, alarm.DueUtc, cancellationToken);
    }
}
