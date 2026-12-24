using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Tools;

namespace ADA_MKII_Core.Workshop;

/// <summary>
/// Designs as the server works on them: every change is saved and then shown on
/// each open workshop. Both ADA's tools and the endpoints go through here, so
/// neither can change something without the other's screens hearing of it.
/// </summary>
public sealed class DesignWorkshop(
    IDesignStore store,
    DesignHub hub,
    IAccountContext account,
    TimeProvider clock) : ITurnGrounding
{
    /// <summary>A workshop left open and untouched this long is no longer what the user is thinking about.</summary>
    private static readonly TimeSpan Attention = TimeSpan.FromMinutes(15);

    /// <summary>Longest description of a design to put in front of the model unasked.</summary>
    private const int MaxDescription = 6000;

    /// <summary>As many designs as are searched by name.</summary>
    private const int Everything = 500;

    /// <summary>Property names as the tools spell them, with nothing said about what is unset.</summary>
    internal static readonly JsonSerializerOptions ToolJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<DesignDto> StartAsync(string? title, bool follow, CancellationToken cancellationToken)
    {
        var design = await store.CreateAsync(title, cancellationToken);
        Show(design, follow);
        return design;
    }

    public async Task<DesignChangeResult?> ChangeAsync(Guid id, DesignChange change, bool follow, CancellationToken cancellationToken)
    {
        var result = await store.ChangeAsync(id, change, cancellationToken);

        if (result is not null)
        {
            Show(result.Design, follow);
        }

        return result;
    }

    public async Task<DesignDto?> UndoAsync(Guid id, bool follow, CancellationToken cancellationToken)
    {
        var design = await store.UndoAsync(id, cancellationToken);

        if (design is not null)
        {
            Show(design, follow);
        }

        return design;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await store.DeleteAsync(id, cancellationToken);

        if (deleted)
        {
            hub.Publish(account.AccountId, new DesignEvent(id, Deleted: true));
        }

        return deleted;
    }

    /// <summary>Brings a design up on every open workshop, seen a particular way.</summary>
    public void Look(DesignDto design, DesignView view)
    {
        ArgumentNullException.ThrowIfNull(design);
        hub.Publish(account.AccountId, new DesignEvent(design.Id, design, view, Follow: true));
    }

    /// <summary>
    /// The design meant by a description, or with none given, the one on screen
    /// and failing that the one changed last.
    /// </summary>
    public async Task<(DesignDto? Design, string? Problem)> FindAsync(string? description, CancellationToken cancellationToken)
    {
        if (description is null && hub.Current(account.AccountId)?.Open is { } open
            && await store.GetAsync(open, cancellationToken) is { } showing)
        {
            return (showing, null);
        }

        var all = await store.ListAsync(Everything, cancellationToken);

        if (all.Count == 0)
        {
            return (null, "There are no 3D models yet.");
        }

        var found = description is null ? [all[0]] : RecordMatch.Find(all, description, d => d.Title, _ => null);

        return found switch
        {
            [var only] when await store.GetAsync(only.Id, cancellationToken) is { } design => (design, null),
            [] or [_] => (null, $"No 3D model matches \"{description}\". There are: {Titles(all)}."),
            _ => (null, $"Several 3D models match. Ask which one they mean: {Titles(found)}."),
        };
    }

    /// <summary>
    /// What the user is looking at, so that "make the legs longer" needs no
    /// looking up. Said only while a workshop is open and in use.
    /// </summary>
    public async Task<string?> DescribeAsync(CancellationToken cancellationToken)
    {
        if (hub.Current(account.AccountId) is not { Open: { } id } watcher || clock.GetUtcNow() - watcher.LastUsed > Attention)
        {
            return null;
        }

        if (await store.GetAsync(id, cancellationToken) is not { } design)
        {
            return null;
        }

        var text = new StringBuilder("The user has the 3D workshop open. ").Append(Describe(design));

        if (watcher.Selected is { } selected && design.Parts.Any(p => p.Name == selected))
        {
            text.AppendLine().Append(CultureInfo.InvariantCulture, $"They have selected \"{selected}\", so \"this\" and \"it\" probably mean that part.");
        }

        return text.ToString();
    }

    /// <summary>A design in the terms build_3d_model uses, for the model to read.</summary>
    internal static string Describe(DesignDto design)
    {
        var text = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"3D model \"{design.Title}\"");

        if (design.Parts.Count == 0)
        {
            return text.Append(", with nothing in it yet.").ToString();
        }

        text.Append(CultureInfo.InvariantCulture, $", {Overall(design.Parts)}. Its parts, in millimetres:");

        foreach (var part in design.Parts)
        {
            text.AppendLine().Append(JsonSerializer.Serialize(part, ToolJson));

            if (text.Length > MaxDescription)
            {
                text.AppendLine().Append("And others: ").AppendJoin(", ", design.Parts.Select(p => p.Name)).Append('.');
                break;
            }
        }

        return text.ToString();
    }

    /// <summary>"1200 wide, 600 deep and 750 high".</summary>
    internal static string Overall(IReadOnlyList<DesignPart> parts)
    {
        if (PartGeometry.Extent(parts) is not { } extent)
        {
            return "nothing solid";
        }

        return $"{PartRules.Text(extent.Size.X)} wide, {PartRules.Text(extent.Size.Y)} deep and {PartRules.Text(extent.Size.Z)} high";
    }

    private static string Titles(IEnumerable<DesignSummaryDto> designs) =>
        string.Join("; ", designs.Take(8).Select(d => d.Title));

    private void Show(DesignDto design, bool follow) =>
        hub.Publish(account.AccountId, new DesignEvent(design.Id, design, Follow: follow));
}
