using System.Drawing;
using System.Globalization;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Workshop;

/// <summary>
/// Turns whatever a person or a language model asked for into a part that can be
/// built, or says why it cannot. Everything stored has been through here, so the
/// code that draws and measures parts can rely on the numbers being there.
/// </summary>
public static class PartRules
{
    /// <summary>ADA's own blue, used when no colour is given.</summary>
    public const string DefaultColour = "#7fd4f5";

    public const int MaxPoints = 200;
    public const int MaxCopies = 200;

    private const double Smallest = 0.01;
    private const double Largest = 100_000;
    private const int MaxNameLength = 60;

    /// <summary>
    /// <paramref name="old"/> with the values given in <paramref name="change"/>,
    /// or a new part when there is no old one.
    /// </summary>
    /// <returns>The finished part, or null and the reason.</returns>
    public static (DesignPart? Part, string? Problem) Merge(DesignPart? old, DesignPart change)
    {
        ArgumentNullException.ThrowIfNull(change);

        var shape = change.Shape is null ? old?.Shape ?? Shapes.Box : Shapes.Resolve(change.Shape);

        if (shape is null)
        {
            return (null, $"There is no shape called \"{Clip(change.Shape!)}\". Use one of: {string.Join(", ", Shapes.All)}.");
        }

        // A box that becomes a cylinder keeps its size, but not its rounded edges.
        change = Rephrase(change, shape);
        var from = old is null || old.Shape == shape ? old : Rephrase(BasicSize(old), shape);

        if (BadNumber(change) is { } bad)
        {
            return (null, bad);
        }

        var part = new DesignPart
        {
            Name = CleanName(old is null ? change.Name : old.Name) ?? shape,
            Shape = shape,
            At = Vector(change.At ?? old?.At) ?? [0, 0, 0],
            Rotate = Vector(change.Rotate ?? old?.Rotate),
            SeeThrough = (change.SeeThrough ?? old?.SeeThrough) is true ? true : null,
            Group = CleanName(change.Group ?? old?.Group),
        };

        if ((change.Colour is null ? old?.Colour : Colour(change.Colour)) is { } colour)
        {
            part = part with { Colour = colour };
        }
        else if (change.Colour is not null)
        {
            return (null, $"\"{Clip(change.Colour)}\" is not a colour. Use a common name or #rrggbb.");
        }
        else
        {
            part = part with { Colour = DefaultColour };
        }

        part = part with
        {
            CutFrom = None(change.CutFrom ?? old?.CutFrom),
            Mirror = None(change.Mirror ?? old?.Mirror)?.ToLowerInvariant() switch
            {
                null => null,
                "x" => "x",
                "y" => "y",
                _ => "xy",
            },
        };

        var (repeat, repeatProblem) = Repeat(change.Repeat ?? old?.Repeat);

        if (repeatProblem is not null)
        {
            return (null, repeatProblem);
        }

        var sized = Size(part with { Repeat = repeat }, change, from);

        // Checked again because scaling and moving work from the old numbers.
        return sized.Part is { } done && BadNumber(done) is { } now ? (null, now) : sized;
    }

    /// <summary>A part <paramref name="factor"/> times the size, about <paramref name="pivot"/>.</summary>
    public static DesignPart Scale(DesignPart part, double factor, IReadOnlyList<double> pivot)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(pivot);

        return part with
        {
            Width = part.Width * factor,
            Depth = part.Depth * factor,
            Height = part.Height * factor,
            Diameter = part.Diameter * factor,
            TopDiameter = part.TopDiameter * factor,
            InnerDiameter = part.InnerDiameter * factor,
            Thickness = part.Thickness * factor,
            Round = part.Round * factor,
            Points = part.Points is null ? null : [.. part.Points.Select(p => (IReadOnlyList<double>)[p[0] * factor, p[1] * factor])],
            At = About(part.At!),
            Repeat = part.Repeat is null ? null : part.Repeat with
            {
                Step = part.Repeat.Step is null ? null : [.. part.Repeat.Step.Select(v => v * factor)],
                Around = part.Repeat.Around is null ? null : About(part.Repeat.Around),
            },
        };

        IReadOnlyList<double> About(IReadOnlyList<double> point) =>
            [.. point.Select((v, i) => pivot[i] + ((v - pivot[i]) * factor))];
    }

    /// <summary>The dimensions a shape needs, each from the change, the old part or a sensible default.</summary>
    private static (DesignPart? Part, string? Problem) Size(DesignPart part, DesignPart change, DesignPart? old)
    {
        var height = change.Height ?? old?.Height;
        var diameter = change.Diameter ?? old?.Diameter;
        var inner = change.InnerDiameter ?? old?.InnerDiameter;

        switch (part.Shape)
        {
            case Shapes.Box:
                var width = change.Width ?? old?.Width ?? change.Depth ?? height ?? 20;
                var depth = change.Depth ?? old?.Depth ?? width;
                var tall = height ?? Math.Min(width, depth);
                var most = Math.Min(width, Math.Min(depth, tall)) / 2;
                var round = Math.Min(change.Round ?? old?.Round ?? 0, most);

                return (part with { Width = width, Depth = depth, Height = tall, Round = round > 0 ? round : null }, null);

            case Shapes.Sphere:
                var across = change.Width ?? old?.Width ?? 20;
                return (part with
                {
                    Width = across,
                    Depth = change.Depth ?? old?.Depth ?? across,
                    Height = height ?? across,
                }, null);

            case Shapes.Cylinder:
                return (part with { Diameter = diameter ?? 20, Height = height ?? 20, Sides = Sides(change, old) }, null);

            case Shapes.Cone:
                return (part with
                {
                    Diameter = diameter ?? 20,
                    TopDiameter = change.TopDiameter ?? old?.TopDiameter ?? 0,
                    Height = height ?? 20,
                    Sides = Sides(change, old),
                }, null);

            case Shapes.Tube:
                diameter ??= inner is null ? 20 : inner * 1.25;
                inner = change.InnerDiameter
                    ?? (change.Thickness is { } wall ? diameter - (2 * wall) : old?.InnerDiameter ?? diameter * 0.8);

                return inner >= diameter || inner <= 0
                    ? (null, $"{part.Name}: a tube's inner_diameter must be above 0 and smaller than its diameter ({Text(diameter.Value)}).")
                    : (part with { Diameter = diameter, InnerDiameter = inner, Height = height ?? 20, Sides = Sides(change, old) }, null);

            case Shapes.Ring:
                diameter ??= 40;
                var thick = change.Thickness ?? old?.Thickness ?? diameter * 0.15;

                return thick >= diameter / 2
                    ? (null, $"{part.Name}: a ring's thickness must be under half its diameter ({Text(diameter.Value)}).")
                    : (part with { Diameter = diameter, Thickness = thick }, null);

            case Shapes.Gear:
                diameter ??= 40;
                var bore = inner ?? 0;

                return bore >= diameter * 0.7
                    ? (null, $"{part.Name}: that hole leaves no gear. Keep inner_diameter under 70% of the diameter.")
                    : (part with
                    {
                        Diameter = diameter,
                        InnerDiameter = bore > 0 ? bore : null,
                        Height = height ?? 8,
                        Teeth = Math.Clamp(change.Teeth ?? old?.Teeth ?? 16, 5, 120),
                    }, null);

            default:
                var points = change.Points ?? old?.Points;

                if (points is null || points.Count < 3 || points.Count > MaxPoints || points.Any(p => p.Count != 2))
                {
                    return (null, $"{part.Name}: an {part.Shape} needs points, between 3 and {MaxPoints} of them, each a pair of numbers.");
                }

                if (Flat(points))
                {
                    return (null, $"{part.Name}: those points enclose no area.");
                }

                if (part.Shape == Shapes.Revolve && points.Any(p => p[0] < 0))
                {
                    return (null, $"{part.Name}: the first number of each revolve point is a radius and cannot be negative.");
                }

                part = part with { Points = points };
                return (part.Shape == Shapes.Extrusion ? part with { Height = height ?? 10 } : part, null);
        }
    }

    /// <summary>
    /// Moves a size given under another shape's name to the one this shape uses:
    /// a cylinder with a "width", a sphere with a "diameter".
    /// </summary>
    private static DesignPart Rephrase(DesignPart part, string shape) => shape switch
    {
        Shapes.Box or Shapes.Sphere when part.Diameter is { } d => part with
        {
            Width = part.Width ?? d,
            Depth = part.Depth ?? d,
            Height = part.Height ?? (shape == Shapes.Sphere ? d : null),
        },
        Shapes.Cylinder or Shapes.Cone or Shapes.Tube or Shapes.Ring or Shapes.Gear when part.Diameter is null =>
            part with { Diameter = part.Width ?? part.Depth },
        _ => part,
    };

    private static DesignPart BasicSize(DesignPart part) => new()
    {
        Width = part.Width,
        Depth = part.Depth,
        Height = part.Height,
        Diameter = part.Diameter,
    };

    private static int? Sides(DesignPart change, DesignPart? old) =>
        (change.Sides ?? old?.Sides) is { } sides and >= 3 ? Math.Min(sides, 128) : null;

    private static (DesignRepeat? Repeat, string? Problem) Repeat(DesignRepeat? repeat)
    {
        if (repeat is null || repeat.Count <= 1)
        {
            return (null, null);
        }

        if (repeat.Count > MaxCopies)
        {
            return (null, $"No more than {MaxCopies} copies of one part.");
        }

        var axis = repeat.Axis?.Trim().ToLowerInvariant();
        axis = axis is "x" or "y" ? axis : "z";

        var step = Vector(repeat.Step);
        var around = Vector(repeat.Around);

        // With no spacing given, copies would sit on top of each other. An even
        // circle is what "twelve of them around the hub" means.
        var turn = repeat.Turn ?? (step is null ? 360.0 / repeat.Count : null);

        return (new DesignRepeat(repeat.Count, step, turn is 0 ? null : turn, turn is null or 0 ? null : axis, around), null);
    }

    private static string? BadNumber(DesignPart part)
    {
        (string Name, double? Value, double Least)[] sizes =
        [
            ("width", part.Width, Smallest),
            ("depth", part.Depth, Smallest),
            ("height", part.Height, Smallest),
            ("diameter", part.Diameter, Smallest),
            ("thickness", part.Thickness, Smallest),
            ("top_diameter", part.TopDiameter, 0),
            ("inner_diameter", part.InnerDiameter, 0),
            ("round", part.Round, 0),
        ];

        foreach (var (name, value, least) in sizes)
        {
            // Written this way round so that NaN fails too.
            if (value is { } v && !(v >= least && v <= Largest))
            {
                return $"{part.Name ?? "That part"}: {name} must be between {Text(least)} and {Text(Largest)} mm.";
            }
        }

        var loose = (part.At ?? [])
            .Concat(part.Rotate ?? [])
            .Concat(part.Repeat?.Step ?? [])
            .Concat(part.Repeat?.Around ?? [])
            .Append(part.Repeat?.Turn ?? 0)
            .Concat(part.Points?.SelectMany(p => p) ?? []);

        return loose.All(v => Math.Abs(v) <= Largest)
            ? null
            : $"{part.Name ?? "That part"}: a position or point is out of range.";
    }

    private static bool Flat(IReadOnlyList<IReadOnlyList<double>> points)
    {
        var twiceArea = points.Select((p, i) =>
        {
            var next = points[(i + 1) % points.Count];
            return (p[0] * next[1]) - (next[0] * p[1]);
        }).Sum();

        return Math.Abs(twiceArea) < Smallest * Smallest;
    }

    /// <summary>Exactly three numbers. Missing ones are 0; all zero is null, to keep stored parts short.</summary>
    internal static IReadOnlyList<double>? Vector(IReadOnlyList<double>? values) =>
        values is null || values.All(v => v == 0) ? null : [.. values.Concat([0d, 0d, 0d]).Take(3)];

    /// <summary>A CSS-style name or hex code as "#rrggbb", or null when it is neither.</summary>
    internal static string? Colour(string text)
    {
        var wanted = text.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);

        if (wanted.StartsWith('#'))
        {
            var digits = wanted[1..];

            if (digits.Length == 3)
            {
                digits = string.Concat(digits.Select(c => new string(c, 2)));
            }

            return digits.Length == 6 && int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _)
                ? "#" + digits.ToLowerInvariant()
                : null;
        }

        var colour = Color.FromName(wanted.Replace("grey", "gray", StringComparison.OrdinalIgnoreCase));

        return colour.IsKnownColor && !colour.IsSystemColor && colour.A == 255
            ? string.Create(CultureInfo.InvariantCulture, $"#{colour.R:x2}{colour.G:x2}{colour.B:x2}")
            : null;
    }

    internal static string? CleanName(string? name)
    {
        var clean = name is null ? null : new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        return string.IsNullOrEmpty(clean) ? null : clean[..Math.Min(clean.Length, MaxNameLength)].TrimEnd();
    }

    internal static string Text(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string? None(string? value) =>
        CleanName(value) is { } clean && !clean.Equals("none", StringComparison.OrdinalIgnoreCase) ? clean : null;

    private static string Clip(string text) => text.Length <= 40 ? text : text[..40];
}
