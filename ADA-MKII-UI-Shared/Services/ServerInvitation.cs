namespace ADA_MKII_UI_Shared.Services;

/// <summary>
/// A server address offered by a link such as
/// <c>ada://connect?address=https%3A%2F%2Fmy-pc.example.ts.net</c>, so that nobody
/// has to type one on a phone.
///
/// Any web page can open such a link, so an offer only ever fills in the sign-in
/// page. It is never saved or contacted until the user signs in with it, and it
/// changes nothing for somebody who already has.
/// </summary>
public sealed class ServerInvitation
{
    public const string Scheme = "ada";

    public const string Host = "connect";

    public Uri? Address { get; private set; }

    public event Action? Changed;

    /// <summary>Takes the address out of a link. False if it is not one ADA should offer.</summary>
    public bool TryAccept(string? link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri)
            || !uri.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase)
            || !uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var value = uri.Query.TrimStart('?')
            .Split('&')
            .Select(pair => pair.Split('=', 2))
            .FirstOrDefault(pair => pair.Length == 2 && pair[0] == "address")?[1];

        // Only https, because a password is about to be typed under it. User info
        // is refused since "https://my-server@elsewhere" reads as the wrong place.
        if (value is null
            || !Uri.TryCreate(Uri.UnescapeDataString(value), UriKind.Absolute, out var address)
            || address.Scheme != Uri.UriSchemeHttps
            || address.UserInfo.Length > 0)
        {
            return false;
        }

        Address = new Uri(address.GetLeftPart(UriPartial.Authority));
        Changed?.Invoke();
        return true;
    }
}
