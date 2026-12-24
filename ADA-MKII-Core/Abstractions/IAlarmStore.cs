using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>Timers, alarms and spoken reminders. Account-scoped like every other store.</summary>
public interface IAlarmStore
{
    Task<AlarmDto> CreateAsync(CreateAlarmRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Everything set, soonest first, including one-off alarms that went off in the
    /// last day unanswered. A repeating alarm nobody answered has moved on to its
    /// next day.
    /// </summary>
    Task<IReadOnlyList<AlarmDto>> ListAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Ends one ring: a one-off alarm is removed, a repeating one moves to its next
    /// day. False, changing nothing, if that ring has already been dealt with.
    /// </summary>
    Task<bool> DismissAsync(Guid id, DateTimeOffset dueUtc, CancellationToken cancellationToken);

    /// <summary>Removes it altogether, however often it repeats.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
