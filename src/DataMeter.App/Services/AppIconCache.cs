using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DataMeter.App.Services;

public sealed class AppIconCache : IAppIconProvider
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiSmallIcon = 0x000000001;

    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageSource? GetIcon(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        return _cache.GetOrAdd(executablePath, static path =>
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                var shfi = new ShFileInfo();
                var result = SHGetFileInfoW(
                    path,
                    0,
                    ref shfi,
                    (uint)Marshal.SizeOf<ShFileInfo>(),
                    ShgfiIcon | ShgfiSmallIcon);

                if (result == IntPtr.Zero || shfi.IconHandle == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                        shfi.IconHandle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(16, 16));
                    bitmap.Freeze();
                    return bitmap;
                }
                finally
                {
                    DestroyIcon(shfi.IconHandle);
                }
            }
            catch
            {
                return null;
            }
        });
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string path,
        uint fileAttributes,
        ref ShFileInfo fileInfo,
        uint sizeFileInfo,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr iconHandle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr IconHandle;
        public int IconIndex;
        public uint Attributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }
}
