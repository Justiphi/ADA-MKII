using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using ADA_MKII_Core;
using Microsoft.Win32;

namespace ADA_MKII_DataManager.Setup;

/// <summary>
/// Starts and stops the installed server. It runs as this Windows user, from
/// sign-in to sign-out, because LocalDB belongs to a user and not to the PC.
/// </summary>
public static class ServerControl
{
    public const string StartArgument = "--start-server";
    public const string StopArgument = "--stop";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "ADA server";

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);

    public static void StartWithWindows()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(RunValue, $"\"{Environment.ProcessPath}\" {StartArgument}");
    }

    public static async Task<bool> IsAnsweringAsync(CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

        try
        {
            using var response = await http.GetAsync(new Uri(Installation.ServerAddress, ApiRoutes.Health), cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Starts the server unless it is already running, and waits until it answers.</summary>
    public static async Task StartAsync(CancellationToken cancellationToken)
    {
        if (IsRunning(Installation.ServerProgram))
        {
            await WaitUntilAnsweringAsync(() => IsRunning(Installation.ServerProgram), cancellationToken);
            return;
        }

        if (await IsAnsweringAsync(cancellationToken))
        {
            throw new SetupException(
                $"Another copy of the ADA server is already using port {Installation.ServerPort}. Close it, then try again.");
        }

        var folder = Path.GetDirectoryName(Installation.ServerProgram)!;
        var start = new ProcessStartInfo(
            Installation.ServerProgram,
            [
                $"--urls={Installation.ServerAddress.GetLeftPart(UriPartial.Authority)}",
                $"--Ada:SettingsFile={Installation.SettingsFile}",
            ])
        {
            WorkingDirectory = folder,
            CreateNoWindow = true,
        };

        // A developer's PC may say otherwise, and would then get the wrong settings.
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["DOTNET_ENVIRONMENT"] = "Production";

        using var process = Process.Start(start) ?? throw new SetupException("The ADA server did not start.");
        await WaitUntilAnsweringAsync(() => !process.HasExited, cancellationToken);
    }

    private static async Task WaitUntilAnsweringAsync(Func<bool> isRunning, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();

        while (clock.Elapsed < StartTimeout)
        {
            if (await IsAnsweringAsync(cancellationToken))
            {
                return;
            }

            if (!isRunning())
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);
        }

        throw new SetupException(
            $"The ADA server did not start. If something else uses port {Installation.ServerPort}, close it and try again. "
            + $"Its log is in {Installation.LogFolder}.");
    }

    public static async Task RestartAsync(CancellationToken cancellationToken)
    {
        await StopAsync(path => Same(path, Installation.ServerProgram), cancellationToken);
        await StartAsync(cancellationToken);
    }

    /// <summary>Stops every installed ADA program but this one, so that they can be replaced or removed.</summary>
    public static Task StopEverythingAsync(CancellationToken cancellationToken) =>
        StopAsync(
            path => path.StartsWith(Installation.ProgramFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            cancellationToken);

    private static async Task StopAsync(Func<string, bool> matches, CancellationToken cancellationToken)
    {
        foreach (var process in Process.GetProcessesByName("ADA-MKII-Server")
            .Concat(Process.GetProcessesByName("ADA-MKII-Companion"))
            .Concat(Process.GetProcessesByName("ADA-MKII-UI"))
            .Concat(Process.GetProcessesByName("ADA-MKII-DataManager")))
        {
            using (process)
            {
                if (process.Id != Environment.ProcessId && PathOf(process) is { } path && matches(path))
                {
                    process.Kill();
                    await process.WaitForExitAsync(cancellationToken);
                }
            }
        }
    }

    private static bool IsRunning(string program)
    {
        var found = false;

        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(program)))
        {
            using (process)
            {
                // Windows goes on listing a program for a moment after it has ended.
                // Counting that one meant a restart stopped the server and then
                // did not start it.
                found |= PathOf(process) is { } path && Same(path, program) && !process.HasExited;
            }
        }

        return found;
    }

    private static bool Same(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);

    /// <summary>Null for a process that has just ended, or that belongs to somebody else.</summary>
    private static string? PathOf(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}
