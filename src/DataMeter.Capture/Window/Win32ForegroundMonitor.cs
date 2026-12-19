using System.Runtime.InteropServices;
using System.Text;
using DataMeter.Core.Abstractions;
using DataMeter.Core.Attribution;
using DataMeter.Core.Models;

namespace DataMeter.Capture.Window;

public sealed class Win32ForegroundMonitor : IWindowTitleMonitor
{
    private readonly IClock _clock;

    public Win32ForegroundMonitor(IClock clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
    }

    public WindowTitlePrivacyMode PrivacyMode { get; set; } = WindowTitlePrivacyMode.Full;

    public WindowSample? GetForegroundWindow()
    {
        try
        {
            var hwnd = NativeGetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return null;
            }

            _ = GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
            {
                return null;
            }

            string? rawTitle = null;
            var length = GetWindowTextLengthW(hwnd);
            if (length > 0)
            {
                var buffer = new StringBuilder(length + 1);
                var copied = GetWindowTextW(hwnd, buffer, buffer.Capacity);
                if (copied > 0)
                {
                    rawTitle = buffer.ToString();
                }
            }

            var sanitized = WindowTitleSanitizer.Sanitize(rawTitle, PrivacyMode);
            return new WindowSample((int)pid, rawTitle, sanitized, _clock.UtcNow.UtcTicks);
        }
        catch
        {
            return null;
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern IntPtr NativeGetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
}
