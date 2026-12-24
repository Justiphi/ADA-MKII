namespace ADA_MKII_DataManager.Setup;

/// <summary>Setup could not go on. The message is written for the person installing ADA.</summary>
public sealed class SetupException : Exception
{
    public SetupException()
    {
    }

    public SetupException(string message)
        : base(message)
    {
    }

    public SetupException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
