using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NexLink.Core
{
    public class MonitorInfoItem
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public int Left { get; set; }
        public int Top { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool IsPrimary { get; set; }
    }

    /// <summary>
    /// High-speed Windows screen capture with cursor rendering, scaling, and JPEG encoding.
    /// </summary>
    public class ScreenStreamer
    {
        private const int SRCCOPY = 0x00CC0020;
        private const int CAPTUREBLT = 0x40000000;
        private const int CURSOR_SHOWING = 0x00000001;
        private const int DI_NORMAL = 0x0003;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CURSORINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hCursor;
            public POINT ptScreenPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO
        {
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindowDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight, IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

        [DllImport("user32.dll")]
        private static extern bool GetCursorInfo(ref CURSORINFO pci);

        [DllImport("user32.dll")]
        private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, int istepIfAniCur, IntPtr hbrFlickerFreeDraw, int diFlags);

        [DllImport("user32.dll")]
        private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private readonly ImageCodecInfo _jpegCodec;
        private int _monitorIndex = 0;
        private int _quality = 62;
        private int _maxWidth = 1280;
        private int _targetFps = 24;
        private bool _paused = false;

        public ScreenStreamer()
        {
            _jpegCodec = FindJpegCodec();
        }

        public int MonitorIndex
        {
            get { return _monitorIndex; }
            set { _monitorIndex = Math.Max(0, value); }
        }

        public int Quality
        {
            get { return _quality; }
            set { _quality = Math.Max(15, Math.Min(95, value)); }
        }

        public int MaxWidth
        {
            get { return _maxWidth; }
            set { _maxWidth = Math.Max(480, Math.Min(3840, value)); }
        }

        public int TargetFps
        {
            get { return _targetFps; }
            set { _targetFps = Math.Max(5, Math.Min(60, value)); }
        }

        public bool Paused
        {
            get { return _paused; }
            set { _paused = value; }
        }

        public List<MonitorInfoItem> GetMonitors()
        {
            List<MonitorInfoItem> list = new List<MonitorInfoItem>();
            Screen[] screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                Screen s = screens[i];
                list.Add(new MonitorInfoItem
                {
                    Index = i,
                    Name = s.DeviceName,
                    Left = s.Bounds.Left,
                    Top = s.Bounds.Top,
                    Width = s.Bounds.Width,
                    Height = s.Bounds.Height,
                    IsPrimary = s.Primary
                });
            }
            if (list.Count > 1)
            {
                Rectangle v = SystemInformation.VirtualScreen;
                list.Add(new MonitorInfoItem
                {
                    Index = screens.Length,
                    Name = "ALL MONITORS",
                    Left = v.Left,
                    Top = v.Top,
                    Width = v.Width,
                    Height = v.Height,
                    IsPrimary = false
                });
            }
            return list;
        }

        public Rectangle GetActiveMonitorBounds()
        {
            Screen[] screens = Screen.AllScreens;
            if (screens.Length == 0)
            {
                return new Rectangle(0, 0, 1280, 720);
            }
            if (screens.Length > 1 && _monitorIndex == screens.Length)
            {
                return SystemInformation.VirtualScreen;
            }
            int idx = _monitorIndex;
            if (idx < 0 || idx >= screens.Length)
            {
                idx = 0;
            }
            return screens[idx].Bounds;
        }

        public byte[] CaptureJpegFrame(out int outWidth, out int outHeight)
        {
            Rectangle bounds = GetActiveMonitorBounds();
            int srcW = Math.Max(1, bounds.Width);
            int srcH = Math.Max(1, bounds.Height);

            using (Bitmap rawBmp = new Bitmap(srcW, srcH, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(rawBmp))
                {
                    IntPtr hdcDest = g.GetHdc();
                    IntPtr hDesktop = GetDesktopWindow();
                    IntPtr hdcSrc = GetWindowDC(hDesktop);
                    try
                    {
                        BitBlt(hdcDest, 0, 0, srcW, srcH, hdcSrc, bounds.Left, bounds.Top, SRCCOPY | CAPTUREBLT);
                        DrawCursorOnDc(hdcDest, bounds.Left, bounds.Top);
                    }
                    finally
                    {
                        ReleaseDC(hDesktop, hdcSrc);
                        g.ReleaseHdc(hdcDest);
                    }
                }

                int dstW = srcW;
                int dstH = srcH;
                if (srcW > _maxWidth)
                {
                    dstW = _maxWidth;
                    dstH = Math.Max(1, (int)Math.Round(srcH * ((double)_maxWidth / srcW)));
                }

                outWidth = dstW;
                outHeight = dstH;

                if (dstW == srcW && dstH == srcH)
                {
                    return EncodeJpeg(rawBmp, _quality);
                }

                using (Bitmap scaled = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb))
                {
                    using (Graphics sg = Graphics.FromImage(scaled))
                    {
                        sg.InterpolationMode = InterpolationMode.Bilinear;
                        sg.CompositingQuality = CompositingQuality.HighSpeed;
                        sg.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                        sg.DrawImage(rawBmp, 0, 0, dstW, dstH);
                    }
                    return EncodeJpeg(scaled, _quality);
                }
            }
        }

        private void DrawCursorOnDc(IntPtr hdc, int offsetX, int offsetY)
        {
            CURSORINFO pci = new CURSORINFO();
            pci.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
            if (GetCursorInfo(ref pci) && (pci.flags & CURSOR_SHOWING) != 0 && pci.hCursor != IntPtr.Zero)
            {
                int cx = pci.ptScreenPos.x - offsetX;
                int cy = pci.ptScreenPos.y - offsetY;
                ICONINFO iconInfo;
                if (GetIconInfo(pci.hCursor, out iconInfo))
                {
                    cx -= iconInfo.xHotspot;
                    cy -= iconInfo.yHotspot;
                    if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
                    if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
                }
                DrawIconEx(hdc, cx, cy, pci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
            }
        }

        private byte[] EncodeJpeg(Bitmap bmp, int quality)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                if (_jpegCodec != null)
                {
                    using (EncoderParameters ep = new EncoderParameters(1))
                    {
                        ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
                        bmp.Save(ms, _jpegCodec, ep);
                    }
                }
                else
                {
                    bmp.Save(ms, ImageFormat.Jpeg);
                }
                return ms.ToArray();
            }
        }

        private static ImageCodecInfo FindJpegCodec()
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
            {
                if (codecs[i].FormatID == ImageFormat.Jpeg.Guid)
                {
                    return codecs[i];
                }
            }
            return null;
        }
    }
}
