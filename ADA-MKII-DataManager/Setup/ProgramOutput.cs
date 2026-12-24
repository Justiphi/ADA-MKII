using System.Diagnostics;
using System.Text;

namespace ADA_MKII_DataManager.Setup;

/// <summary>What a command line program printed, errors included, and how it ended.</summary>
public sealed record ProgramOutput(int ExitCode, string Text)
{
    /// <summary>Runs a program without a window. Stops it if cancelled.</summary>
    /// <param name="program">Full path, so that nothing else on the PC can stand in for it.</param>
    /// <param name="arguments">One entry per argument.</param>
    /// <param name="onLine">Told each line as it is printed, for programs that ask for something and wait.</param>
    /// <param name="cancellationToken">Ends the program as well as the wait.</param>
    public static async Task<ProgramOutput> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        Action<string>? onLine,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var process = Process.Start(start) ?? throw new SetupException($"{program} did not start.");
        var text = new StringBuilder();

        try
        {
            await Task.WhenAll(
                ReadAsync(process.StandardOutput),
                ReadAsync(process.StandardError));
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return new ProgramOutput(process.ExitCode, text.ToString());

        async Task ReadAsync(System.IO.StreamReader reader)
        {
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                lock (text)
                {
                    text.AppendLine(line);
                }

                onLine?.Invoke(line);
            }
        }
    }
}
