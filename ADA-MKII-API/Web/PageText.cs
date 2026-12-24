using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace ADA_MKII_API.Web;

/// <summary>Finds the part of a web page a person would read, as plain text.</summary>
public static class PageText
{
    private const int MaxTitle = 150;

    /// <summary>Less than this in the main part means it was the wrong part.</summary>
    private const int EnoughText = 200;

    /// <summary>Menus, adverts, forms and anything hidden from a person reading the page.</summary>
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "template", "svg", "iframe", "nav", "footer", "aside", "form",
        "button", "select", "dialog", "head",
    };

    private static readonly HashSet<string> Inline = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "b", "bdi", "cite", "code", "em", "font", "i", "kbd", "mark", "q", "s", "small", "span",
        "strong", "sub", "sup", "time", "u", "var", "wbr",
    };

    /// <param name="encoding">What the site said it was sending, or null to work it out from the page.</param>
    public static (string Title, string Text) Extract(byte[] html, Encoding? encoding)
    {
        var parser = new HtmlParser();

        // Parsing only: nothing is loaded and no script is run.
        using var stream = new MemoryStream(html);
        using var document = encoding is null ? parser.ParseDocument(stream) : parser.ParseDocument(encoding.GetString(html));

        var articles = document.GetElementsByTagName("article");
        var mains = document.GetElementsByTagName("main");
        var main = articles.Length == 1 ? articles[0] : mains.Length > 0 ? mains[0] : null;
        var text = main is null ? string.Empty : Read(main);

        if (text.Length < EnoughText && document.Body is { } body)
        {
            text = Read(body);
        }

        var title = string.Join(' ', (document.Title ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (title[..Math.Min(title.Length, MaxTitle)], text);
    }

    /// <summary>Uses its own stack, because a hostile page can nest deeply enough to exhaust the real one.</summary>
    private static string Read(IElement root)
    {
        var text = new StringBuilder();
        var pending = new Stack<INode?>();
        pending.Push(root);

        while (pending.TryPop(out var node))
        {
            switch (node)
            {
                // Marks the end of a block.
                case null:
                    Break(text);
                    break;

                case IText run:
                    Append(text, run.Data);
                    break;

                case IElement element when !Skipped.Contains(element.LocalName)
                    && !element.HasAttribute("hidden")
                    && element.GetAttribute("aria-hidden") != "true":

                    if (!Inline.Contains(element.LocalName))
                    {
                        Break(text);
                        pending.Push(null);
                    }

                    for (var child = element.LastChild; child is not null; child = child.PreviousSibling)
                    {
                        pending.Push(child);
                    }

                    break;

                default:
                    break;
            }
        }

        return text.ToString().Trim();
    }

    private static void Break(StringBuilder text)
    {
        while (text.Length > 0 && text[^1] == ' ')
        {
            text.Length--;
        }

        if (text.Length > 0 && text[^1] != '\n')
        {
            text.Append('\n');
        }
    }

    private static void Append(StringBuilder text, string run)
    {
        foreach (var c in run)
        {
            if (!char.IsWhiteSpace(c))
            {
                text.Append(c);
            }
            else if (text.Length > 0 && text[^1] is not (' ' or '\n'))
            {
                text.Append(' ');
            }
        }
    }
}
