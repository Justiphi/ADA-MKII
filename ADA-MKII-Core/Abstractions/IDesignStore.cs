using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// 3D designs. As with <see cref="INoteStore"/>, no method takes an account id:
/// the server-side implementation scopes by <see cref="IAccountContext"/>.
/// </summary>
public interface IDesignStore
{
    Task<DesignDto> CreateAsync(string? title, CancellationToken cancellationToken);

    Task<DesignDto?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Most recently changed first.</summary>
    Task<IReadOnlyList<DesignSummaryDto>> ListAsync(int limit, CancellationToken cancellationToken);

    /// <summary>Applies what it can and reports the rest. Null when there is no such design.</summary>
    Task<DesignChangeResult?> ChangeAsync(Guid id, DesignChange change, CancellationToken cancellationToken);

    /// <summary>Takes back the last step. Null when there is no such design; unchanged when there is nothing to undo.</summary>
    Task<DesignDto?> UndoAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
