using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Tools;

namespace ADA_MKII_Core.Workshop;

/// <param name="Problems">What was not done, and why.</param>
/// <param name="Touched">Names of the parts added or changed.</param>
public sealed record EditedParts(
    IReadOnlyList<DesignPart> Parts,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Touched);

/// <summary>
/// Applies a <see cref="DesignChange"/> to a list of parts. Does as much as makes
/// sense and reports the rest: losing nine good parts to one bad number would
/// cost a language model the whole call again.
/// </summary>
public static class DesignEditor
{
    public const int MaxParts = 200;

    /// <summary>Copies included. Beyond this a phone struggles to draw it.</summary>
    public const int MaxSolids = 600;

    private const string Everything = "all";

    public static EditedParts Apply(IReadOnlyList<DesignPart> parts, DesignChange change)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(change);

        var now = parts.ToList();
        var problems = new List<string>();
        var touched = new List<string>();

        foreach (var name in change.Remove ?? [])
        {
            var found = Find(now, name, problems);
            now.RemoveAll(found.Contains);
        }

        foreach (var edit in change.Change ?? [])
        {
            Edit(now, edit, problems, touched);
        }

        foreach (var wanted in change.Add ?? [])
        {
            var (part, problem) = PartRules.Merge(null, wanted);

            if (part is null)
            {
                problems.Add(problem!);
            }
            else if (now.Count >= MaxParts)
            {
                problems.Add($"{part.Name} was left out: a model can have {MaxParts} parts.");
            }
            else if (Fits(now, null, part, problems))
            {
                part = part with { Name = Unique(now, part.Name!) };
                now.Add(part);
                touched.Add(part.Name!);
            }
        }

        foreach (var hole in now.Where(p => p.CutFrom is not null && touched.Contains(p.Name!)))
        {
            if (!now.Any(p => p.CutFrom is null && Cuts(hole, p)))
            {
                problems.Add($"{hole.Name} cuts nothing, because no solid part or group is called \"{hole.CutFrom}\".");
            }
        }

        return new(now, problems, [.. touched.Distinct()]);
    }

    /// <summary>Whether a hole goes through a part.</summary>
    public static bool Cuts(DesignPart hole, DesignPart part)
    {
        ArgumentNullException.ThrowIfNull(hole);
        ArgumentNullException.ThrowIfNull(part);

        return Same(hole.CutFrom, Everything) || Same(hole.CutFrom, part.Name) || Same(hole.CutFrom, part.Group);
    }

    private static void Edit(List<DesignPart> now, DesignPartEdit edit, List<string> problems, List<string> touched)
    {
        var found = Find(now, edit.Name, problems);

        if (found.Count == 0)
        {
            return;
        }

        if (edit.Scale is { } factor && !(factor is >= 0.001 and <= 1000))
        {
            problems.Add("scale must be between 0.001 and 1000.");
            return;
        }

        // Growing about the origin keeps a whole model on the ground. A few parts
        // of one grow where they stand.
        var pivot = new double[] { 0, 0, 0 };

        if (edit.Scale is not null && found.Count < now.Count)
        {
            var middle = found.Select(PartGeometry.Extent).Aggregate((a, b) => a.Union(b));
            var centre = (middle.Min + middle.Max) / 2;
            pivot = found is [var only] ? [.. only.At ?? [0, 0, 0]] : [centre.X, centre.Y, centre.Z];
        }

        DesignPart change = edit;

        if (found.Count > 1 && edit.At is not null)
        {
            // Piling every leg onto one spot is never what was meant.
            problems.Add($"\"{edit.Name}\" is {found.Count} parts, so \"at\" was ignored. Use \"move\", or name one part.");
            change = change with { At = null };
        }

        foreach (var old in found)
        {
            var start = edit.Scale is { } by ? PartRules.Scale(old, by, pivot) : old;
            var wanted = change;

            if (PartRules.Vector(edit.Move) is { } move)
            {
                var from = change.At is null ? start.At : PartRules.Vector(change.At);
                wanted = change with { At = [.. (from ?? [0, 0, 0]).Zip(move, (a, b) => a + b)] };
            }

            var (part, problem) = PartRules.Merge(start, wanted);

            if (part is null)
            {
                problems.Add(problem!);
            }
            else if (Fits(now, old, part, problems))
            {
                now[now.IndexOf(old)] = part;
                touched.Add(part.Name!);
            }
        }
    }

    /// <summary>The parts meant by a name: that part, that group, or failing both, the closest match.</summary>
    private static IReadOnlyList<DesignPart> Find(List<DesignPart> parts, string? name, List<string> problems)
    {
        if (PartRules.CleanName(name) is not { } wanted)
        {
            problems.Add("Say which part by name.");
            return [];
        }

        if (Same(wanted, Everything))
        {
            return [.. parts];
        }

        var found = parts.Where(p => Same(p.Name, wanted)).ToList();
        found = found.Count > 0 ? found : [.. parts.Where(p => Same(p.Group, wanted))];

        var close = found.Count > 0 ? found : RecordMatch.Find(parts, wanted, p => p.Name!, p => p.Group);

        if (close.Count == 0)
        {
            problems.Add($"There is no part called \"{wanted}\".");
        }

        return close;
    }

    private static bool Fits(List<DesignPart> now, DesignPart? old, DesignPart part, List<string> problems)
    {
        var solids = now.Where(p => !ReferenceEquals(p, old)).Append(part).Sum(p => Copies(p));

        if (solids <= MaxSolids)
        {
            return true;
        }

        problems.Add($"{part.Name} was left as it was: with its copies the model would pass {MaxSolids} solids.");
        return false;
    }

    private static int Copies(DesignPart part) =>
        (part.Repeat?.Count ?? 1) * (part.Mirror?.Length switch { 1 => 2, 2 => 4, _ => 1 });

    private static string Unique(List<DesignPart> parts, string name)
    {
        var unique = name;

        for (var i = 2; parts.Any(p => Same(p.Name, unique)) || Same(unique, Everything); i++)
        {
            unique = $"{name} {i}";
        }

        return unique;
    }

    private static bool Same(string? a, string? b) =>
        a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
