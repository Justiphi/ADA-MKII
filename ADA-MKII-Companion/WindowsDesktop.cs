using System.ComponentModel;
using System.Diagnostics;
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
    }
}
