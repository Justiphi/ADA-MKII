using System.Text.Json.Serialization;

namespace ADA_MKII_Core.Contracts;

/// <summary>
/// Everything ADA can ask the companion on the user's PC to do. A closed list on
/// purpose: there is no "run this command" action, so nothing the model says can
/// become one.
/// </summary>
public static class PcActions
{
    /// <summary>Argument: the name of an app the user allowed.</summary>
    public const string OpenApp = "open_app";

    /// <summary>Argument: one of <see cref="PcMediaKeys"/>.</summary>
    public const string Media = "media";

    /// <summary>Argument: words to look for in file names.</summary>
    public const string FindFiles = "find_files";

    public const string Lock = "lock";

    /// <summary>Argument: a path as reported by <see cref="FindFiles"/>.</summary>
    public const string OpenFile = "open_file";

    /// <summary>Argument: an http or https address.</summary>
    public const string OpenWebsite = "open_website";

    public const string Sleep = "sleep";
    public const string Restart = "restart";
    public const string ShutDown = "shut_down";

    public static IReadOnlyList<string> All { get; } =
        [OpenApp, Media, FindFiles, Lock, OpenFile, OpenWebsite, Sleep, Restart, ShutDown];

    /// <summary>
    /// Whether the user has to approve every single use. Enforced by the server
    /// and again on the PC, and not something either one's settings can lower.
    ///
    /// Power is here because it can lose unsaved work or strand someone who is
    /// away from the PC. Files and websites are here because the model picks the
    /// target: text it read somewhere could talk it into opening a hostile file,
    /// or an address with private information packed into it. An unknown action
    /// counts as risky.
    /// </summary>
    public static bool AlwaysAsks(string action) => action is not (OpenApp or Media or FindFiles or Lock);
}

/// <summary>Arguments for <see cref="PcActions.Media"/>.</summary>
public static class PcMediaKeys
{
    public const string PlayPause = "play_pause";
    public const string Next = "next";
    public const string Previous = "previous";
    public const string Stop = "stop";
    public const string VolumeUp = "volume_up";
    public const string VolumeDown = "volume_down";
    public const string Mute = "mute";

    public static IReadOnlyList<string> All { get; } =
        [PlayPause, Next, Previous, Stop, VolumeUp, VolumeDown, Mute];
}

/// <summary>What the PC's owner decided about one action, on the PC itself.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PcAccess>))]
public enum PcAccess
{
    /// <summary>Never. The zero value, so anything unset or missing is refused.</summary>
    Off = 0,

    /// <summary>Only after the user approves that particular request.</summary>
    Ask = 1,

    /// <summary>Without asking.</summary>
    Allow = 2,
}

/// <summary>
/// How the companion introduces itself when it connects. The server uses this to
/// know what to offer and when to ask; the PC re-checks everything regardless.
/// </summary>
public sealed record PcHello(
    Guid MachineId,
    string MachineName,
    IReadOnlyDictionary<string, PcAccess> Permissions,
    IReadOnlyList<string> Apps);

/// <summary>One instruction for the companion.</summary>
public sealed record PcCommand(Guid Id, string Action, string? Argument, bool Approved);

/// <summary>What came of a command, in words that can be shown or spoken.</summary>
public sealed record PcResult(bool Ok, string Message)
{
    public static PcResult Success(string message) => new(true, message);

    public static PcResult Failure(string message) => new(false, message);
}

/// <summary>A request waiting for the user. <see cref="Prompt"/> is written by the server, never by the model.</summary>
public sealed record PcApprovalDto(Guid Id, string Prompt, DateTimeOffset ExpiresUtc);

public sealed record PcDecisionRequest(bool Approve);

/// <summary><see cref="MachineName"/> is null when no companion is connected.</summary>
public sealed record PcStatusDto(bool Enabled, string? MachineName);
