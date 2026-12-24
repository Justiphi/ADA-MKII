namespace ADA_MKII_API.Web;

/// <summary>
/// The search services a user can choose between, bound from "Ada:Search".
/// Entries are matched to an <see cref="SearchProvider"/> by name.
/// </summary>
public sealed class SearchOptions
{
    public const string SectionName = "Ada:Search";

    /// <summary>Used when the user has not chosen. Blank means the first one set up, by name.</summary>
    public string? Default { get; set; }

    public Dictionary<string, SearchProviderOptions> Providers { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class SearchProviderOptions
{
    /// <summary>From user-secrets or the environment only.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Only for a service the operator runs, such as SearXNG.</summary>
    public string? BaseUrl { get; set; }
}
