using ADA_MKII_Core;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Server.Endpoints;

/// <summary>
/// Which search services this server offers, by name. There is deliberately no
/// endpoint that searches or fetches: only a chat turn may do that.
/// </summary>
public static class WebEndpoints
{
    public static IEndpointRouteBuilder MapWebEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ApiRoutes.Web.SearchProviders, async (IWebSearchCatalog catalog, CancellationToken ct) =>
                Results.Ok(await catalog.ListAsync(ct)))
            .RequireAuthorization()
            .WithTags("Web");

        return app;
    }
}
