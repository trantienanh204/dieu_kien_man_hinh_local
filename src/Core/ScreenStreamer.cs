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

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private readonly ImageCodecInfo _jpegCodec;
        private int _monitorIndex = 0;
        private int _quality = 62;
        private int _maxWidth = 1280;
        private int _targetFps = 24;
        private bool _paused = false;
        private bool _focusActiveWindow = false;
        private ulong _lastFrameHash = 0;
        private long _skippedFrames = 0;
        private long _tileFrames = 0;
        private ulong[] _prevTileHashes = new ulong[16];
        private int _prevDstW = 0;
        private int _prevDstH = 0;

        public ScreenStreamer()
        {
            _jpegCodec = FindJpegCodec();
        }

        public long SkippedFrames { get { return _skippedFrames; } }
        public long TileFrames { get { return _tileFrames; } }
        public void InvalidateLastFrame()
        {
            _lastFrameHash = 0;
            _prevDstW = 0;
            _prevDstH = 0;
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

        public bool FocusActiveWindow
        {
            get { return _focusActiveWindow; }
            set
            {
                if (_focusActiveWindow != value)
                {
                    _focusActiveWindow = value;
                    InvalidateLastFrame();
                }
            }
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

        public Rectangle GetActiveCaptureBounds()
        {
            Rectangle mon = GetActiveMonitorBounds();
            if (!_focusActiveWindow) return mon;

            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero && !IsIconic(fg))
                {
                    RECT r;
                    int hr = DwmGetWindowAttribute(fg, 9, out r, Marshal.SizeOf(typeof(RECT)));
                    if (hr != 0)
                    {
                        if (!GetWindowRect(fg, out r)) return mon;
                    }
                    int w = r.Right - r.Left;
                    int h = r.Bottom - r.Top;
                    if (w >= 200 && h >= 150)
                    {
                        Rectangle winRect = new Rectangle(r.Left, r.Top, w, h);
                        Rectangle clipped = Rectangle.Intersect(mon, winRect);
                        if (clipped.Width >= 200 && clipped.Height >= 150)
                        {
                            return clipped;
                        }
                    }
                }
            }
            catch { }
            return mon;
        }

        public bool TryGetNormalizedCursor(out double nx, out double ny)
        {
            nx = 0.5;
            ny = 0.5;
            CURSORINFO pci = new CURSORINFO();
            pci.cbSize = Marshal.SizeOf(typeof(CURSORINFO));
            if (!GetCursorInfo(ref pci)) return false;

            Rectangle b = GetActiveCaptureBounds();
            nx = Math.Max(0.0, Math.Min(1.0, (double)(pci.ptScreenPos.x - b.Left) / Math.Max(1, b.Width - 1)));
            ny = Math.Max(0.0, Math.Min(1.0, (double)(pci.ptScreenPos.y - b.Top) / Math.Max(1, b.Height - 1)));
            return true;
        }

        public byte[] CaptureJpegFrame(out int outWidth, out int outHeight)
        {
            return CaptureJpegFrameInternal(true, out outWidth, out outHeight);
        }

        public byte[] CaptureJpegFrameIfChanged(bool forceKeyframe, out int outWidth, out int outHeight)
        {
            bool isTile;
            int tx, ty, tw, th;
            return CaptureSmartInternal(forceKeyframe, out outWidth, out outHeight, out isTile, out tx, out ty, out tw, out th);
        }

        public byte[] CaptureSmartFrame(bool forceKeyframe, out int fullW, out int fullH, out bool isTilePatch, out int tx, out int ty, out int tw, out int th)
        {
            return CaptureSmartInternal(forceKeyframe, out fullW, out fullH, out isTilePatch, out tx, out ty, out tw, out th);
        }

        private byte[] CaptureJpegFrameInternal(bool forceEncode, out int outWidth, out int outHeight)
        {
            bool isTile;
            int tx, ty, tw, th;
            return CaptureSmartInternal(forceEncode, out outWidth, out outHeight, out isTile, out tx, out ty, out tw, out th);
        }

        private byte[] CaptureSmartInternal(bool forceFull, out int outWidth, out int outHeight, out bool isTilePatch, out int tx, out int ty, out int tw, out int th)
        {
            isTilePatch = false;
            tx = ty = tw = th = 0;

            Rectangle bounds = GetActiveCaptureBounds();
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

                Bitmap targetBmp = rawBmp;
                Bitmap scaledBmp = null;
                try
                {
                    if (dstW != srcW || dstH != srcH)
                    {
                        scaledBmp = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb);
                        using (Graphics sg = Graphics.FromImage(scaledBmp))
                        {
                            sg.InterpolationMode = InterpolationMode.Bilinear;
                            sg.CompositingQuality = CompositingQuality.HighSpeed;
                            sg.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                            sg.DrawImage(rawBmp, 0, 0, dstW, dstH);
                        }
                        targetBmp = scaledBmp;
                    }

                    ulong[] curHashes = ComputeGridHashes(targetBmp, 4, 4);
                    bool canDiff = !forceFull && _prevDstW == dstW && _prevDstH == dstH;
                    if (canDiff)
                    {
                        int minC = 4, maxC = -1, minR = 4, maxR = -1;
                        int changedCells = 0;
                        for (int r = 0; r < 4; r++)
                        {
                            for (int c = 0; c < 4; c++)
                            {
                                int idx = r * 4 + c;
                                if (curHashes[idx] != _prevTileHashes[idx])
                                {
                                    changedCells++;
                                    if (c < minC) minC = c;
                                    if (c > maxC) maxC = c;
                                    if (r < minR) minR = r;
                                    if (r > maxR) maxR = r;
                                }
                            }
                        }

                        if (changedCells == 0)
                        {
                            _skippedFrames++;
                            return null;
                        }

                        int boxCells = (maxC - minC + 1) * (maxR - minR + 1);
                        if (boxCells <= 8 && dstW >= 64 && dstH >= 64)
                        {
                            _prevTileHashes = curHashes;
                            tx = (minC * dstW) / 4;
                            ty = (minR * dstH) / 4;
                            int x2 = ((maxC + 1) * dstW) / 4;
                            int y2 = ((maxR + 1) * dstH) / 4;
                            tw = Math.Max(16, Math.Min(dstW - tx, x2 - tx));
                            th = Math.Max(16, Math.Min(dstH - ty, y2 - ty));
                            isTilePatch = true;
                            _tileFrames++;
                            using (Bitmap patch = targetBmp.Clone(new Rectangle(tx, ty, tw, th), PixelFormat.Format24bppRgb))
                            {
                                return EncodeJpeg(patch, _quality);
                            }
                        }
                    }

                    _prevTileHashes = curHashes;
                    _prevDstW = dstW;
                    _prevDstH = dstH;
                    _lastFrameHash = curHashes[0];
                    return EncodeJpeg(targetBmp, _quality);
                }
                finally
                {
                    if (scaledBmp != null) scaledBmp.Dispose();
                }
            }
        }

        private static ulong[] ComputeGridHashes(Bitmap bmp, int cols, int rows)
        {
            ulong[] hashes = new ulong[cols * rows];
            for (int i = 0; i < hashes.Length; i++) hashes[i] = 14695981039346656037UL;

            BitmapData data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                int rowStep = Math.Max(1, bmp.Height / 64);
                byte[] row = new byte[stride];
                for (int y = 0; y < bmp.Height; y += rowStep)
                {
                    int gr = Math.Min(rows - 1, (y * rows) / Math.Max(1, bmp.Height));
                    IntPtr ptr = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
                    Marshal.Copy(ptr, row, 0, stride);
                    for (int x = 0; x < bmp.Width; x += 12)
                    {
                        int gc = Math.Min(cols - 1, (x * cols) / Math.Max(1, bmp.Width));
                        int bOff = x * 3;
                        if (bOff + 2 < stride)
                        {
                            ulong h = hashes[gr * cols + gc];
                            h ^= row[bOff]; h *= 1099511628211UL;
                            h ^= row[bOff + 1]; h *= 1099511628211UL;
                            h ^= row[bOff + 2]; h *= 1099511628211UL;
                            hashes[gr * cols + gc] = h;
                        }
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
            return hashes;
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
