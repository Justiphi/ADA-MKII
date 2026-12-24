namespace ADA_MKII_Core.Workshop;

/// <summary>Every shape a part can be. ada-workshop.js builds each of these by name.</summary>
public static class Shapes
{
    public const string Box = "box";
    public const string Cylinder = "cylinder";
    public const string Cone = "cone";
    public const string Sphere = "sphere";
    public const string Tube = "tube";
    public const string Ring = "ring";
    public const string Gear = "gear";
    public const string Extrusion = "extrusion";
    public const string Revolve = "revolve";

    public static IReadOnlyList<string> All { get; } =
        [Box, Cylinder, Cone, Sphere, Tube, Ring, Gear, Extrusion, Revolve];

    /// <summary>The shape meant by a word, or null.</summary>
    public static string? Resolve(string? word) => word?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "cube" or "cuboid" or "block" or "plate" or "rounded_box" => Box,
        "rod" or "disc" or "disk" or "prism" => Cylinder,
        "pyramid" or "frustum" => Cone,
        "ball" or "ellipsoid" => Sphere,
        "pipe" => Tube,
        "torus" or "donut" => Ring,
        "cog" => Gear,
        "extrude" or "polygon" => Extrusion,
        "lathe" or "revolution" => Revolve,
        var exact => All.FirstOrDefault(s => s == exact),
    };
}
