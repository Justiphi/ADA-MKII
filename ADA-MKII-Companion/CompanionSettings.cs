using System.Text.Json;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Companion;

/// <summary>
/// What this PC's owner allows. Lives only on this PC and is never sent up for
/// editing, so nobody holding a phone or a stolen token can widen it.
/// </summary>
public sealed record CompanionSettings
{
    public Guid MachineId { get; init; } = Guid.NewGuid();

    public string Server { get; init; } = "http://localhost:5100";

    /// <summary>Name to target. The name is all the server ever sees or sends.</summary>
    public IReadOnlyDictionary<string, string> Apps { get; init; } = new Dictionary<string, string>();

    /// <summary>Folders that may be searched, by the name shown to the user.</summary>
    public IReadOnlyDictionary<string, string> Folders { get; init; } = new Dictionary<string, string>();

    public IReadOnlyDictionary<string, PcAccess> Permissions { get; init; } = new Dictionary<string, PcAccess>();

    /// <summary>
    /// The permission actually in force. A missing entry is off, and a risky
    /// action is never better than ask even if the file was edited to say so.
    /// </summary>
    public PcAccess Effective(string action)
    {
        var chosen = Permissions.GetValueOrDefault(action);
        return chosen == PcAccess.Allow && PcActions.AlwaysAsks(action) ? PcAccess.Ask : chosen;
    }

    public static CompanionSettings CreateDefault() => new()
    {
        Apps = new Dictionary<string, string>
        {
            ["Notepad"] = "notepad.exe",
            ["Calculator"] = "calc.exe",
            ["File Explorer"] = "explorer.exe",
        },
        Folders = new Dictionary<string, string>
        {
            ["Documents"] = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            ["Desktop"] = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            ["Downloads"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        },
        Permissions = PcActions.All.ToDictionary(a => a, a => a switch
        {
            // A screen can show anything, so this waits to be switched on.
            PcActions.LookAtScreen => PcAccess.Off,
            _ => PcActions.AlwaysAsks(a) ? PcAccess.Ask : PcAccess.Allow,
        }),
    };
}

/// <summary>Loads and saves <see cref="CompanionSettings"/> as a readable JSON file.</summary>
public sealed class CompanionSettingsFile
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerOptions.Web) { WriteIndented = true };

    private readonly string _path;

    /// <exception cref="JsonException">The file exists but cannot be read. Never replaced
    /// with defaults, which could switch back on something the owner turned off.</exception>
    public CompanionSettingsFile(string path)
    {
        _path = path;
        IsNew = !File.Exists(path);

        if (IsNew)
        {
            // Written straight away: the machine id has to stay the same next time.
            Current = CompanionSettings.CreateDefault();
            Save(Current);
        }
        else
        {
            Current = JsonSerializer.Deserialize<CompanionSettings>(File.ReadAllText(path), SerializerOptions)
                ?? throw new JsonException("The settings file is empty.");

            // The file is meant to be readable, so someone will edit it by hand.
            if (Current.Apps is null || Current.Folders is null || Current.Permissions is null)
            {
                throw new JsonException("Apps, folders and permissions must each be a list in braces, even if empty.");
            }

            if (!CompanionServerAddress.IsAcceptable(Current.Server, out _))
            {
                throw new JsonException("The server must be an https address, or http://localhost.");
            }
        }
    }

    /// <summary>Whether this is the first run on this PC.</summary>
    public bool IsNew { get; }

    public CompanionSettings Current { get; private set; }

    public void Save(CompanionSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Written aside and swapped in, so a crash cannot leave half a file.
        var temporary = _path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, SerializerOptions));
        File.Move(temporary, _path, overwrite: true);

        Current = settings;
    }
}
