namespace ADA_MKII_Core.Web;

/// <summary>Names of the tools that reach the web, which the pipeline treats differently from the rest.</summary>
public static class WebTools
{
    public const string Search = "web_search";

    /// <summary>
    /// The one tool still offered once text from outside has been read. It is safe
    /// then because the model cannot compose an address, only repeat one; see
    /// <see cref="KnownAddresses"/>.
    /// </summary>
    public const string Read = "read_web_page";
}
