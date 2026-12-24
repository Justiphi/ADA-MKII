using System.Numerics;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Workshop;

namespace ADA_MKII_UI_Shared.Models;

/// <summary>
/// A design as ada-workshop.js draws it: every copy placed, and every hole matched
/// with what it cuts. Worked out here because Core already does it when telling
/// ADA about a design, and the two must agree.
/// </summary>
internal sealed record DesignScene(Guid Id, IReadOnlyList<ScenePart> Parts)
{
    public static DesignScene From(DesignDto design)
    {
        var holes = design.Parts.Where(p => p.CutFrom is not null).ToList();

        return new(design.Id, [.. design.Parts.Select(p => new ScenePart(p)
        {
            IsHole = p.CutFrom is not null,
            Holes = p.CutFrom is null ? [.. holes.Where(h => DesignEditor.Cuts(h, p)).Select(h => h.Name!)] : [],
            Placements = [.. PartGeometry.Placements(p).Select(Flatten)],
        })]);
    }

    /// <summary>
    /// Row vectors written out row by row, which is the same sixteen numbers in the
    /// same order as three.js's column vectors written column by column.
    /// </summary>
    private static float[] Flatten(Matrix4x4 m) =>
    [
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41, m.M42, m.M43, m.M44,
    ];
}

internal sealed record ScenePart
{
    public ScenePart(DesignPart part)
    {
        Name = part.Name!;
        Shape = part.Shape!;
        Colour = part.Colour ?? PartRules.DefaultColour;
        SeeThrough = part.SeeThrough is true;
        Width = part.Width;
        Depth = part.Depth;
        Height = part.Height;
        Diameter = part.Diameter;
        TopDiameter = part.TopDiameter;
        InnerDiameter = part.InnerDiameter;
        Thickness = part.Thickness;
        Round = part.Round;
        Sides = part.Sides;
        Teeth = part.Teeth;
        Points = part.Points;
    }

    public string Name { get; }

    public string Shape { get; }

    public string Colour { get; }

    public bool SeeThrough { get; }

    public double? Width { get; }

    public double? Depth { get; }

    public double? Height { get; }

    public double? Diameter { get; }

    public double? TopDiameter { get; }

    public double? InnerDiameter { get; }

    public double? Thickness { get; }

    public double? Round { get; }

    public int? Sides { get; }

    public int? Teeth { get; }

    public IReadOnlyList<IReadOnlyList<double>>? Points { get; }

    public bool IsHole { get; init; }

    public IReadOnlyList<string> Holes { get; init; } = [];

    public IReadOnlyList<float[]> Placements { get; init; } = [];
}
