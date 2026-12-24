namespace ADA_MKII_Data.Entities;

/// <summary>
/// A 3D design, owned by an account. Parts are stored as JSON because they are
/// only ever read and written together, and a new shape should not need a
/// migration.
/// </summary>
public sealed class DesignEntity
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public AccountEntity? Account { get; set; }

    public string Title { get; set; } = string.Empty;

    public string PartsJson { get; set; } = "[]";

    /// <summary>Kept apart so that listing designs does not load them.</summary>
    public int PartCount { get; set; }

    /// <summary>Earlier states, newest last. Null when there is nothing to undo.</summary>
    public string? UndoJson { get; set; }

    /// <summary>Goes up with every change, and stops two at once from losing one.</summary>
    public int Version { get; set; }

    public DateTimeOffset CreatedUtc { get; set; }

    public DateTimeOffset UpdatedUtc { get; set; }
}
