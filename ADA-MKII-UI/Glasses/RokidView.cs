using System.Text.Json;
using System.Text.Json.Nodes;
using ADA_MKII_Core.Glasses;

namespace ADA_MKII_UI.Glasses;

/// <summary>
/// A <see cref="GlassesScreen"/> in the layout language Rokid's glasses draw: a
/// tree of Android-like views, and partial updates addressed by id.
///
/// The lens is green on nothing. Black is transparent, so it is the background,
/// and dimmer green is the only emphasis there is.
/// </summary>
public static class RokidView
{
    private const string StatusId = "status";
    private const string TextId = "text";

    private const string Bright = "#00FF00";
    private const string Dim = "#00A000";

    /// <summary>The whole view, for opening it.</summary>
    public static string Open(GlassesScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        return Write(new JsonObject
        {
            ["type"] = "LinearLayout",
            ["props"] = new JsonObject
            {
                ["id"] = "root",
                ["layout_width"] = "match_parent",
                ["layout_height"] = "match_parent",
                ["orientation"] = "vertical",
                ["backgroundColor"] = "#000000",
                ["paddingStart"] = "12dp",
                ["paddingEnd"] = "12dp",
                ["paddingTop"] = "12dp",
            },
            ["children"] = new JsonArray(
                Line(StatusId, Dim, StatusProps(screen)),
                Line(TextId, Bright, TextProps(screen))),
        });
    }

    /// <summary>What changes between one screen and the next.</summary>
    public static string Update(GlassesScreen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        return Write(new JsonArray(Change(StatusId, StatusProps(screen)), Change(TextId, TextProps(screen))));
    }

    private static JsonObject Line(string id, string colour, JsonObject props)
    {
        props["id"] = id;
        props["layout_width"] = "match_parent";
        props["layout_height"] = "wrap_content";
        props["textColor"] = colour;
        props["marginBottom"] = "6dp";

        return new JsonObject { ["type"] = "TextView", ["props"] = props };
    }

    private static JsonObject Change(string id, JsonObject props) =>
        new() { ["action"] = "update", ["id"] = id, ["props"] = props };

    private static JsonObject StatusProps(GlassesScreen screen) =>
        new() { ["text"] = screen.Status, ["textSize"] = "16sp" };

    private static JsonObject TextProps(GlassesScreen screen) => new()
    {
        ["text"] = screen.Text,
        ["textSize"] = screen.Text.Length <= GlassesScreen.ComfortableLength ? "22sp" : "17sp",
    };

    private static string Write(JsonNode node) => node.ToJsonString(JsonSerializerOptions.Default);
}
