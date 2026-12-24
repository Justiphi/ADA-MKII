using System.Text.Json;
using ADA_MKII_Core;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Workshop;
using Microsoft.AspNetCore.Http.Features;

namespace ADA_MKII_Server.Endpoints;

/// <summary>
/// 3D designs, and a feed of changes to them. Writes go through
/// <see cref="DesignWorkshop"/> rather than the store, so that every open
/// workshop hears of them.
/// </summary>
public static class DesignEndpoints
{
    /// <summary>More than the page or a sensible script ever sends at once.</summary>
    private const int MaxItems = 200;

    public static IEndpointRouteBuilder MapDesignEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup(ApiRoutes.Designs.Base)
            .RequireAuthorization()
            .WithTags("Designs");

        group.MapGet("/", async (IDesignStore store, CancellationToken ct, int limit = 100) =>
            Results.Ok(await store.ListAsync(limit, ct)));

        group.MapGet("/{id:guid}", async (Guid id, IDesignStore store, CancellationToken ct) =>
            await store.GetAsync(id, ct) is { } design ? Results.Ok(design) : Results.NotFound());

        group.MapPost("/", async (CreateDesignRequest request, DesignWorkshop workshop, CancellationToken ct) =>
        {
            var created = await workshop.StartAsync(request.Title, follow: false, ct);
            return Results.Created(ApiRoutes.Designs.ById(created.Id), created);
        });

        group.MapPost("/{id:guid}/changes", async (Guid id, DesignChange change, DesignWorkshop workshop, CancellationToken ct) =>
        {
            if (change.Add?.Count > MaxItems || change.Change?.Count > MaxItems || change.Remove?.Count > MaxItems)
            {
                return Results.Problem(title: "That is too much to change at once.", statusCode: StatusCodes.Status400BadRequest);
            }

            return await workshop.ChangeAsync(id, change, follow: false, ct) is { } result ? Results.Ok(result) : Results.NotFound();
        });

        group.MapPost("/{id:guid}/undo", async (Guid id, DesignWorkshop workshop, CancellationToken ct) =>
            await workshop.UndoAsync(id, follow: false, ct) is { } design ? Results.Ok(design) : Results.NotFound());

        group.MapDelete("/{id:guid}", async (Guid id, DesignWorkshop workshop, CancellationToken ct) =>
            await workshop.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        group.MapPut("/selection", (DesignSelection selection, DesignHub hub, IAccountContext account) =>
        {
            hub.Select(account.AccountId, selection);
            return Results.NoContent();
        });

        group.MapGet("/feed", FeedAsync);

        return app;
    }

    private static async Task FeedAsync(
        DesignHub hub,
        IAccountContext account,
        HttpContext http,
        IHostApplicationLifetime lifetime,
        CancellationToken cancellationToken,
        Guid? open = null)
    {
        var response = http.Response;
        response.Headers.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        response.Headers.Append("X-Accel-Buffering", "no");
        http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        // Otherwise a stream that never ends would hold up every server shutdown.
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.ApplicationStopping);
        var watcher = hub.Watch(account.AccountId, open);

        try
        {
            while (true)
            {
                // An SSE comment, sent at once and then as a heartbeat. Writing is
                // also the only way to notice that the other end has gone.
                await response.WriteAsync(": ok\n\n", ending.Token);
                await response.Body.FlushAsync(ending.Token);

                using var pause = CancellationTokenSource.CreateLinkedTokenSource(ending.Token);
                pause.CancelAfter(TimeSpan.FromSeconds(ApiRoutes.Designs.HeartbeatSeconds));

                try
                {
                    await watcher.Events.WaitToReadAsync(pause.Token);
                }
                catch (OperationCanceledException) when (!ending.IsCancellationRequested)
                {
                    continue;
                }

                while (watcher.Events.TryRead(out var change))
                {
                    await response.WriteAsync($"data: {JsonSerializer.Serialize(change, JsonSerializerOptions.Web)}\n\n", ending.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The workshop was closed, or the server is stopping.
        }
        finally
        {
            hub.Leave(watcher);
        }
    }
}
