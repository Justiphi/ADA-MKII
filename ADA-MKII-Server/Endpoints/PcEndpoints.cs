using System.Text.Json;
using System.Threading.Channels;
using ADA_MKII_Core;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pc;
using ADA_MKII_Server.Logging;
using Microsoft.AspNetCore.Http.Features;

namespace ADA_MKII_Server.Endpoints;

/// <summary>
/// PC control. Two callers share this group: the ADA app, which reads the status
/// and answers approvals, and the companion on the PC, which holds a stream open
/// and reports back. Neither can issue a command - only ADA's own tools can.
/// </summary>
public static class PcEndpoints
{
    private const int MaxApps = 200;
    private const int MaxNameLength = 100;
    private const int MaxResultLength = 4000;

    public static IEndpointRouteBuilder MapPcEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var group = app.MapGroup(ApiRoutes.Pc.Base)
            .RequireAuthorization()
            .WithTags("Pc");

        group.MapGet("/status", async (IPcControl pc, CancellationToken ct) =>
            Results.Ok(await pc.GetStatusAsync(ct)));

        group.MapGet("/approvals", async (IPcControl pc, CancellationToken ct) =>
            Results.Ok(await pc.ListApprovalsAsync(ct)));

        // Not cancelled when the caller hangs up: the user said yes, and a phone
        // losing signal a moment later does not change that.
        group.MapPost("/approvals/{id:guid}", async (Guid id, PcDecisionRequest request, IPcControl pc) =>
            Results.Ok(await pc.DecideAsync(id, request.Approve, CancellationToken.None)));

        group.MapPost("/connect", ConnectAsync);

        group.MapPost("/commands/{id:guid}/claim", (Guid id, PcHub hub, IAccountContext account) =>
            hub.Find(account.AccountId)?.Claim(id) == true ? Results.NoContent() : Results.NotFound());

        group.MapPost("/commands/{id:guid}/result", (Guid id, PcResult result, PcHub hub, IAccountContext account) =>
        {
            // This text goes to the model, which is billed for reading it.
            var message = result.Message ?? string.Empty;
            var trimmed = result with { Message = message.Length <= MaxResultLength ? message : message[..MaxResultLength] };

            return hub.Find(account.AccountId)?.Complete(id, trimmed) == true ? Results.NoContent() : Results.NotFound();
        });

        return app;
    }

    private static async Task<IResult> ConnectAsync(
        PcHello hello,
        PcHub hub,
        IAccountContext account,
        HttpContext http,
        IHostApplicationLifetime lifetime,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (hello.MachineId == Guid.Empty
            || string.IsNullOrWhiteSpace(hello.MachineName)
            || hello.MachineName.Length > MaxNameLength
            || hello.Permissions is null
            || hello.Permissions.Count > PcActions.All.Count
            || hello.Apps is null
            || hello.Apps.Count > MaxApps
            || hello.Apps.Any(a => string.IsNullOrWhiteSpace(a) || a.Length > MaxNameLength))
        {
            return Results.Problem(title: "That is not a valid PC description.", statusCode: StatusCodes.Status400BadRequest);
        }

        var accountId = account.AccountId;

        if (hub.Connect(accountId, hello) is not { } connection)
        {
            return Results.Problem(
                title: "Another PC is already connected to this account.",
                statusCode: StatusCodes.Status409Conflict);
        }

        var logger = loggerFactory.CreateLogger("Ada.Pc");
        ServerLog.PcConnected(logger, hello.MachineName);

        // Otherwise a stream that never ends would hold up every server shutdown.
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.ApplicationStopping);

        try
        {
            var response = http.Response;
            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            response.Headers.Append("X-Accel-Buffering", "no");
            http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

            await StreamAsync(response, connection.Commands, ending.Token);
        }
        catch (OperationCanceledException)
        {
            // The companion went away, or the server is stopping.
        }
        finally
        {
            hub.Disconnect(accountId, connection);
            ServerLog.PcDisconnected(logger, hello.MachineName);
        }

        return Results.Empty;
    }

    private static async Task StreamAsync(HttpResponse response, ChannelReader<PcCommand> commands, CancellationToken cancellationToken)
    {
        var heartbeat = TimeSpan.FromSeconds(ApiRoutes.Pc.HeartbeatSeconds);

        while (true)
        {
            // An SSE comment. Also what makes a vanished PC noticeable: writing to
            // a dead connection fails, and waiting on it never does.
            await response.WriteAsync(": ok\n\n", cancellationToken);
            await response.Body.FlushAsync(cancellationToken);

            using var pause = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            pause.CancelAfter(heartbeat);

            try
            {
                if (!await commands.WaitToReadAsync(pause.Token))
                {
                    return;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                continue;
            }

            while (commands.TryRead(out var command))
            {
                await response.WriteAsync($"data: {JsonSerializer.Serialize(command, JsonSerializerOptions.Web)}\n\n", cancellationToken);
            }
        }
    }
}
