using System.Text.Json;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Contracts;
using ADA_MKII_Core.Pipeline;
using ADA_MKII_Core.Web;

namespace ADA_MKII_API.Tools;

/// <summary>Lets ADA read a page the user named, or one a search has just found.</summary>
public sealed class ReadWebPageTool(IWebPageReader reader, AssistantTurnContext turn) : IAssistantTool
{
    public string Name => WebTools.Read;

    public string Description =>
        "Read a web page. It opens only an address the user has given you in this conversation or one that a web "
        + "search has just returned, copied exactly. You cannot guess an address or follow a link from a page.";

    public string JsonSchema =>
        """
        {
          "type": "object",
          "properties": {
            "url": { "type": "string", "description": "The address, exactly as given." }
          },
          "required": ["url"]
        }
        """;

    public async Task<ToolResult> InvokeAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        if (!turn.Addresses.TryFind(OutsideText.Argument(arguments, "url"), out var address))
        {
            return ToolResult.Failure(
                "That address was not opened, because the user did not give it and no search returned it. "
                + "Use one that was, or ask the user for the address.");
        }

        WebPage page;

        try
        {
            page = await reader.ReadAsync(address, cancellationToken);
        }
        catch (WebUnavailableException ex)
        {
            return ToolResult.Failure(ex.Message);
        }

        var text = $"{page.Title} ({page.Url.Host}){Environment.NewLine}{page.Text}";

        return ToolResult.Success(OutsideText.Present(text)
            + (page.IsCut ? $"{Environment.NewLine}The page was longer than this. Say so if the answer may be in the rest." : string.Empty)) with
        {
            IsFromOutside = true,

            // The address asked for, not wherever it redirected to, so that it
            // is not listed a second time after a search.
            Sources = [new WebSource(page.Title, address.AbsoluteUri)],
        };
    }
}
