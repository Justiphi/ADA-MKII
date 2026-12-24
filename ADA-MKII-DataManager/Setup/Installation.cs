using System.IO;

namespace ADA_MKII_DataManager.Setup;

/// <summary>
/// Where things are when ADA was installed with ADA-Setup.exe: programs side by
/// side in one folder, and everything worth keeping in the user's own profile.
/// </summary>
public static class Installation
{
    public const int ServerPort = 5100;

    private static readonly string LocalAppData =
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>The folder holding every ADA program. This one runs from a folder inside it.</summary>
    public static string ProgramFolder { get; } =
        Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))!;

    public static string ServerProgram { get; } = Path.Combine(ProgramFolder, "Server", "ADA-MKII-Server.exe");

    public static string CompanionProgram { get; } = Path.Combine(ProgramFolder, "Companion", "ADA-MKII-Companion.exe");

    public static string DesktopApp { get; } = Path.Combine(ProgramFolder, "App", "ADA-MKII-UI.exe");

    public static string PhoneApp { get; } = Path.Combine(ProgramFolder, "Phone", "ADA.apk");

    public static string DataFolder { get; } = Path.Combine(LocalAppData, "ADA");

    /// <summary>The server's settings, AI keys included. Readable by this Windows user and administrators only.</summary>
    public static string SettingsFile { get; } = Path.Combine(DataFolder, "server.json");

    public static string LogFolder { get; } = Path.Combine(DataFolder, "logs");

    public static string BackupFile { get; } = Path.Combine(DataFolder, "before-update.bak");

    public static Uri ServerAddress { get; } = new($"http://localhost:{ServerPort}");

    /// <summary>Whether the other programs are here too, rather than this being run from a build.</summary>
    public static bool IsInstalled => File.Exists(ServerProgram);
}
