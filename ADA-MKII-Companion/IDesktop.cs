namespace ADA_MKII_Companion;

/// <summary>
/// The Windows calls, and nothing else. Every decision about whether to make one
/// is taken in <see cref="CommandRunner"/>, which can be tested without Windows.
/// </summary>
public interface IDesktop
{
    /// <summary>Opens a program, file, app id or web address the way double-clicking would.</summary>
    void Open(string target);

    /// <summary>Presses one of <see cref="ADA_MKII_Core.Contracts.PcMediaKeys"/>.</summary>
    void PressMediaKey(string key);

    /// <summary>
    /// Pictures the window in use, or the whole monitor it is on, as a JPEG no
    /// larger than <see cref="ADA_MKII_Core.Contracts.Picture"/> allows.
    /// </summary>
    byte[] CaptureScreen(bool windowOnly);

    void Lock();

    void Sleep();

    void Restart();

    void ShutDown();
}
