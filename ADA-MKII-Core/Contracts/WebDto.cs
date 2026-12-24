namespace ADA_MKII_Core.Contracts;

/// <summary>A page ADA consulted, shown beside her answer so that it can be checked.</summary>
/// <param name="Url">Always http or https.</param>
public sealed record WebSource(string Title, string Url);

/// <param name="Text">What to look for, as typed into any search engine.</param>
public sealed record WebSearchQuery(string Text, WebFreshness Freshness = WebFreshness.Any);

/// <summary>How recent results must be.</summary>
public enum WebFreshness
{
    Any,
    Day,
    Week,
    Month,
    Year,
}

/// <param name="Snippet">Plain text. Written by whoever owns the page, so never to be trusted.</param>
public sealed record WebSearchResult(string Title, Uri Url, string Snippet, DateTimeOffset? Published);

/// <param name="Text">Plain text. Written by whoever owns the page, so never to be trusted.</param>
/// <param name="IsCut">There was more than would fit.</param>
public sealed record WebPage(string Title, Uri Url, string Text, bool IsCut);
