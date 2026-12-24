using System.Runtime.InteropServices;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pc;

namespace ADA_MKII_Companion;

/// <summary>
/// The result to report, and optionally something to do once it is reported:
/// a PC that is already shutting down cannot say that it is.
/// </summary>
public sealed record CommandOutcome(PcResult Result, Action? Afterwards = null);

/// <summary>
/// The final say on what happens on this PC. The server has already applied the
/// same rules, but this does not take its word for it.
/// </summary>
public sealed class CommandRunner(CompanionSettingsFile settings, IDesktop desktop)
{
    /// <summary>Raised after each picture of the screen, so that it never happens unnoticed.</summary>
    public event Action? LookedAtScreen;

    public CommandOutcome Run(PcCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        switch (settings.Current.Effective(command.Action))
        {
            case PcAccess.Allow:
            case PcAccess.Ask when command.Approved:
                break;

            case PcAccess.Ask:
                return Fail("That needs the user's approval first.");

            default:
                return Fail("That is not allowed on this PC.");
        }

        try
        {
            return Dispatch(command, cancellationToken);
        }
        catch (Exception ex) when (ex is ExternalException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Windows' own wording, such as "The system cannot find the file
            // specified". Useful to the user, and one failure must not end the link.
            return Fail($"Windows could not do that: {ex.Message}");
        }
    }

    private CommandOutcome Dispatch(PcCommand command, CancellationToken cancellationToken)
    {
        var argument = command.Argument ?? string.Empty;

        switch (command.Action)
        {
            case PcActions.OpenApp:
                return OpenApp(argument);

            case PcActions.Media:
                if (!PcMediaKeys.All.Contains(argument))
                {
                    return Fail("That is not a media key.");
                }

                desktop.PressMediaKey(argument);
                return Done("Done.");

            case PcActions.FindFiles:
                return FindFiles(argument, cancellationToken);

            case PcActions.LookAtScreen:
                if (!PcScreenAreas.All.Contains(argument))
                {
                    return Fail("That is not a part of the screen.");
                }

                var picture = new Picture(desktop.CaptureScreen(windowOnly: argument == PcScreenAreas.Window));
                LookedAtScreen?.Invoke();
                return new CommandOutcome(PcResult.Success("The picture of the screen follows.") with { Picture = picture });

            case PcActions.OpenFile:
                if (!AllowedFiles.TryResolve(settings.Current.Folders, argument, out var path, out var problem))
                {
                    return Fail(problem);
                }

                desktop.Open(path);
                return Done($"Opened {Path.GetFileName(path)}.");

            case PcActions.OpenWebsite:
                // Has to be exactly the address that was shown for approval.
                if (!PcWebAddress.TryNormalise(argument, out var url) || url != argument)
                {
                    return Fail("That is not a plain web address.");
                }

                desktop.Open(url);
                return Done($"Opened {url}.");

            case PcActions.Lock:
                desktop.Lock();
                return Done("The PC is locked.");

            case PcActions.Sleep:
                return new CommandOutcome(PcResult.Success("Going to sleep."), desktop.Sleep);

            case PcActions.Restart:
                return new CommandOutcome(PcResult.Success("Restarting. An app with unsaved work may hold it up."), desktop.Restart);

            case PcActions.ShutDown:
                return new CommandOutcome(PcResult.Success("Shutting down. An app with unsaved work may hold it up."), desktop.ShutDown);

            default:
                return Fail("This companion does not know how to do that. It may need updating.");
        }
    }

    private CommandOutcome OpenApp(string name)
    {
        var apps = settings.Current.Apps;
        var match = apps.FirstOrDefault(a => string.Equals(a.Key, name.Trim(), StringComparison.OrdinalIgnoreCase));

        if (match.Key is null)
        {
            return Fail(apps.Count == 0
                ? "No apps have been allowed on this PC yet."
                : $"\"{name}\" is not an allowed app. Allowed: {string.Join(", ", apps.Keys)}.");
        }

        desktop.Open(match.Value);
        return Done($"Opened {match.Key}.");
    }

    private CommandOutcome FindFiles(string query, CancellationToken cancellationToken)
    {
        var (paths, complete) = AllowedFiles.Find(settings.Current.Folders, query, cancellationToken);
        var note = complete ? string.Empty : "\nThere may be more; a more specific name would narrow it down.";

        return Done(paths.Count == 0
            ? $"No file names matched in {string.Join(", ", settings.Current.Folders.Keys)}.{note}"
            : string.Join('\n', paths) + note);
    }

    private static CommandOutcome Done(string message) => new(PcResult.Success(message));

    private static CommandOutcome Fail(string message) => new(PcResult.Failure(message));
}
