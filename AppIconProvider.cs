using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Supplies the app/company logo for a process: Windows built-in components
    /// get the Microsoft logo, third-party applications use the icon embedded in
    /// their executable, and a neutral placeholder is used as a last resort.
    /// </summary>
    public static class AppIconProvider
    {
        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_SMALLICON = 0x000000001;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(
            string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly Dictionary<string, ImageSource> Cache = new();
        private static ImageSource? _microsoftLogo;
        private static ImageSource? _fallback;

        public static ImageSource GetIcon(string processName, string filePath, bool isSystem)
        {
            string key = isSystem
                ? "::system"
                : (!string.IsNullOrEmpty(filePath)
                    ? filePath.ToLowerInvariant()
                    : "name:" + processName.ToLowerInvariant());
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var cached)) return cached;
            }

            ImageSource? icon = null;
            if (isSystem)
            {
                icon = GetMicrosoftLogo();
            }
            else if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                icon = ExtractAssociatedIcon(filePath);
            }
            icon ??= GetFallback();

            lock (Cache) { Cache[key] = icon; }
            return icon;
        }

        private static ImageSource? ExtractAssociatedIcon(string filePath)
        {
            try
            {
                var info = new SHFILEINFO();
                IntPtr result = SHGetFileInfo(
                    filePath, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
                    SHGFI_ICON | SHGFI_SMALLICON);
                if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
                try
                {
                    BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
                        info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    source.Freeze();
                    return source;
                }
                finally
                {
                    DestroyIcon(info.hIcon);
                }
            }
            catch
            {
                return null;
            }
        }

        private static ImageSource GetMicrosoftLogo()
        {
            if (_microsoftLogo is not null) return _microsoftLogo;

            var group = new DrawingGroup();
            string[] colors = { "#F25022", "#7FBA00", "#00A4EF", "#FFB900" };
            var rects = new[]
            {
                new Rect(0, 0, 9, 9), new Rect(11, 0, 9, 9),
                new Rect(0, 11, 9, 9), new Rect(11, 11, 9, 9)
            };
            for (int i = 0; i < 4; i++)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
                brush.Freeze();
                var geometry = new RectangleGeometry(rects[i]);
                geometry.Freeze();
                group.Children.Add(new GeometryDrawing(brush, null, geometry));
            }
            group.Freeze();
            var image = new DrawingImage(group);
            image.Freeze();
            _microsoftLogo = image;
            return image;
        }

        private static ImageSource GetFallback()
        {
            if (_fallback is not null) return _fallback;

            var group = new DrawingGroup();
            var background = new SolidColorBrush(Color.FromRgb(0x2A, 0x3A, 0x55));
            background.Freeze();
            var accent = new SolidColorBrush(Color.FromRgb(0x5A, 0xA0, 0xFF));
            accent.Freeze();
            var rect = new RectangleGeometry(new Rect(1, 1, 18, 18), 4, 4);
            rect.Freeze();
            var dot = new EllipseGeometry(new Point(10, 10), 4, 4);
            dot.Freeze();
            group.Children.Add(new GeometryDrawing(background, null, rect));
            group.Children.Add(new GeometryDrawing(accent, null, dot));
            group.Freeze();
            var image = new DrawingImage(group);
            image.Freeze();
            _fallback = image;
            return image;
        }
    }
}
