using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>A search service ADA can ask. Server-side only.</summary>
public interface IWebSearchProvider
{
    /// <summary>What the user picks in Settings, and what <see cref="SettingKeys.WebProvider"/> stores.</summary>
    string Name { get; }

    /// <summary>Whether the operator has set it up.</summary>
    bool IsAvailable { get; }

    /// <exception cref="WebUnavailableException">It could not be searched, for a reason worth telling the user.</exception>
    Task<IReadOnlyList<WebSearchResult>> SearchAsync(WebSearchQuery query, CancellationToken cancellationToken);
}
