using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// The user's day, summed up. <c>ComposedBriefingProvider</c> builds it from the
/// stores on the server; <c>HttpBriefingProvider</c> asks the server for it.
/// </summary>
public interface IBriefingProvider
{
    /// <param name="timeZoneId">
    /// The user's IANA zone, which decides what counts as today. Null means UTC.
    /// </param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task<BriefingDto> GetAsync(string? timeZoneId, CancellationToken cancellationToken);
}
