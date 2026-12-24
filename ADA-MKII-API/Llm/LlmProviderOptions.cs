namespace ADA_MKII_API.Llm;

/// <summary>
/// The named providers a user can choose between, bound from "Ada:Llm".
///
/// Keyed by name rather than held as a list so that configuration sources merge
/// cleanly: appsettings.json carries the address, and user-secrets or an
/// environment variable adds only the key - Ada:Llm:Providers:Groq:ApiKey -
/// without having to know the entry's position.
/// </summary>
public sealed class LlmCatalogOptions
{
    public const string SectionName = "Ada:Llm";

    public Dictionary<string, LlmProviderOptions> Providers { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>One OpenAI-compatible backend.</summary>
public sealed class LlmProviderOptions
{
    public string? BaseUrl { get; set; }

    /// <summary>From user-secrets or the environment only. Sent to <see cref="BaseUrl"/> and nowhere else.</summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Whether to offer this provider. Unset means "when it has a key", so adding
    /// a key is all it takes to switch a hosted provider on. A local backend has
    /// no key to signal with, so it is switched on by setting this to true.
    /// </summary>
    public bool? Enabled { get; set; }

    public string? DefaultModel { get; set; }

    /// <summary>Models suggested on the settings page. Any other name still works.</summary>
    public IList<string> Models { get; } = [];

    /// <summary>
    /// Whether to send a temperature. Some reasoning models reject a request
    /// that carries one, which would break chat outright.
    /// </summary>
    public bool SendTemperature { get; set; } = true;

    public bool IsOffered => Enabled ?? !string.IsNullOrWhiteSpace(ApiKey);

    /// <summary>The address if it is one this server can call, otherwise null.</summary>
    public Uri? Endpoint =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri : null;
}
