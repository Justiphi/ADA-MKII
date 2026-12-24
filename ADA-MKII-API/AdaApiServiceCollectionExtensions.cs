using ADA_MKII_API.Llm;
using ADA_MKII_API.Tools;
using ADA_MKII_API.Weather;
using ADA_MKII_API.Web;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Pipeline;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ADA_MKII_API;

/// <summary>Outbound provider composition root. Composed only by ADA-MKII-Server.</summary>
public static class AdaApiServiceCollectionExtensions
{
    /// <summary>
    /// Registers the outbound integrations.
    ///
    /// Both backends are registered and the choice is made per turn by
    /// <see cref="RoutingLlmProvider"/>, rather than fixed here at startup. That
    /// is what lets a user point a keyless server at their own OpenAI-compatible
    /// endpoint and have it take effect immediately.
    /// </summary>
    public static IServiceCollection AddAdaProviders(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<OpenAiOptions>(configuration.GetSection(OpenAiOptions.SectionName));

        // Checked at startup, so a mistyped address is reported when the server
        // starts rather than as a failed chat later.
        services.AddOptions<LlmCatalogOptions>()
            .Bind(configuration.GetSection(LlmCatalogOptions.SectionName))
            .Validate(
                o => o.Providers.Values.All(p => !p.IsOffered || p.Endpoint is not null),
                "Every provider switched on under Ada:Llm:Providers needs a BaseUrl that is a full http or https address.")
            .ValidateOnStart();

        services.AddSingleton<ILlmProviderCatalog, ConfiguredLlmProviderCatalog>();

        services.AddSingleton<OpenAiLlmProvider>();
        services.AddSingleton<EchoLlmProvider>();
        services.AddSingleton<ILlmProvider, RoutingLlmProvider>();

        services.Configure<WeatherOptions>(configuration.GetSection(WeatherOptions.SectionName));

        // A typed client with resilience, per the standing rule for outbound
        // calls. Open-Meteo needs no credential, so there is nothing to withhold
        // here the way OpenAiLlmProvider must withhold its key.
        services.AddHttpClient<IWeatherProvider, OpenMeteoWeatherProvider>()
            .AddStandardResilienceHandler();

        // The weather tool belongs here, unlike the note and calendar tools in
        // Core: it is backed by an outbound integration, which is what this
        // project is for.
        services.AddScoped<IAssistantTool, WeatherTool>();

        services.Configure<SearchOptions>(configuration.GetSection(SearchOptions.SectionName));

        services.AddSingleton<IWebSearchProvider, TavilySearchProvider>();
        services.AddSingleton<IWebSearchProvider, BraveSearchProvider>();
        services.AddSingleton<IWebSearchProvider, OllamaSearchProvider>();
        services.AddSingleton<IWebSearchProvider, SearxngSearchProvider>();
        services.AddSingleton<ConfiguredWebSearchCatalog>();
        services.AddSingleton<IWebSearchCatalog>(p => p.GetRequiredService<ConfiguredWebSearchCatalog>());

        // What the user looks up is as private as what they say, and the built-in
        // request logging writes addresses out.
        services.AddHttpClient(SearchProvider.HttpClientName, client => client.MaxResponseContentBufferSize = 4 * 1024 * 1024)
            .RemoveAllLoggers()
            .AddStandardResilienceHandler(options =>
            {
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(7);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(15);
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30);
                options.Retry.MaxRetryAttempts = 1;
            });

        // No retries: a page that fails is one page, and the time is better spent
        // on another.
        services.AddHttpClient<IWebPageReader, HttpWebPageReader>()
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(PublicInternet.CreateHandler);

        services.AddScoped<IAssistantTool, WebSearchTool>();
        services.AddScoped<IAssistantTool, ReadWebPageTool>();

        return services;
    }
}
