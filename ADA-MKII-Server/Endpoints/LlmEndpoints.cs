using ADA_MKII_Core;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Server.Endpoints;

/// <summary>
/// Which model providers this server offers. Names and suggested models only -
/// never an address or a key, nor whether a key exists.
/// </summary>
public static class LlmEndpoints
{
    public static IEndpointRouteBuilder MapLlmEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ApiRoutes.Llm.Providers, async (ILlmProviderCatalog catalog, CancellationToken ct) =>
                Results.Ok(await catalog.ListAsync(ct)))
            .RequireAuthorization()
            .WithTags("Llm");

        return app;
    }
}
