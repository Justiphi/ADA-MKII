using ADA_MKII_Core.Abstractions;
using Microsoft.Extensions.Options;

namespace ADA_MKII_API.Web;

/// <summary>Server-side <see cref="IWebSearchCatalog"/>: whichever services have been set up.</summary>
public sealed class ConfiguredWebSearchCatalog(IEnumerable<IWebSearchProvider> providers, IOptions<SearchOptions> options)
    : IWebSearchCatalog
{
    private readonly List<IWebSearchProvider> _available =
    [
        .. providers
            .Where(p => p.IsAvailable)
            .OrderByDescending(p => string.Equals(p.Name, options.Value.Default, StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
    ];

    public Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([.. _available.Select(p => p.Name)]);

    /// <summary>
    /// The named service, or the default for a blank name. Null if it is not set up:
    /// a different one is never substituted, because that would send the user's
    /// question to a company they did not choose.
    /// </summary>
    public IWebSearchProvider? Find(string? name) => string.IsNullOrWhiteSpace(name)
        ? _available.FirstOrDefault()
        : _available.Find(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
}
