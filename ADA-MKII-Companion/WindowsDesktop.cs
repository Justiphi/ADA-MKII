using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ADA_MKII_Core.Contracts;
using Microsoft.Win32;

namespace ADA_MKII_Companion;

/// <summary>An installed app as Windows lists it.</summary>
public sealed record InstalledApp(string Name, string Target);

public sealed class WindowsDesktop : IDesktop
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "ADA Companion";

    /// <summary>Windows moves the volume 2 percent per press.</summary>
    private const int VolumePresses = 5;

    private const uint KeyUp = 0x0002;

    /// <summary>Less than this either way is the taskbar or similar, not what anyone means by their window.</summary>
    private const int SmallestWindow = 100;

    public void Open(string target)
    {
        using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    public void PressMediaKey(string key)
    {
        var (code, presses) = key switch
        {
            PcMediaKeys.PlayPause => (Keys.MediaPlayPause, 1),
            PcMediaKeys.Next => (Keys.MediaNextTrack, 1),
            PcMediaKeys.Previous => (Keys.MediaPreviousTrack, 1),
            PcMediaKeys.Stop => (Keys.MediaStop, 1),
            PcMediaKeys.VolumeUp => (Keys.VolumeUp, VolumePresses),
            PcMediaKeys.VolumeDown => (Keys.VolumeDown, VolumePresses),
            PcMediaKeys.Mute => (Keys.VolumeMute, 1),
            _ => throw new InvalidOperationException($"No such media key: {key}"),
        };

        for (var i = 0; i < presses; i++)
        {
            NativeMethods.KeybdEvent((byte)code, 0, 0, 0);
            NativeMethods.KeybdEvent((byte)code, 0, KeyUp, 0);
        }
    }

    public byte[] CaptureScreen(bool windowOnly)
    {
        // Behind a lock screen or a Windows password prompt there is nothing that
        // may be pictured, and trying gives a black picture rather than an error.
        var desktop = NativeMethods.OpenInputDesktop(0, false, NativeMethods.DesktopReadObjects);

        if (desktop == 0)
        {
            throw new InvalidOperationException("the PC is locked, or is showing a Windows password prompt.");
        }

        NativeMethods.CloseDesktop(desktop);

        var window = NativeMethods.GetForegroundWindow();
        var area = windowOnly ? VisiblePartOf(window) : Rectangle.Empty;

        if (area.IsEmpty)
        {
            area = (window == 0 ? Screen.PrimaryScreen! : Screen.FromHandle(window)).Bounds;
        }

        using var full = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);

        using (var graphics = Graphics.FromImage(full))
        {
            graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        }

        var scale = Math.Min(1.0, (double)Picture.MaxEdge / Math.Max(area.Width, area.Height));

        if (scale == 1.0)
        {
            return Encode(full);
        }

        using var smaller = new Bitmap(
            Math.Max(1, (int)(area.Width * scale)),
            Math.Max(1, (int)(area.Height * scale)),
            PixelFormat.Format24bppRgb);

        using (var graphics = Graphics.FromImage(smaller))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.DrawImage(full, 0, 0, smaller.Width, smaller.Height);
        }

        return Encode(smaller);
    }

    /// <summary>The window without its invisible border, clipped to the monitors. Empty if there is none worth picturing.</summary>
    private static Rectangle VisiblePartOf(nint window)
    {
        if (window == 0
            || NativeMethods.DwmGetWindowAttribute(
                window, NativeMethods.ExtendedFrameBounds, out var edges, Marshal.SizeOf<NativeMethods.Edges>()) != 0)
        {
            return Rectangle.Empty;
        }

        var bounds = Rectangle.FromLTRB(edges.Left, edges.Top, edges.Right, edges.Bottom);
        bounds.Intersect(SystemInformation.VirtualScreen);
        return bounds is { Width: >= SmallestWindow, Height: >= SmallestWindow } ? bounds : Rectangle.Empty;
    }

    /// <summary>Quality is kept high enough for small text, and drops only if the result would be refused.</summary>
    private static byte[] Encode(Bitmap image)
    {
        var jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

        foreach (var quality in (long[])[88, 65, 40])
        {
            using var settings = new EncoderParameters(1);
            settings.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);

            using var stream = new MemoryStream();
            image.Save(stream, jpeg, settings);

            if (stream.Length <= Picture.MaxBytes)
            {
                return stream.ToArray();
            }
        }

        throw new InvalidOperationException("the picture came out too large to send.");
    }

    public void Lock()
    {
        if (!NativeMethods.LockWorkStation())
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
    }

    public void Sleep() => Application.SetSuspendState(PowerState.Suspend, force: false, disableWakeEvent: false);

    // No delay is given on purpose: with a delay, Windows also forces apps to
    // close, which throws away unsaved work.
    public void Restart() => Shutdown("/r");

    public void ShutDown() => Shutdown("/s");

    /// <summary>
    /// Everything in the Start menu's app list, Store apps included. Empty if
    /// Windows will not provide it, in which case programs can still be added by hand.
    /// </summary>
    public static IReadOnlyList<InstalledApp> ListInstalledApps()
    {
        if (Type.GetTypeFromProgID("Shell.Application") is not { } type)
        {
            return [];
        }

        var apps = new List<InstalledApp>();

        try
        {
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic? folder = shell.NameSpace("shell:AppsFolder");

            if (folder is null)
            {
                return [];
            }

            foreach (var item in folder.Items())
            {
                apps.Add(new InstalledApp((string)item.Name, $@"shell:AppsFolder\{(string)item.Path}"));
            }
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return apps;
        }

        return apps;
    }

    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is not null;
        }

        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);

            if (value)
            {
                key.SetValue(RunValue, $"\"{Environment.ProcessPath}\"");
            }
            else
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
            }
        }
    }

    private static void Shutdown(string action)
    {
        var tool = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
        using var process = Process.Start(new ProcessStartInfo(tool, [action, "/t", "0"]) { CreateNoWindow = true });
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll", EntryPoint = "keybd_event")]
        public static extern void KeybdEvent(byte key, byte scan, uint flags, nuint extra);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool LockWorkStation();

        public const uint DesktopReadObjects = 0x0001;

        /// <summary>DWMWA_EXTENDED_FRAME_BOUNDS.</summary>
        public const int ExtendedFrameBounds = 9;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseDesktop(nint desktop);

        [DllImport("user32.dll")]
        public static extern nint GetForegroundWindow();

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(nint window, int attribute, out Edges value, int size);

        [StructLayout(LayoutKind.Sequential)]
        public struct Edges
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }
    }
}
