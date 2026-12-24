namespace ADA_MKII_Core.Abstractions;

/// <summary>
/// The model was sent a picture and would not take it, almost always because it
/// only reads text. <see cref="Exception.Message"/> is written to be shown to the user.
/// </summary>
public sealed class PictureRefusedException : Exception
{
    public PictureRefusedException()
    {
    }

    public PictureRefusedException(string message)
        : base(message)
    {
    }

    public PictureRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
