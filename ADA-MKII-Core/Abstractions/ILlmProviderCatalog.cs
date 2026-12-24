using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>The model providers a user may choose between on this server.</summary>
public interface ILlmProviderCatalog
{
    Task<IReadOnlyList<LlmProviderDto>> ListAsync(CancellationToken cancellationToken);
}
