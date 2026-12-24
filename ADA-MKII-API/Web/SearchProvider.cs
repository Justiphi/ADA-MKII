using System.Globalization;
using System.Net;
using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.Options;
using Polly;

namespace ADA_MKII_API.Web;

/// <summary>What the search services have in common: sending, failing and tidying up.</summary>
public abstract class SearchProvider(IHttpClientFactory clients, IOptions<SearchOptions> options) : IWebSearchProvider
{
    public const string HttpClientName = "ada-search";

    /// <summary>Few and short, because a local model may have room for only a few thousand tokens in all.</summary>
    protected const int MaxResults = 5;

    private const int MaxTitle = 150;
    private const int MaxSnippet = 600;

    public abstract string Name { get; }

    public virtual bool IsAvailable => !string.IsNullOrWhiteSpace(Options.ApiKey);

    protected SearchProviderOptions Options =>
        options.Value.Providers.TryGetValue(Name, out var found) ? found : new SearchProviderOptions();

    protected abstract HttpRequestMessage CreateRequest(WebSearchQuery query);

    protected abstract IEnumerable<WebSearchResult?> Read(JsonElement response);

    /// <summary>What a refusal means, where this service has its own way of saying it.</summary>
    protected virtual string? Explain(HttpStatusCode status) => null;

    public async Task<IReadOnlyList<WebSearchResult>> SearchAsync(WebSearchQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var request = CreateRequest(query);
            using var response = await client.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new WebUnavailableException(Explain(response.StatusCode) ?? response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                        $"{Name} did not accept this server's key.",
                    HttpStatusCode.TooManyRequests or HttpStatusCode.PaymentRequired =>
                        $"{Name}'s search allowance is used up for now.",
                    _ => $"{Name} could not search just now.",
                });
            }

            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);

            return [.. Read(json.RootElement).OfType<WebSearchResult>().DistinctBy(r => r.Url).Take(MaxResults)];
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or ExecutionRejectedException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new WebUnavailableException($"{Name} could not be reached.", ex);
        }
    }

    /// <summary>One result, or null if it is not a web page anybody could open.</summary>
    protected static WebSearchResult? ToResult(JsonElement item, string snippetName, string? dateName)
    {
        if (!Uri.TryCreate(Text(item, "url"), UriKind.Absolute, out var url)
            || url.Scheme is not ("http" or "https")
            || url.UserInfo.Length > 0)
        {
            return null;
        }

        var published = dateName is not null
            && DateTimeOffset.TryParse(Text(item, dateName), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
                ? date
                : (DateTimeOffset?)null;

        var title = Clean(Text(item, "title"), MaxTitle);

        return new WebSearchResult(title.Length > 0 ? title : url.Host, url, Clean(Text(item, snippetName), MaxSnippet), published);
    }

    protected static IEnumerable<JsonElement> Items(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object
        && parent.TryGetProperty(name, out var list)
        && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray()
            : [];

    private static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object
        && item.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>On one line, so that a result cannot be laid out to look like several.</summary>
    private static string Clean(string? text, int limit)
    {
        var line = string.Join(' ', WebUtility.HtmlDecode(text ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        return line.Length <= limit ? line : string.Concat(line.AsSpan(0, limit), "\u2026");
    }
}
