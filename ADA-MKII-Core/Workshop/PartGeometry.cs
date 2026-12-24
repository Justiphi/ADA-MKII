using System.Numerics;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Workshop;

/// <summary>An axis-aligned box in millimetres.</summary>
public readonly record struct Extent(Vector3 Min, Vector3 Max)
{
    public Vector3 Size => Max - Min;

    public Extent Union(Extent other) => new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));

    /// <summary>Whether the two meet, give or take rounding.</summary>
    public bool Meets(Extent other)
    {
        const float Slack = 0.02f;

        return Min.X <= other.Max.X + Slack && other.Min.X <= Max.X + Slack
            && Min.Y <= other.Max.Y + Slack && other.Min.Y <= Max.Y + Slack
            && Min.Z <= other.Max.Z + Slack && other.Min.Z <= Max.Z + Slack;
    }
}

/// <summary>
/// Where parts and their copies are, and how much room they take. Drawing uses the
/// same placements, so what ADA is told about a design is what the user sees.
/// </summary>
public static class PartGeometry
{
    /// <summary>
    /// One matrix per copy, the original first. Row vectors, as
    /// <see cref="System.Numerics"/> has it.
    /// </summary>
    public static IReadOnlyList<Matrix4x4> Placements(DesignPart part)
    {
        ArgumentNullException.ThrowIfNull(part);

        var rotate = ToVector(part.Rotate) * (MathF.PI / 180);
        var at = ToVector(part.At);

        var first = Matrix4x4.CreateRotationX(rotate.X)
            * Matrix4x4.CreateRotationY(rotate.Y)
            * Matrix4x4.CreateRotationZ(rotate.Z)
            * Matrix4x4.CreateTranslation(at);

        var placed = new List<Matrix4x4> { first };

        if (part.Repeat is { } repeat)
        {
            var step = ToVector(repeat.Step);
            var around = ToVector(repeat.Around);

            for (var i = 1; i < repeat.Count; i++)
            {
                var angle = (float)(repeat.Turn ?? 0) * i * (MathF.PI / 180);

                var turn = repeat.Axis switch
                {
                    "x" => Matrix4x4.CreateRotationX(angle, around),
                    "y" => Matrix4x4.CreateRotationY(angle, around),
                    _ => Matrix4x4.CreateRotationZ(angle, around),
                };

                placed.Add(first * turn * Matrix4x4.CreateTranslation(step * i));
            }
        }

        if (part.Mirror?.Contains('x', StringComparison.Ordinal) == true)
        {
            placed.AddRange(placed.Select(m => m * Matrix4x4.CreateScale(-1, 1, 1)).ToList());
        }

        if (part.Mirror?.Contains('y', StringComparison.Ordinal) == true)
        {
            placed.AddRange(placed.Select(m => m * Matrix4x4.CreateScale(1, -1, 1)).ToList());
        }

        return placed;
    }

    /// <summary>The space each copy occupies.</summary>
    public static IReadOnlyList<Extent> Extents(DesignPart part)
    {
        var local = LocalExtent(part);
        return [.. Placements(part).Select(m => Transform(local, m))];
    }

    /// <summary>The space all copies occupy together.</summary>
    public static Extent Extent(DesignPart part) => Extents(part).Aggregate((a, b) => a.Union(b));

    /// <summary>The size of the whole design, holes left out. Null when it has nothing solid in it.</summary>
    public static Extent? Extent(IEnumerable<DesignPart> parts)
    {
        var solid = parts.Where(p => p.CutFrom is null).Select(Extent).ToList();
        return solid.Count == 0 ? null : solid.Aggregate((a, b) => a.Union(b));
    }

    /// <summary>
    /// Solid parts with a copy that neither touches another part nor rests on the
    /// ground. Language models misplace things, and this is how one finds out.
    /// </summary>
    public static IReadOnlyList<string> Floating(IReadOnlyList<DesignPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var solid = parts.Where(p => p.CutFrom is null).Select(p => (Part: p, Copies: Extents(p))).ToList();

        if (solid.Count < 2)
        {
            return [];
        }

        return [.. solid
            .Where(s => s.Copies.Any(copy => MathF.Abs(copy.Min.Z) > 0.02f
                && !solid.Any(other => other.Copies.Any(c => !ReferenceEquals(other.Part, s.Part) && c.Meets(copy)))))
            .Select(s => s.Part.Name!)];
    }

    private static Extent LocalExtent(DesignPart part)
    {
        if (part.Points is { } points)
        {
            var first = points.Select(p => (float)p[0]).ToList();
            var second = points.Select(p => (float)p[1]).ToList();

            if (part.Shape == Shapes.Revolve)
            {
                var radius = first.Max();
                return new(new(-radius, -radius, second.Min()), new(radius, radius, second.Max()));
            }

            var up = (float)part.Height!.Value / 2;
            return new(new(first.Min(), second.Min(), -up), new(first.Max(), second.Max(), up));
        }

        var across = Math.Max(part.Diameter ?? 0, part.TopDiameter ?? 0);

        var half = new Vector3(
            (float)(part.Width ?? across),
            (float)(part.Depth ?? across),
            (float)(part.Height ?? part.Thickness ?? across)) / 2;

        if (part.Sides is not { } sides)
        {
            return new(-half, half);
        }

        // A diameter is measured across the flats, so corners reach further.
        var corner = half.X / MathF.Cos(MathF.PI / sides);
        var corners = Enumerable.Range(0, sides).Select(i => MathF.Tau * (i + 0.5f) / sides).ToList();
        var x = corners.Select(a => corner * MathF.Sin(a)).ToList();
        var y = corners.Select(a => -corner * MathF.Cos(a)).ToList();

        return new(new(x.Min(), y.Min(), -half.Z), new(x.Max(), y.Max(), half.Z));
    }

    private static Extent Transform(Extent box, Matrix4x4 matrix)
    {
        var corners = Enumerable.Range(0, 8)
            .Select(i => Vector3.Transform(
                new Vector3(
                    (i & 1) == 0 ? box.Min.X : box.Max.X,
                    (i & 2) == 0 ? box.Min.Y : box.Max.Y,
                    (i & 4) == 0 ? box.Min.Z : box.Max.Z),
                matrix))
            .ToList();

        return new(corners.Aggregate(Vector3.Min), corners.Aggregate(Vector3.Max));
    }

    private static Vector3 ToVector(IReadOnlyList<double>? values) =>
        values is null ? Vector3.Zero : new((float)values[0], (float)values[1], (float)values[2]);
}
