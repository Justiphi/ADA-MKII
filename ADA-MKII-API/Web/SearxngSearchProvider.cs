using System.Net;
using System.Text.Json;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.Options;

namespace ADA_MKII_API.Web;

/// <summary>
/// A SearXNG the operator runs, which needs no key or account. Its address comes
/// from configuration alone, so unlike a web page it may be on this machine.
/// https://docs.searxng.org/dev/search_api.html
/// </summary>
public sealed class SearxngSearchProvider(IHttpClientFactory clients, IOptions<SearchOptions> options)
    : SearchProvider(clients, options)
{
    public override string Name => "SearXNG";

    public override bool IsAvailable => Address is not null;

    private Uri? Address =>
        Uri.TryCreate(Options.BaseUrl?.TrimEnd('/') + "/search", UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri
            : null;

    protected override HttpRequestMessage CreateRequest(WebSearchQuery query)
    {
        // It has no "week", so ask for the month, whose results carry dates.
        var range = query.Freshness switch
        {
            WebFreshness.Day => "&time_range=day",
            WebFreshness.Week or WebFreshness.Month => "&time_range=month",
            WebFreshness.Year => "&time_range=year",
            _ => string.Empty,
        };

        return new HttpRequestMessage(HttpMethod.Get, $"{Address}?q={Uri.EscapeDataString(query.Text)}&format=json{range}");
    }

    protected override IEnumerable<WebSearchResult?> Read(JsonElement response) =>
        Items(response, "results").Select(r => ToResult(r, "content", "publishedDate"));

    protected override string? Explain(HttpStatusCode status) => status == HttpStatusCode.Forbidden
        ? "SearXNG refused. JSON has to be added to the search formats in its settings.yml."
        : null;
}
