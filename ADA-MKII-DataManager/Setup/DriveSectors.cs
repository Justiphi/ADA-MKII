using System.Globalization;
using System.Text.RegularExpressions;

namespace ADA_MKII_DataManager.Setup;

/// <summary>Reads what <c>fsutil fsinfo sectorinfo</c> prints about a drive.</summary>
public static partial class DriveSectors
{
    /// <summary>The largest physical sector size it mentions, or 0.</summary>
    public static int LargestIn(string sectorInfo) =>
        SectorLine().Matches(sectorInfo)
            .Select(match => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
            .DefaultIfEmpty()
            .Max();

    [GeneratedRegex(@"^PhysicalBytesPerSectorFor\w+\s*:\s*(\d+)", RegexOptions.Multiline)]
    private static partial Regex SectorLine();
}
