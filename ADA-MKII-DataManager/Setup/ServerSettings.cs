using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ADA_MKII_DataManager.Setup;

/// <summary>
/// The installed server's settings file. Edited in place rather than rewritten, so
/// anything added to it by hand survives running setup again.
/// </summary>
public sealed class ServerSettings
{
    private const string LocalDb =
        @"Server=(localdb)\MSSQLLocalDB;Database=Ada;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=60";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly string _path;
    private readonly JsonObject _root;

    private ServerSettings(string path, JsonObject root)
    {
        _path = path;
        _root = root;
    }

    /// <exception cref="JsonException">The file exists but is damaged. Not replaced, because it may hold keys.</exception>
    public static ServerSettings Load(string path)
    {
        var root = File.Exists(path)
            ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new JsonException($"{path} does not hold settings.")
            : [];

        return new ServerSettings(path, root);
    }

    public string? ConnectionString => Read("ConnectionStrings", "Ada");

    /// <summary>The provider that answers unless an account chose another.</summary>
    public string? DefaultProvider => Read("Ada", "Assistant", "Provider");

    /// <summary>Fills in what a new installation needs, and moves paths that changed. Keeps everything else.</summary>
    public void ApplyInstallation(string logFolder, string phoneApp)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            // LocalDB stops itself when idle and takes a while to come back, which
            // is what the long timeout is for.
            Section("ConnectionStrings")["Ada"] = LocalDb;
        }

        Section("Ada", "Phone")["AppPath"] = phoneApp;

        // The installed server has no console window to print to.
        Section("Serilog", "WriteTo")["File"] = new JsonObject
        {
            ["Name"] = "File",
            ["Args"] = new JsonObject
            {
                ["path"] = Path.Combine(logFolder, "server-.log"),
                ["rollingInterval"] = "Day",
                ["retainedFileCountLimit"] = 7,
            },
        };
    }

    public void SetProvider(AiProvider provider, string? apiKey, AiCheck check)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(check);

        var section = Section("Ada", "Llm", "Providers", provider.Name);

        if (provider.NeedsKey)
        {
            section["ApiKey"] = apiKey;
        }
        else
        {
            section["Enabled"] = true;
        }

        section["DefaultModel"] = check.Model;
        section["SendTemperature"] = check.AcceptsTemperature;
        Section("Ada", "Assistant")["Provider"] = provider.Name;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Written aside and swapped in, so a crash cannot leave half a file.
        var temporary = _path + ".new";
        File.WriteAllText(temporary, _root.ToJsonString(Indented));
        File.Move(temporary, _path, overwrite: true);
    }

    private string? Read(params ReadOnlySpan<string> keys)
    {
        JsonNode? node = _root;

        foreach (var key in keys)
        {
            node = (node as JsonObject)?[key];
        }

        return node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    private JsonObject Section(params ReadOnlySpan<string> keys)
    {
        var node = _root;

        foreach (var key in keys)
        {
            if (node[key] is not JsonObject child)
            {
                child = [];
                node[key] = child;
            }

            node = child;
        }

        return node;
    }
}
