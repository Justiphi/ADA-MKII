using System.Text.Json;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.Options;

namespace ADA_MKII_API.Web;

/// <summary>https://api-dashboard.search.brave.com/api-reference/web/search/get</summary>
public sealed class BraveSearchProvider(IHttpClientFactory clients, IOptions<SearchOptions> options)
    : SearchProvider(clients, options)
{
    public override string Name => "Brave";

    protected override HttpRequestMessage CreateRequest(WebSearchQuery query)
    {
        var freshness = query.Freshness switch
        {
            WebFreshness.Day => "&freshness=pd",
            WebFreshness.Week => "&freshness=pw",
            WebFreshness.Month => "&freshness=pm",
            WebFreshness.Year => "&freshness=py",
            _ => string.Empty,
        };

        var address = $"https://api.search.brave.com/res/v1/web/search?q={Uri.EscapeDataString(query.Text)}"
            + $"&count={MaxResults}&result_filter=web,news&text_decorations=false{freshness}";

        return new HttpRequestMessage(HttpMethod.Get, address)
        {
            Headers = { { "X-Subscription-Token", Options.ApiKey }, { "Accept", "application/json" } },
        };
    }

    /// <summary>News comes back separately, and only when the question is topical. Two of those, then the rest.</summary>
    protected override IEnumerable<WebSearchResult?> Read(JsonElement response) =>
        From(response, "news").Take(2).Concat(From(response, "web"));

    private static IEnumerable<WebSearchResult?> From(JsonElement response, string section) =>
        response.TryGetProperty(section, out var found)
            ? Items(found, "results").Select(r => ToResult(r, "description", "page_age"))
            : [];
}
