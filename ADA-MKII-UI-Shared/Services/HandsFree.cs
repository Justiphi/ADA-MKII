using System.Globalization;
using ADA_MKII_Core.Abstractions;
using ADA_MKII_Core.Client;
using ADA_MKII_Core.Speech;

namespace ADA_MKII_UI_Shared.Services;

/// <summary>
/// Starts hands-free listening with this user's choices. The conversation itself
/// is <see cref="HandsFreeSession"/>; this supplies what only the UI knows, which is
/// who is signed in, what they call ADA and which time zone they are in.
/// </summary>
public sealed class HandsFree(
    HandsFreeSession session,
    IHandsFreeHost host,
    VoicePreferences voice,
    TimeZoneState zone)
{
    private bool _autoStarted;

    public HandsFreeSession Session => session;

    public IHandsFreeHost Host => host;

    /// <summary>What wakes her: the account's choice, or this device's default.</summary>
    public string Phrase => voice.WakePhrase ?? host.DefaultPhrase;

    /// <summary>Resolves the time zone through the browser, so not before the first render.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await voice.LoadAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is AdaUnreachableException or AdaApiException)
        {
            // The defaults will do, and the first question will report the server.
        }

        await zone.EnsureResolvedAsync(cancellationToken);

        session.Start(new HandsFreeOptions(Phrase, CultureInfo.CurrentCulture, zone.Id));
    }

    /// <summary>
    /// Starts if this device is set to. Once only: having turned it off, the user
    /// should not find it back on after changing page.
    /// </summary>
    public async Task StartIfAutomaticAsync(CancellationToken cancellationToken)
    {
        if (_autoStarted || !session.IsSupported || !host.StartAutomatically)
        {
            return;
        }

        _autoStarted = true;
        await StartAsync(cancellationToken);
    }
}
