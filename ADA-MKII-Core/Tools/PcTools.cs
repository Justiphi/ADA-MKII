using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pc;

namespace ADA_MKII_Core.Tools;

/// <summary>
/// Shared by the tools that act on the user's PC. They are thin: permission,
/// approval and delivery all belong to <see cref="PcControlService"/>.
/// </summary>
public abstract class PcTool(PcControlService pc) : IAssistantTool
{
    /// <summary>Every PC tool's name starts with this, so they can be withheld as a group.</summary>
    public const string NamePrefix = "pc_";

    protected PcControlService Pc { get; } = pc;

    public abstract string Name { get; }

    public abstract string Description { get; }

    public abstract string JsonSchema { get; }

    public abstract Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken);

    protected async Task<ToolResult> RequestAsync(string action, string? argument, CancellationToken cancellationToken)
    {
        var result = await Pc.RequestAsync(action, argument, cancellationToken);
        return result.Picture is { } picture
            ? ToolResult.Seen(result.Message, picture)
            : new ToolResult(result.Ok, result.Message);
    }
}

public sealed class PcOpenAppTool(PcControlService pc) : PcTool(pc)
{
    public override string Name => "pc_open_app";

    /// <summary>Lists the allowed apps, which saves the model a wasted call guessing at names.</summary>
    public override string Description =>
        "Open an app on the user's PC. Only apps the user has allowed can be opened. "
        + (Pc.AllowedApps.Count == 0
            ? "None are available right now."
            : $"Allowed: {string.Join(", ", Pc.AllowedApps)}.");

    public override string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "app": { "type": "string", "description": "The app's name, exactly as listed." }
          },
          "required": ["app"]
        }
        """;

    public override async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken) =>
        ToolArgs.String(arguments, "app") is { } app
            ? await RequestAsync(PcActions.OpenApp, app, cancellationToken)
            : ToolResult.Failure("Say which app to open.");
}

public sealed class PcMediaTool(PcControlService pc) : PcTool(pc)
{
    public override string Name => "pc_media";

    public override string Description =>
        "Control music, video and volume on the user's PC. These act like the media keys on a "
        + "keyboard: whichever player is active responds, and you cannot see what is playing. "
        + "One volume step is about 10 percent.";

    public override string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "action": {
              "type": "string",
              "enum": ["play_pause", "next", "previous", "stop", "volume_up", "volume_down", "mute"]
            }
          },
          "required": ["action"]
        }
        """;

    public override async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var key = ToolArgs.String(arguments, "action");

        return key is not null && PcMediaKeys.All.Contains(key)
            ? await RequestAsync(PcActions.Media, key, cancellationToken)
            : ToolResult.Failure($"The action must be one of: {string.Join(", ", PcMediaKeys.All)}.");
    }
}

public sealed class PcFindFilesTool(PcControlService pc) : PcTool(pc)
{
    public override string Name => "pc_find_files";

    public override string Description =>
        "Find files on the user's PC by name, inside the folders they have allowed. Searches names "
        + "only, not contents, and returns paths that pc_open_file accepts.";

    public override string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "Words that appear in the file name. All must match." }
          },
          "required": ["query"]
        }
        """;

    public override async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken) =>
        ToolArgs.String(arguments, "query") is { } query
            ? await RequestAsync(PcActions.FindFiles, query, cancellationToken)
            : ToolResult.Failure("Say what the file is called.");
}

public sealed class PcLookTool(PcControlService pc) : PcTool(pc)
{
    public override string Name => "pc_look_at_screen";

    public override string Description =>
        "See what is on the user's PC screen right now. Use it only when their latest message asks about "
        + "something on their screen, such as an error message.";

    public override string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "area": {
              "type": "string",
              "enum": ["window", "screen"],
              "description": "window is the one they are using, and is easier to read. screen is everything on that monitor. Default window."
            }
          }
        }
        """;

    public override async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var area = ToolArgs.String(arguments, "area") ?? PcScreenAreas.Window;

        return PcScreenAreas.All.Contains(area)
            ? await RequestAsync(PcActions.LookAtScreen, area, cancellationToken)
            : ToolResult.Failure("The area must be window or screen.");
    }
}

public sealed class PcOpenFileTool(PcControlService pc) : PcTool(pc)
{
    public override string Name => "pc_open_file";

    public override string Description =>
        "Open a document, picture, song or video on the user's PC. Use pc_find_files first to get the "
        + "path. The user is asked to approve each one.";

    public override string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "path": { "type": "string", "description": "A path exactly as pc_find_files returned it." }
          },
          "required": ["path"]
        }
        """;

    public override async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken) =>
        ToolArgs.String(arguments, "path") is { } path
            ? await RequestAsync(PcActions.OpenFile, path, cancellationToken)
            : ToolResult.Failure("Say which file to open.");
}

public sealed class PcOpenWebsiteTool(PcControlService pc) : PcTool(pc)
{
    public override string Name => "pc_open_website";

    public override string Description =>
        "Open a web page in the browser on the user's PC. The user is asked to approve each one.";

    public override string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "url": { "type": "string", "description": "Full address, starting with https://" }
          },
          "required": ["url"]
        }
        """;

    public override async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken) =>
        PcWebAddress.TryNormalise(ToolArgs.String(arguments, "url"), out var url)
            ? await RequestAsync(PcActions.OpenWebsite, url, cancellationToken)
            : ToolResult.Failure("That is not a plain http or https address.");
}

public sealed class PcPowerTool(PcControlService pc) : PcTool(pc)
{
    public override string Name => "pc_power";

    public override string Description =>
        "Lock the user's PC, put it to sleep, restart it or shut it down. Everything except lock asks "
        + "the user to approve first.";

    public override string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "action": { "type": "string", "enum": ["lock", "sleep", "restart", "shut_down"] }
          },
          "required": ["action"]
        }
        """;

    public override async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken) =>
        ToolArgs.String(arguments, "action") is (PcActions.Lock or PcActions.Sleep or PcActions.Restart or PcActions.ShutDown) and var action
            ? await RequestAsync(action, null, cancellationToken)
            : ToolResult.Failure("The action must be lock, sleep, restart or shut_down.");
}
