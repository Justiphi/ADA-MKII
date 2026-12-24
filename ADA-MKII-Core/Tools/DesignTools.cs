using System.Globalization;
using System.Text;
using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Workshop;

namespace ADA_MKII_Core.Tools;

/// <summary>What the 3D modelling tools share.</summary>
public static class DesignTool
{
    /// <summary>
    /// Ends every modelling tool's name. The app opens or offers the workshop when
    /// it sees one used, so a new tool must keep it.
    /// </summary>
    public const string NameSuffix = "_3d_model";
}

/// <summary>Creates and reshapes 3D models. The user watches each call land.</summary>
public sealed class BuildDesignTool(DesignWorkshop workshop, AssistantTurnContext turn) : IAssistantTool
{
    /// <summary>Enough to correct a mistake from, without paying to list a cathedral.</summary>
    private const int MaxPlaced = 30;

    public string Name => "build" + DesignTool.NameSuffix;

    public string Description =>
        "Build or change a 3D model that appears live on the user's screen. Use it whenever they ask you to "
        + "model, design, sketch in 3D or build an object, or to alter one. Set new_model to start one; "
        + "otherwise this works on the model they have open. Millimetres, z is up, the ground is z=0, and "
        + "\"at\" is the CENTRE of a part, so a 40 high part standing on the ground has z 20. Choose realistic "
        + "sizes yourself rather than asking. Make parts touch or overlap by a little. Centre the object on x=0, y=0 "
        + "so that mirror can make matching pairs. Send at most ten parts in a call and call again for more: "
        + "main bodies first, detail after. Put related parts in a group. To make a hole, add a part with "
        + "cut_from, slightly longer than what it goes through. Afterwards say briefly what you made, not the numbers.";

    public string JsonSchema => Schema;

    private const string Schema =
        """
        {
          "type": "object",
          "properties": {
            "new_model": { "type": "string", "description": "Title of a new model to start. Omit to change an existing one." },
            "model": { "type": "string", "description": "Which existing model, by title. Omit for the one on screen." },
            "title": { "type": "string", "description": "Renames an existing model." },
            "add": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string", "description": "Short and distinct, such as \"seat\"." },
                  "shape": {
                    "type": "string",
                    "enum": ["box", "cylinder", "cone", "sphere", "tube", "ring", "gear", "extrusion", "revolve"],
                    "description": "box and sphere: width (x), depth (y), height (z). cylinder: diameter, height. cone: diameter, top_diameter, height. tube: diameter, inner_diameter, height. ring: diameter, thickness. gear: diameter, height, teeth, inner_diameter. extrusion: points [x,y] outline, height. revolve: points [radius,z] outline turned about z."
                  },
                  "width": { "type": "number" },
                  "depth": { "type": "number" },
                  "height": { "type": "number", "description": "Along the part's own z axis, before rotate." },
                  "diameter": { "type": "number" },
                  "top_diameter": { "type": "number" },
                  "inner_diameter": { "type": "number" },
                  "thickness": { "type": "number" },
                  "round": { "type": "number", "description": "Radius of a box's edges." },
                  "sides": { "type": "integer", "description": "Flat sides on a cylinder, cone or tube: 6 for a hexagon. A cone with 4 is a pyramid." },
                  "teeth": { "type": "integer" },
                  "points": { "type": "array", "items": { "type": "array", "items": { "type": "number" } } },
                  "at": { "type": "array", "items": { "type": "number" }, "description": "Centre, [x, y, z]." },
                  "rotate": { "type": "array", "items": { "type": "number" }, "description": "Degrees about x, then y, then z. [0, 90, 0] lays a cylinder along x." },
                  "colour": { "type": "string", "description": "A name or #rrggbb." },
                  "see_through": { "type": "boolean", "description": "For glass." },
                  "group": { "type": "string", "description": "Such as \"legs\", so they can be changed together." },
                  "cut_from": { "type": "string", "description": "Makes this a hole through that part or group, or \"all\"." },
                  "mirror": { "type": "string", "enum": ["none", "x", "y", "xy"], "description": "Also place it at -x, at -y, or both. One table leg with xy makes four." },
                  "repeat": {
                    "type": "object",
                    "description": "Evenly spaced copies. count 12 alone makes a circle about the z axis.",
                    "properties": {
                      "count": { "type": "integer", "description": "Total, the original included." },
                      "step": { "type": "array", "items": { "type": "number" }, "description": "Move between copies, [x, y, z]." },
                      "turn": { "type": "number", "description": "Degrees between copies." },
                      "axis": { "type": "string", "enum": ["x", "y", "z"] },
                      "around": { "type": "array", "items": { "type": "number" }, "description": "Point the axis passes through." }
                    },
                    "required": ["count"]
                  }
                },
                "required": ["name", "shape"]
              }
            },
            "change": {
              "type": "array",
              "description": "Changes to parts that exist. name is a part, a group or \"all\". Give only what differs, using the same properties as add, or move or scale.",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "move": { "type": "array", "items": { "type": "number" }, "description": "Shift by [x, y, z]." },
                  "scale": { "type": "number", "description": "2 doubles it." }
                },
                "required": ["name"],
                "additionalProperties": true
              }
            },
            "remove": { "type": "array", "items": { "type": "string" }, "description": "Parts or groups to delete." }
          }
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        DesignChange change;

        try
        {
            change = arguments.Deserialize<DesignChange>(DesignWorkshop.ToolJson) ?? new();
        }
        catch (JsonException ex)
        {
            return ToolResult.Failure($"Nothing was built, because {ex.Path} is not in the expected form.");
        }

        change = change with { Step = turn.Id };

        DesignDto design;

        if (ToolArgs.String(arguments, "new_model") is { } title)
        {
            design = await workshop.StartAsync(title, follow: true, cancellationToken);
        }
        else
        {
            if (Empty(change))
            {
                return ToolResult.Failure("Say what to build or change: add, change or remove.");
            }

            var (found, problem) = await workshop.FindAsync(ToolArgs.String(arguments, "model"), cancellationToken);

            if (found is null)
            {
                return ToolResult.Failure(problem + " Set new_model to start one.");
            }

            design = found;
        }

        if (Empty(change))
        {
            return ToolResult.Success($"Started \"{design.Title}\". It is empty: call this again with add.");
        }

        var result = await workshop.ChangeAsync(design.Id, change, follow: true, cancellationToken);

        return result is null
            ? ToolResult.Failure("That model no longer exists.")
            : new ToolResult(result.Touched.Count > 0 || result.Problems.Count == 0, Report(result));
    }

    private static bool Empty(DesignChange change) =>
        change is { Title: null, Add: null or { Count: 0 }, Change: null or { Count: 0 }, Remove: null or { Count: 0 } };

    /// <summary>What there is now and where it ended up, which is how the model notices its own mistakes.</summary>
    private static string Report(DesignChangeResult result)
    {
        var parts = result.Design.Parts;
        var text = new StringBuilder(
            $"\"{result.Design.Title}\" is on screen: {parts.Count} parts, {DesignWorkshop.Overall(parts)} (mm).");

        foreach (var part in parts.Where(p => result.Touched.Contains(p.Name)).Take(MaxPlaced))
        {
            var space = PartGeometry.Extent(part);

            text.AppendLine().Append(
                CultureInfo.InvariantCulture,
                $"{part.Name}: x {Range(space.Min.X, space.Max.X)}, y {Range(space.Min.Y, space.Max.Y)}, z {Range(space.Min.Z, space.Max.Z)}");
        }

        foreach (var problem in result.Problems)
        {
            text.AppendLine().Append("Not done: ").Append(problem);
        }

        if (PartGeometry.Floating(parts) is { Count: > 0 } floating)
        {
            text.AppendLine().Append("Touching nothing, which may be a mistake: ").AppendJoin(", ", floating).Append('.');
        }

        return text.ToString();

        static string Range(float from, float to) => $"{PartRules.Text(from)} to {PartRules.Text(to)}";
    }
}

/// <summary>Brings a model up on screen, turns it round, or pulls it apart.</summary>
public sealed class ViewDesignTool(DesignWorkshop workshop) : IAssistantTool
{
    public string Name => "view" + DesignTool.NameSuffix;

    public string Description =>
        "Show one of the user's 3D models on their screen, change how it is seen, or read what it is made of. "
        + "Use it for \"open the bracket\", \"show me the top\", \"explode it\", \"put it back together\" or "
        + "\"spin it round\". It changes only the view, never the model.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "model": { "type": "string", "description": "Which model, by title. Omit for the one on screen." },
            "from": { "type": "string", "enum": ["front", "back", "left", "right", "top", "bottom", "corner"] },
            "explode": { "type": "integer", "description": "How far to pull the parts away from each other: 0 is together, 100 is furthest." },
            "see_through": { "type": "boolean", "description": "See inside." },
            "turning": { "type": "boolean", "description": "Keep it slowly rotating." }
          }
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (design, problem) = await workshop.FindAsync(ToolArgs.String(arguments, "model"), cancellationToken);

        if (design is null)
        {
            return ToolResult.Failure(problem!);
        }

        workshop.Look(design, new DesignView
        {
            From = ToolArgs.String(arguments, "from")?.ToLowerInvariant(),
            Explode = ToolArgs.Int(arguments, "explode") is { } apart ? Math.Clamp(apart, 0, 100) : null,
            SeeThrough = ToolArgs.Bool(arguments, "see_through"),
            Turning = ToolArgs.Bool(arguments, "turning"),
        });

        return ToolResult.Success("On screen now: " + DesignWorkshop.Describe(design));
    }
}

/// <summary>Takes back the last thing done to a model.</summary>
public sealed class UndoDesignTool(DesignWorkshop workshop) : IAssistantTool
{
    public string Name => "undo" + DesignTool.NameSuffix;

    public string Description =>
        "Take back the last change to a 3D model, whether you or the user made it. Everything one request "
        + "changed is undone together. Call it once for each step to go back.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "model": { "type": "string", "description": "Which model, by title. Omit for the one on screen." }
          }
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (design, problem) = await workshop.FindAsync(ToolArgs.String(arguments, "model"), cancellationToken);

        if (design is null)
        {
            return ToolResult.Failure(problem!);
        }

        if (!design.CanUndo)
        {
            return ToolResult.Failure($"There is nothing left to undo in \"{design.Title}\".");
        }

        return await workshop.UndoAsync(design.Id, follow: true, cancellationToken) is { } undone
            ? ToolResult.Success("Undone. Now: " + DesignWorkshop.Describe(undone))
            : ToolResult.Failure("That model no longer exists.");
    }
}

/// <summary>Deletes a model, once the user has confirmed.</summary>
public sealed class DeleteDesignTool(DesignWorkshop workshop, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => "delete" + DesignTool.NameSuffix;

    public string Description =>
        "Delete a whole 3D model for good. To remove a part of one, use build_3d_model instead. The first call "
        + "only finds it and tells you what to ask; call again with confirmed once they have said yes.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "model": { "type": "string", "description": "Which model, by title." },
            "confirmed": { "type": "boolean", "description": "True only if the user has just said yes to deleting this model." }
          },
          "required": ["model"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (ToolArgs.String(arguments, "model") is not { } description)
        {
            return ToolResult.Failure("Say which model.");
        }

        var (design, problem) = await workshop.FindAsync(description, cancellationToken);

        if (design is null)
        {
            return ToolResult.Failure(problem!);
        }

        if (RecordMatch.NeedsConfirmation(arguments, turn, $"the 3D model \"{design.Title}\"") is { } ask)
        {
            return ask;
        }

        return await workshop.DeleteAsync(design.Id, cancellationToken)
            ? ToolResult.Success($"Deleted the 3D model \"{design.Title}\".")
            : ToolResult.Failure("That model no longer exists.");
    }
}
