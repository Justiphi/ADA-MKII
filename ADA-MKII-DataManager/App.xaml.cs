using System.IO;
using System.Windows;
using ADA_MKII_Data;
using ADA_MKII_DataManager.Setup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ADA_MKII_DataManager;

/// <summary>
/// Composition root for the operator tool. Connects straight to SQL Server, so
/// run it only where that is safe - on the VPS, or over a VPN or SSH tunnel.
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        switch (e.Args.FirstOrDefault())
        {
            case SetupWindow.Argument:
                new SetupWindow().Show();
                return;

            case ServerControl.StartArgument:
                RunAndExit(async () =>
                {
                    await ServerControl.StartAsync(CancellationToken.None);
                    return 0;
                });
                return;

            case ServerControl.StopArgument:
                RunAndExit(async () =>
                {
                    await ServerControl.StopEverythingAsync(CancellationToken.None);
                    return 0;
                });
                return;

            case LocalDatabase.InstallArgument when e.Args.Length == 2:
                RunAndExit(() => LocalDatabase.InstallAsync(e.Args[1], CancellationToken.None));
                return;

            case LocalDatabase.FixDriveArgument:
                RunAndExit(() => Task.FromResult(LocalDatabase.FixDrive()));
                return;
        }

        OpenAccounts();
    }

    /// <summary>Does one job without a window, for the installer, for Windows starting up, or as administrator.</summary>
    private async void RunAndExit(Func<Task<int>> job)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var exitCode = 1;

        try
        {
            exitCode = await job();
        }
        catch (SetupException ex)
        {
            MessageBox.Show(ex.Message, "ADA", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or IOException)
        {
            // Whoever started this reads the exit code and explains.
        }

        Shutdown(exitCode);
    }

    private void OpenAccounts()
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            // Written by ADA Setup. Absent when this runs from a build.
            .AddJsonFile(Installation.SettingsFile, optional: true)
            .AddUserSecrets<App>(optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("Ada");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Fail with something an operator can act on, rather than a null
            // reference three layers down.
            MessageBox.Show(
                "No 'Ada' connection string is configured.\n\n" +
                "Set it with:\n" +
                "  dotnet user-secrets set \"ConnectionStrings:Ada\" \"<connection string>\" --project ADA-MKII-DataManager",
                "ADA DataManager",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(1);
            return;
        }

        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddAdaDataAdmin(connectionString);
        services.AddSingleton<AdminService>();

        _services = services.BuildServiceProvider();

        var window = new MainWindow(_services.GetRequiredService<AdminService>());
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
