using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using ADA_MKII_Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace ADA_MKII_DataManager.Setup;

/// <summary>
/// Installs SQL Server LocalDB and brings ADA's database up to date.
///
/// LocalDB rather than the full SQL Server because it needs no service, no
/// password and no configuration, and because nothing outside this Windows user
/// can connect to it.
/// </summary>
public static class LocalDatabase
{
    public const string InstallArgument = "--install-database";
    public const string FixDriveArgument = "--fix-drive";

    /// <summary>The drive needs <see cref="FixDrive"/> before SQL Server can store anything on it.</summary>
    public const int ExitDriveNeedsFix = 20;

    private const int ExitCancelledByUser = 1223;
    private const int MsiRestartNeeded = 3010;
    private const int LargestSector = 4096;

    // SQL Server 2022 LocalDB. The address names one exact file, so it can be
    // pinned: a changed file stops setup instead of being run as administrator.
    private static readonly Uri Download = new(
        "https://download.microsoft.com/download/3/8/d/38de7036-2433-4207-8eae-06e247e17b25/SqlLocalDB.msi");

    private const string DownloadSha256 = "224D483992EF60368DAC70CEA174DCFAF43A3CA06ADA331C67DC6119A26490F6";

    private static readonly string[] SmallSectors = ["* 4095"];

    public static bool IsInstalled
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions");
            return key?.SubKeyCount > 0;
        }
    }

    /// <summary>
    /// Runs one of the two steps that need an administrator, in a second copy of
    /// this program, so that everything else stays unprivileged.
    /// </summary>
    public static async Task<int> RunElevatedAsync(string argument, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = "runas",
        };

        start.ArgumentList.Add(argument);

        // An administrator who types their own password has a different profile.
        start.ArgumentList.Add(Path.GetPathRoot(Installation.DataFolder)!);

        try
        {
            using var process = Process.Start(start)
                ?? throw new SetupException("Windows did not start the installer.");
            await process.WaitForExitAsync(cancellationToken);
            return process.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ExitCancelledByUser)
        {
            throw new SetupException("Windows needs your permission for this step. Press the button to try again.", ex);
        }
    }

    /// <summary>The elevated half of installing. Returns the process exit code.</summary>
    public static async Task<int> InstallAsync(string drive, CancellationToken cancellationToken)
    {
        if (!IsInstalled)
        {
            var folder = Directory.CreateTempSubdirectory("ADA-");

            try
            {
                var package = Path.Combine(folder.FullName, "SqlLocalDB.msi");
                await DownloadAsync(package, cancellationToken);

                // Held open, so that what was checked is what gets installed.
                using var held = new FileStream(package, FileMode.Open, FileAccess.Read, FileShare.Read);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(held, cancellationToken));

                if (hash != DownloadSha256)
                {
                    return 1;
                }

                using var installer = Process.Start(
                    Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
                    ["/i", package, "/qn", "/norestart", "IACCEPTSQLLOCALDBLICENSETERMS=YES"]);
                await installer.WaitForExitAsync(cancellationToken);

                if (installer.ExitCode is not (0 or MsiRestartNeeded))
                {
                    return installer.ExitCode;
                }
            }
            finally
            {
                folder.Delete(recursive: true);
            }
        }

        return await HasLargeSectorsAsync(drive, cancellationToken) ? ExitDriveNeedsFix : 0;
    }

    /// <summary>
    /// Has Windows report the drive as SQL Server expects. Many recent NVMe drives
    /// have sectors over 4 KB, which no version of SQL Server can use, and this is
    /// Microsoft's own remedy. It takes effect after a restart.
    /// https://learn.microsoft.com/troubleshoot/sql/database-engine/database-file-operations/troubleshoot-os-4kb-disk-sector-size
    /// </summary>
    public static int FixDrive()
    {
        using var key = Registry.LocalMachine.CreateSubKey(
            @"SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device");
        key.SetValue("ForcedPhysicalSectorSizeInBytes", SmallSectors, RegistryValueKind.MultiString);
        return 0;
    }

    /// <summary>
    /// Creates the database or applies whatever migrations it is missing, having
    /// copied it aside first if it holds anything. This is the deliberate deploy
    /// step that the server itself never takes.
    /// </summary>
    public static async Task UpdateAsync(string connectionString, string backupFile, CancellationToken cancellationToken)
    {
        var services = new ServiceCollection();
        services.AddSingleton(TimeProvider.System);
        services.AddAdaDataAdmin(connectionString);

        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AdaDbContext>().Database;
        database.SetCommandTimeout(TimeSpan.FromMinutes(5));

        try
        {
            var applied = await database.GetAppliedMigrationsAsync(cancellationToken);
            var pending = await database.GetPendingMigrationsAsync(cancellationToken);

            if (!pending.Any())
            {
                return;
            }

            if (applied.Any())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backupFile)!);
                var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
                await database.ExecuteSqlAsync(
                    $"BACKUP DATABASE {name} TO DISK = {backupFile} WITH INIT, FORMAT",
                    cancellationToken);
            }

            await database.MigrateAsync(cancellationToken);
        }
        catch (SqlException ex)
        {
            throw new SetupException($"The database could not be set up. SQL Server said: {ex.Message}", ex);
        }
    }

    private static async Task<bool> HasLargeSectorsAsync(string drive, CancellationToken cancellationToken)
    {
        var fsutil = Path.Combine(Environment.SystemDirectory, "fsutil.exe");
        var result = await ProgramOutput.RunAsync(
            fsutil, ["fsinfo", "sectorinfo", drive.TrimEnd('\\')], onLine: null, cancellationToken);
        return DriveSectors.LargestIn(result.Text) > LargestSector;
    }

    private static async Task DownloadAsync(string path, CancellationToken cancellationToken)
    {
        using var http = new HttpClient();
        await using var source = await http.GetStreamAsync(Download, cancellationToken);
        await using var file = File.Create(path);
        await source.CopyToAsync(file, cancellationToken);
    }
}
