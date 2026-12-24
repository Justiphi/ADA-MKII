namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// The web could not be searched or read. The message is shown to the model and
/// may be repeated to the user, so it never quotes anything a web page said.
/// </summary>
public sealed class WebUnavailableException : Exception
{
    public WebUnavailableException()
    {
    }

    public WebUnavailableException(string message)
        : base(message)
    {
    }

    public WebUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
