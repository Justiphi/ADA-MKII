using System.Net.Http.Headers;
using System.Text.Json;
using ADA_MKII_Companion;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Client;
using Microsoft.Extensions.DependencyInjection;

internal static class Program
{
    /// <summary>Windows Forms, the clipboard and the app list all need a single-threaded apartment.</summary>
    [STAThread]
    private static void Main()
    {
        // Two copies would fight over one connection.
        using var single = new Mutex(initiallyOwned: true, @"Local\ADA-MKII-Companion", out var isFirst);

        if (!isFirst)
        {
            return;
        }

        ApplicationConfiguration.Initialize();

        var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ADA", "Companion");
        var settingsPath = Path.Combine(home, "settings.json");
        CompanionSettingsFile settings;

        try
        {
            settings = new CompanionSettingsFile(settingsPath);
        }
        catch (JsonException ex)
        {
            MessageBox.Show(
                $"The settings file cannot be read, so ADA has no access to this PC.\n\n{settingsPath}\n\n{ex.Message}\n\n"
                + "Correct it, or delete it to start again.",
                "ADA companion",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return;
        }

        var services = new ServiceCollection();
        services.AddSingleton(settings);
        services.AddSingleton<IDesktop, WindowsDesktop>();
        services.AddSingleton<CommandRunner>();
        services.AddSingleton<ServerLink>();
        services.AddSingleton<ISessionStore>(new ProtectedSessionStore(Path.Combine(home, "session.bin")));
        services.AddSingleton<IServerAddressProvider, CompanionServerAddress>();
        services.AddAdaClient();

        // Becomes the device's name in ADA, so this PC can be recognised and revoked.
        services.ConfigureHttpClientDefaults(builder => builder.ConfigureHttpClient(client =>
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ADA-Companion", "1.0"))));

        using var provider = services.BuildServiceProvider();
        using var app = new TrayApp(provider);
        Application.Run(app);
    }
}
