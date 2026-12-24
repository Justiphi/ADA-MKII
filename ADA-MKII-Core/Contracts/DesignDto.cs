namespace ADA_MKII_Core.Contracts;

/// <summary>
/// A 3D object being modelled. Called a design in code, because "model" already
/// means the language model; the user sees the word "model".
///
/// Millimetres throughout. Z is up and the ground is z = 0.
/// </summary>
public sealed record DesignDto(
    Guid Id,
    string Title,
    IReadOnlyList<DesignPart> Parts,
    int Version,
    bool CanUndo,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc);

public sealed record DesignSummaryDto(Guid Id, string Title, int PartCount, DateTimeOffset UpdatedUtc);

/// <summary>
/// One solid, described by shape and dimensions rather than triangles, so that
/// both a person and a language model can read it and change one number.
///
/// Every property is optional because the same record describes a change, where
/// null means "leave it alone". A stored part has been through
/// <see cref="Workshop.PartRules"/>, which fills in whatever its shape needs.
/// </summary>
public record DesignPart
{
    /// <summary>Unique within its design, ignoring case.</summary>
    public string? Name { get; init; }

    /// <summary>One of <see cref="Workshop.Shapes"/>.</summary>
    public string? Shape { get; init; }

    public double? Width { get; init; }

    public double? Depth { get; init; }

    public double? Height { get; init; }

    public double? Diameter { get; init; }

    public double? TopDiameter { get; init; }

    public double? InnerDiameter { get; init; }

    public double? Thickness { get; init; }

    /// <summary>Radius of rounded box edges.</summary>
    public double? Round { get; init; }

    /// <summary>
    /// Flat sides around a cylinder, cone or tube. Null or 0 is round. The diameter
    /// is then measured across the flats, as a spanner would.
    /// </summary>
    public int? Sides { get; init; }

    public int? Teeth { get; init; }

    /// <summary>An extrusion's outline as [x, y], or a revolved profile as [radius, z].</summary>
    public IReadOnlyList<IReadOnlyList<double>>? Points { get; init; }

    /// <summary>Where the centre is.</summary>
    public IReadOnlyList<double>? At { get; init; }

    /// <summary>Degrees about the x, then y, then z axis, through the centre.</summary>
    public IReadOnlyList<double>? Rotate { get; init; }

    /// <summary>As "#rrggbb" once stored; a colour name is accepted in a change.</summary>
    public string? Colour { get; init; }

    public bool? SeeThrough { get; init; }

    /// <summary>Parts sharing a group can be named together: "legs".</summary>
    public string? Group { get; init; }

    /// <summary>
    /// Makes this part a hole: it is removed from the named part or group, or
    /// from everything when "all". "none" turns it back into a solid.
    /// </summary>
    public string? CutFrom { get; init; }

    public DesignRepeat? Repeat { get; init; }

    /// <summary>"x", "y" or "xy": also place reflected copies on the other side of the origin.</summary>
    public string? Mirror { get; init; }
}

/// <summary>Copies of a part, each moved and turned a little further than the last.</summary>
/// <param name="Count">How many there are in total, the original included.</param>
/// <param name="Turn">Degrees between copies about <paramref name="Axis"/>.</param>
/// <param name="Around">A point the axis passes through; the origin when null.</param>
public sealed record DesignRepeat(
    int Count,
    IReadOnlyList<double>? Step = null,
    double? Turn = null,
    string? Axis = null,
    IReadOnlyList<double>? Around = null);

/// <summary>
/// A change to parts that exist. <see cref="DesignPart.Name"/> says which: a part,
/// a group, or "all".
/// </summary>
public sealed record DesignPartEdit : DesignPart
{
    /// <summary>Shift by this much, as opposed to <see cref="DesignPart.At"/>, which is absolute.</summary>
    public IReadOnlyList<double>? Move { get; init; }

    /// <summary>Resize by this factor.</summary>
    public double? Scale { get; init; }
}

/// <summary>
/// Clients send changes and never whole designs, so two devices editing at once
/// do not overwrite each other.
/// </summary>
public sealed record DesignChange
{
    public string? Title { get; init; }

    public IReadOnlyList<string>? Remove { get; init; }

    public IReadOnlyList<DesignPartEdit>? Change { get; init; }

    public IReadOnlyList<DesignPart>? Add { get; init; }

    /// <summary>
    /// Changes sharing a step are undone together, so "undo that" takes back a
    /// whole request rather than the last of the several calls that made it.
    /// </summary>
    public Guid? Step { get; init; }
}

/// <param name="Problems">What could not be done, in words. The rest was done.</param>
/// <param name="Touched">Names of the parts added or changed.</param>
public sealed record DesignChangeResult(
    DesignDto Design,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Touched);

public sealed record CreateDesignRequest(string? Title);

/// <summary>How to look at a design. Null means leave that as it is. Never stored.</summary>
public sealed record DesignView
{
    /// <summary>front, back, left, right, top, bottom or corner.</summary>
    public string? From { get; init; }

    /// <summary>0 is assembled, 100 is fully pulled apart.</summary>
    public int? Explode { get; init; }

    public bool? SeeThrough { get; init; }

    public bool? Turning { get; init; }
}

/// <summary>What the user has picked out in the workshop. Null when nothing is.</summary>
public sealed record DesignSelection(Guid DesignId, string? Part);

/// <summary>
/// Something an open workshop should show at once.
/// </summary>
/// <param name="Design">The design as it now stands, or null when only the view changed or it was deleted.</param>
/// <param name="Follow">
/// Switch to this design even if another is on screen. True for what ADA does,
/// and false for edits made by hand on another device.
/// </param>
public sealed record DesignEvent(
    Guid DesignId,
    DesignDto? Design = null,
    DesignView? View = null,
    bool Follow = false,
    bool Deleted = false);
