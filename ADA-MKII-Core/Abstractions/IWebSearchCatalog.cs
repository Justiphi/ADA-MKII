namespace ADA_MKII_Core.Abstractions;

/// <summary>The search services set up on this server. Names only, the default first.</summary>
public interface IWebSearchCatalog
{
    Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken);
}
