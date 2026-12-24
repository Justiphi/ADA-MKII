using ADA_MKII_Core;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Server.Endpoints;

/// <summary>Timers, alarms and spoken reminders. Clients watch the clock; this only remembers.</summary>
public static class AlarmEndpoints
{
    public static IEndpointRouteBuilder MapAlarmEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup(ApiRoutes.Alarms.Base)
            .RequireAuthorization()
            .WithTags("Alarms");

        group.MapGet("/", async (IAlarmStore store, CancellationToken ct) => Results.Ok(await store.ListAsync(ct)));

        group.MapPost("/", async (CreateAlarmRequest request, IAlarmStore store, CancellationToken ct) =>
        {
            if (request is null
                || !Enum.IsDefined(request.Kind)
                || request.DueUtc == default
                || request.Label?.Length > AlarmDto.MaxLabelLength
                || request.TimeZoneId?.Length > 100)
            {
                return Results.Problem(title: "That alarm is not valid.", statusCode: StatusCodes.Status400BadRequest);
            }

            var created = await store.CreateAsync(request, ct);
            return Results.Created(ApiRoutes.Alarms.ById(created.Id), created);
        });

        group.MapPost("/{id:guid}/dismiss", async (Guid id, DismissAlarmRequest request, IAlarmStore store, CancellationToken ct) =>
            await store.DismissAsync(id, request.DueUtc, ct) ? Results.NoContent() : Results.NotFound());

        group.MapDelete("/{id:guid}", async (Guid id, IAlarmStore store, CancellationToken ct) =>
            await store.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        return app;
    }
}
