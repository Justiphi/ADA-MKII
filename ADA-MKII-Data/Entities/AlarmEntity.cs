using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Data.Entities;

/// <summary>A timer, alarm or spoken reminder.</summary>
public sealed class AlarmEntity
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public AccountEntity? Account { get; set; }

    public AlarmKind Kind { get; set; }

    public string? Label { get; set; }

    /// <summary>
    /// The ring nobody has answered yet. For a repeating alarm left unanswered this
    /// falls behind; the next one is worked out on read.
    /// </summary>
    public DateTimeOffset DueUtc { get; set; }

    public AlarmDays Days { get; set; }

    /// <summary>The zone a repeating alarm keeps to. See <see cref="CalendarEventEntity.TimeZoneId"/>.</summary>
    public string? TimeZoneId { get; set; }

    public DateTimeOffset CreatedUtc { get; set; }
}
