using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ADA_MKII_Core;

namespace ADA_MKII_DataManager.Setup;

/// <summary>What <c>tailscale status --json</c> says about this PC.</summary>
public sealed record TailscaleStatus(string State, Uri? Address)
{
    public bool IsConnected => State == "Running" && Address is not null;

    public static TailscaleStatus Parse(string json)
    {
        var root = JsonNode.Parse(json);
        var name = root?["Self"]?["DNSName"]?.GetValue<string>().TrimEnd('.');

        return new TailscaleStatus(
            root?["BackendState"]?.GetValue<string>() ?? string.Empty,
            string.IsNullOrEmpty(name) ? null : new Uri($"https://{name}"));
    }
}

/// <summary>
/// Gives the phone a private way in. Tailscale supplies an address with a real
/// certificate and puts nothing on the internet.
/// </summary>
public static partial class Tailscale
{
    public static readonly Uri DownloadPage = new("https://tailscale.com/download/windows");

    private static readonly string Program = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe");

    public static bool IsInstalled => File.Exists(Program);

    public static async Task<TailscaleStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var output = await ProgramOutput.RunAsync(Program, ["status", "--json"], onLine: null, cancellationToken);

        try
        {
            return TailscaleStatus.Parse(output.Text);
        }
        catch (JsonException ex)
        {
            throw new SetupException("Tailscale is not running. Start it from the Start menu, then try again.", ex);
        }
    }

    /// <summary>Signs this PC in. Tailscale prints a web address and waits for it to be used.</summary>
    public static async Task SignInAsync(Action<Uri> openPage, CancellationToken cancellationToken)
    {
        var output = await ProgramOutput.RunAsync(Program, ["up"], OpenPages(openPage), cancellationToken);

        if (output.ExitCode != 0)
        {
            throw new SetupException($"Tailscale could not sign in. It said: {output.Text.Trim()}");
        }
    }

    /// <summary>
    /// Publishes the server to the user's own devices. The first time, Tailscale
    /// prints a page on which to allow it, and waits.
    /// </summary>
    public static async Task ShareServerAsync(Action<Uri> openPage, CancellationToken cancellationToken)
    {
        var current = await ProgramOutput.RunAsync(Program, ["serve", "status", "--json"], onLine: null, cancellationToken);

        if (SharesSomethingElse(current.Text, Installation.ServerPort))
        {
            throw new SetupException(
                "Tailscale is already sharing something else from this PC, and ADA would replace it. "
                + "If you no longer need that, run \"tailscale serve reset\", then try again.");
        }

        var output = await ProgramOutput.RunAsync(
            Program, ["serve", "--bg", $"{Installation.ServerPort}"], OpenPages(openPage), cancellationToken);

        if (output.ExitCode != 0)
        {
            throw new SetupException($"Tailscale could not share ADA. It said: {output.Text.Trim()}");
        }
    }

    /// <summary>
    /// Whether the server answers at its private address. The first request can
    /// take a minute, while Tailscale obtains the certificate.
    /// </summary>
    public static async Task<bool> IsReachableAsync(Uri address, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };

        try
        {
            using var response = await http.GetAsync(new Uri(address, ApiRoutes.Health), cancellationToken);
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

    public static bool SharesSomethingElse(string serveStatus, int port)
    {
        try
        {
            var web = JsonNode.Parse(serveStatus)?["Web"] as JsonObject;

            return web?
                .Where(site => site.Key.EndsWith(":443", StringComparison.Ordinal))
                .Select(site => site.Value?["Handlers"]?["/"])
                .OfType<JsonNode>()
                .Any(handler => handler["Proxy"]?.GetValue<string>().EndsWith($":{port}", StringComparison.Ordinal) != true)
                ?? false;
        }
        catch (JsonException)
        {
            // Nothing is being shared, or this version words it differently.
            return false;
        }
    }

    /// <summary>The page Tailscale asks to be visited, if this line names one.</summary>
    public static Uri? PageIn(string line) =>
        TailscalePage().Match(line) is { Success: true } match ? new Uri(match.Value) : null;

    private static Action<string> OpenPages(Action<Uri> openPage) => line =>
    {
        if (PageIn(line) is { } page)
        {
            openPage(page);
        }
    };

    // Only Tailscale's own sign-in site: this is opened without asking.
    [GeneratedRegex(@"https://login\.tailscale\.com/\S+")]
    private static partial Regex TailscalePage();
}
