using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace ADA_MKII_Core.Web;

/// <summary>
/// The only web addresses ADA may open during a turn: those the user gave and
/// those a search returned.
///
/// This is what stops a hostile page from getting the user's memories out. "Open
/// evil.example/?said=..." needs an address made up on the spot, and a made-up
/// address is not in here.
/// </summary>
public sealed class KnownAddresses
{
    // Not backtracking, because the text can be long and is not ours.
    private static readonly Regex Mention = new(
        @"(?:https?://)?(?:[\p{L}\p{N}-]+\.)+\p{L}{2,24}(?::[0-9]+)?(?:[/?][^\s<>""]*)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>Speech recognition sometimes writes an address out: "example dot com".</summary>
    private static readonly Regex SpokenDot = new(
        @"(\S)\s+dot\s+(\S)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private readonly Dictionary<string, Uri> _known = new(StringComparer.Ordinal);

    public void Add(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        _known.TryAdd(Key(address), address);
    }

    /// <summary>Adds every address in something the user said. Never call this with text from anywhere else.</summary>
    public void AddMentionedIn(string text)
    {
        foreach (Match match in Mention.Matches(SpokenDot.Replace(text, "$1.$2")))
        {
            if (TryParse(match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}', '\'', '*'), out var address))
            {
                Add(address);
            }
        }
    }

    /// <summary>
    /// The known address that <paramref name="text"/> repeats. What comes back is the
    /// address as it was first given, so nothing of the caller's wording is used.
    /// </summary>
    public bool TryFind(string? text, [NotNullWhen(true)] out Uri? address)
    {
        address = null;
        return TryParse(text, out var asked) && _known.TryGetValue(Key(asked), out address);
    }

    private static bool TryParse(string? text, [NotNullWhen(true)] out Uri? address)
    {
        address = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        text = text.Trim();

        return Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out address)
            && address.Scheme is "http" or "https";
    }

    /// <summary>The differences people and models make without meaning a different page.</summary>
    private static string Key(Uri address)
    {
        var host = address.IdnHost.ToLowerInvariant();

        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        var port = address.IsDefaultPort ? string.Empty : $":{address.Port}";
        return $"{host}{port}{address.AbsolutePath.TrimEnd('/')}{address.Query}";
    }
}
