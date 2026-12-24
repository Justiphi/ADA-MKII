namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// Something the model should know about this moment before it answers, such as
/// what the user is looking at. Every word is paid for on every turn, so return
/// null unless it matters now.
/// </summary>
public interface ITurnGrounding
{
    Task<string?> DescribeAsync(CancellationToken cancellationToken);
}
