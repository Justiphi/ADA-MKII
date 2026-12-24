using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ADA_MKII_Core.Contracts;
using Microsoft.Extensions.Options;

namespace ADA_MKII_API.Web;

/// <summary>
/// Ollama's hosted search, which works with any model. It is a service on
/// ollama.com with its own key, not part of an Ollama running at home.
/// https://docs.ollama.com/capabilities/web-search
/// </summary>
public sealed class OllamaSearchProvider(IHttpClientFactory clients, IOptions<SearchOptions> options)
    : SearchProvider(clients, options)
{
    public override string Name => "Ollama";

    /// <summary>It has no way to ask for recent results, so freshness is ignored.</summary>
    protected override HttpRequestMessage CreateRequest(WebSearchQuery query) =>
        new(HttpMethod.Post, "https://ollama.com/api/web_search")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", Options.ApiKey) },
            Content = JsonContent.Create(new { query = query.Text, max_results = MaxResults }),
        };

    protected override IEnumerable<WebSearchResult?> Read(JsonElement response) =>
        Items(response, "results").Select(r => ToResult(r, "content", null));
}
