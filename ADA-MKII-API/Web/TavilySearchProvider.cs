using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.Options;

namespace ADA_MKII_API.Web;

/// <summary>https://docs.tavily.com/documentation/api-reference/endpoint/search</summary>
public sealed class TavilySearchProvider(IHttpClientFactory clients, IOptions<SearchOptions> options)
    : SearchProvider(clients, options)
{
    public override string Name => "Tavily";

    protected override HttpRequestMessage CreateRequest(WebSearchQuery query)
    {
        var body = new Dictionary<string, object>
        {
            ["query"] = query.Text,
            ["max_results"] = MaxResults,

            // The deeper kind costs twice as much.
            ["search_depth"] = "basic",
            ["include_published_date"] = true,
        };

        if (query.Freshness is not WebFreshness.Any)
        {
#pragma warning disable CA1308 // Lower case is what the service expects.
            body["time_range"] = query.Freshness.ToString().ToLowerInvariant();
#pragma warning restore CA1308
        }

        return new HttpRequestMessage(HttpMethod.Post, "https://api.tavily.com/search")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", Options.ApiKey) },
            Content = JsonContent.Create(body),
        };
    }

    protected override IEnumerable<WebSearchResult?> Read(JsonElement response) =>
        Items(response, "results").Select(r => ToResult(r, "content", "published_date"));

    /// <summary>432 and 433 are Tavily's own, for a plan or spending limit.</summary>
    protected override string? Explain(HttpStatusCode status) =>
        (int)status is 432 or 433 ? "Tavily's search allowance is used up for now." : null;
}
