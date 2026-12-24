using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.Options;

namespace ADA_MKII_API.Llm;

/// <summary>Server-side <see cref="ILlmProviderCatalog"/>, read from configuration.</summary>
public sealed class ConfiguredLlmProviderCatalog(IOptions<LlmCatalogOptions> options) : ILlmProviderCatalog
{
    private readonly IReadOnlyList<LlmProviderDto> _providers =
    [
        .. options.Value.Providers
            .Where(p => p.Value.IsOffered)
            .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => new LlmProviderDto(
                p.Key,
                string.IsNullOrWhiteSpace(p.Value.DefaultModel) ? null : p.Value.DefaultModel,
                [.. p.Value.Models])),
    ];

    public Task<IReadOnlyList<LlmProviderDto>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_providers);
}
