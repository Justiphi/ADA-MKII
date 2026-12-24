using System.Globalization;
using System.Text;
using System.Text.Json;
using ADA_MKII_API.Web;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Web;

namespace ADA_MKII_API.Tools;

/// <summary>Lets ADA look up what a model cannot know: anything that has changed since it was trained.</summary>
public sealed class WebSearchTool(ConfiguredWebSearchCatalog searches, ISettingsStore settings, AssistantTurnContext turn)
    : IAssistantTool
{
    /// <summary>Searches cost money, and one reply can ask for any number of them.</summary>
    private const int MaxPerTurn = 3;

    private const int MaxQuery = 200;

    private int _used;

    public string Name => WebTools.Search;

    public string Description =>
        "Search the web. Use this for anything that may have changed since you were trained or that you are not "
        + "sure of: news, scores, prices, opening hours, releases, who holds a post. Do not use it for the user's "
        + "own notes, calendar or memories, or for the weather. You get one round of searching for each message, so if "
        + "you need several searches, ask for them all at once. Never put private details about the user in a query.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "query": {
              "type": "string",
              "description": "A few words, as typed into a search engine. Include the place or year when it matters."
            },
            "freshness": {
              "type": "string",
              "enum": ["day", "week", "month", "year"],
              "description": "Only results from this recently. Omit unless the user wants the latest."
            }
          },
          "required": ["query"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (OutsideText.Argument(arguments, "query") is not { } text)
        {
            return ToolResult.Failure("Say what to search for.");
        }

        if (_used++ >= MaxPerTurn)
        {
            return ToolResult.Failure("That is enough searching for one message. Answer with what you have.");
        }

        var chosen = await settings.GetAsync<string>(SettingKeys.WebProvider, cancellationToken);

        if (searches.Find(chosen) is not { } search)
        {
            return ToolResult.Failure($"The search service '{chosen}' is no longer set up on this server. The user can choose another in Settings.");
        }

        var freshness = Enum.TryParse<WebFreshness>(OutsideText.Argument(arguments, "freshness"), ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed)
                ? parsed
                : WebFreshness.Any;

        IReadOnlyList<WebSearchResult> results;

        try
        {
            results = await search.SearchAsync(new WebSearchQuery(text[..Math.Min(text.Length, MaxQuery)], freshness), cancellationToken);
        }
        catch (WebUnavailableException ex)
        {
            return ToolResult.Failure(ex.Message);
        }

        if (results.Count == 0)
        {
            return ToolResult.Failure("Nothing was found. Try different words, or tell the user.");
        }

        var report = new StringBuilder();

        foreach (var result in results)
        {
            turn.Addresses.Add(result.Url);

            report.Append(CultureInfo.InvariantCulture, $"{result.Title} ({result.Url.Host}");

            if (result.Published is { } published)
            {
                report.Append(CultureInfo.InvariantCulture, $", {published:d MMMM yyyy}");
            }

            report.AppendLine(")").AppendLine(result.Url.AbsoluteUri).AppendLine(result.Snippet).AppendLine();
        }

        return ToolResult.Success(OutsideText.Present(report.ToString().TrimEnd())
            + $"{Environment.NewLine}If these extracts do not answer the question, {WebTools.Read} opens one of the addresses above.") with
        {
            IsFromOutside = true,
            Sources = [.. results.Select(r => new WebSource(r.Title, r.Url.AbsoluteUri))],
        };
    }
}
