using ADA_MKII_Core;
using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Server.Endpoints;

/// <summary>The user's day, summed up. Free to call: no model is involved.</summary>
public static class BriefingEndpoints
{
    public static IEndpointRouteBuilder MapBriefingEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ApiRoutes.Briefing.Base, async (
                IBriefingProvider briefing,
                CancellationToken ct,
                string? timeZone = null) =>
                Results.Ok(await briefing.GetAsync(timeZone, ct)))
            .RequireAuthorization()
            .WithTags("Briefing");

        return app;
    }
}
