using ADA_MKII_Core.Abstractions;

namespace ADA_MKII_Companion;

public sealed class CompanionServerAddress(CompanionSettingsFile settings) : IServerAddressProvider
{
    public Uri BaseAddress => new(settings.Current.Server);

    public bool CanEdit => true;

    public Task SetAsync(Uri baseAddress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);

        settings.Save(settings.Current with { Server = baseAddress.AbsoluteUri });
        return Task.CompletedTask;
    }

    /// <summary>
    /// Plain http is accepted only for a server on this same PC. Anywhere else it
    /// would expose the password, and let anyone on the network send commands here.
    /// </summary>
    public static bool IsAcceptable(string? text, out Uri address) =>
        Uri.TryCreate(text?.Trim(), UriKind.Absolute, out address!)
        && (address.Scheme == Uri.UriSchemeHttps || (address.Scheme == Uri.UriSchemeHttp && address.IsLoopback));
}
