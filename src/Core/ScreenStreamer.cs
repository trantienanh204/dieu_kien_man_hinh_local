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

    public class ScreenStreamer : IDisposable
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

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        private const uint PW_RENDERFULLCONTENT = 0x00000002;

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

        private readonly object _capLock = new object();
        private readonly ImageCodecInfo _jpegCodec;
        private int _monitorIndex = 0;
        private int _quality = 76;
        private int _maxWidth = 1920;
        private int _targetFps = 30;
        private bool _paused = false;
        private bool _focusActiveWindow = false;
        private bool _pinWindowEnabled = false;
        private IntPtr _pinnedWindowHwnd = IntPtr.Zero;
        private ulong _lastFrameHash = 0;
        private long _skippedFrames = 0;
        private long _tileFrames = 0;
        private const int GRID_COLS = 8;
        private const int GRID_ROWS = 8;
        private ulong[] _prevTileHashes = new ulong[GRID_COLS * GRID_ROWS];
        private int _prevDstW = 0;
        private int _prevDstH = 0;
        private Bitmap _rawBmp;
        private Bitmap _scaledBmp;
        private MemoryStream _encodeStream;
        private byte[] _hashRowBuf;
        private ulong[] _hashWords;
        private int _motionStreak = 0;
        private bool _needsSharpSettle = false;
        private int _congestionLevel = 0;
        private long _congestionUntilTick = 0;
        private byte[] _lastFullJpegCache;
        private int _lastFullJpegW = 0;
        private int _lastFullJpegH = 0;
        private DateTime _lastFullJpegUtc = DateTime.MinValue;
        private bool _hasTargetBmp = false;
        private int _targetBmpW = 0;
        private int _targetBmpH = 0;
        private DateTime _targetBmpUtc = DateTime.MinValue;

        public bool AdjustingQuality { get { return _congestionLevel > 0; } }

        public void ReportSendLatencyMs(long sendMs, long now)
        {
            if (sendMs > 32)
            {
                _congestionLevel = Math.Min(3, _congestionLevel + 1);
                _congestionUntilTick = now + 3500;
            }
            else if (now > _congestionUntilTick && _congestionLevel > 0)
            {
                _congestionLevel--;
                _congestionUntilTick = now + 1200;
            }
        }

        public ScreenStreamer()
        {
            _jpegCodec = FindJpegCodec();
        }

        public long SkippedFrames { get { return _skippedFrames; } }
        public long TileFrames { get { return _tileFrames; } }
        public ImageCodecInfo JpegCodec { get { return _jpegCodec; } }
        public void InvalidateLastFrame()
        {
            _lastFrameHash = 0;
            _prevDstW = 0;
            _prevDstH = 0;
            _lastFullJpegCache = null;
            _hasTargetBmp = false;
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

        public bool PinWindowEnabled
        {
            get { return _pinWindowEnabled; }
            set
            {
                if (_pinWindowEnabled != value)
                {
                    _pinWindowEnabled = value;
                    InvalidateLastFrame();
                }
            }
        }

        public long PinnedWindowHwndLong
        {
            get { return _pinnedWindowHwnd.ToInt64(); }
            set
            {
                IntPtr next = new IntPtr(value);
                if (_pinnedWindowHwnd != next)
                {
                    _pinnedWindowHwnd = next;
                    InvalidateLastFrame();
                }
            }
        }

        public IntPtr PinnedWindowHwnd
        {
            get { return _pinnedWindowHwnd; }
            set
            {
                if (_pinnedWindowHwnd != value)
                {
                    _pinnedWindowHwnd = value;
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
            if (_pinWindowEnabled && _pinnedWindowHwnd != IntPtr.Zero && IsWindow(_pinnedWindowHwnd) && !IsIconic(_pinnedWindowHwnd))
            {
                try
                {
                    RECT pr;
                    if (GetWindowRect(_pinnedWindowHwnd, out pr) && (pr.Right - pr.Left) >= 120 && (pr.Bottom - pr.Top) >= 80)
                    {
                        return new Rectangle(pr.Left, pr.Top, pr.Right - pr.Left, pr.Bottom - pr.Top);
                    }
                }
                catch { }
            }
            if (_pinWindowEnabled) return Rectangle.Empty;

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
            if (b.IsEmpty) return false;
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
            lock (_capLock)
            {
                isTilePatch = false;
                tx = ty = tw = th = 0;

                Rectangle bounds = GetActiveCaptureBounds();
                bool capturingPin = _pinWindowEnabled;
                int srcW = Math.Max(1, bounds.Width);
                int srcH = Math.Max(1, bounds.Height);
                bool pinPlaceholder = false;
                string pinMsg = "Cua so da ghim dang thu nho.\nMo lai tren Laptop hoac bam Cuu ho.";

                if (capturingPin)
                {
                    if (_pinnedWindowHwnd == IntPtr.Zero || !IsWindow(_pinnedWindowHwnd))
                    {
                        pinPlaceholder = true;
                        srcW = 800;
                        srcH = 450;
                        pinMsg = "Cua so da ghim da dong.\nHay chon cua so moi hoac tat che do Ghim.";
                    }
                    else if (IsIconic(_pinnedWindowHwnd))
                    {
                        pinPlaceholder = true;
                        srcW = 800;
                        srcH = 450;
                    }
                    else
                    {
                        RECT pr;
                        if (GetWindowRect(_pinnedWindowHwnd, out pr) && (pr.Right - pr.Left) >= 120 && (pr.Bottom - pr.Top) >= 80)
                        {
                            srcW = pr.Right - pr.Left;
                            srcH = pr.Bottom - pr.Top;
                        }
                        else
                        {
                            pinPlaceholder = true;
                            srcW = 800;
                            srcH = 450;
                            pinMsg = "Cua so da ghim qua nho hoac da an.\nHay chon cua so moi tren Laptop.";
                        }
                    }
                }

                if (_rawBmp == null || _rawBmp.Width != srcW || _rawBmp.Height != srcH)
                {
                    if (_rawBmp != null) _rawBmp.Dispose();
                    _rawBmp = new Bitmap(srcW, srcH, PixelFormat.Format24bppRgb);
                }

                using (Graphics g = Graphics.FromImage(_rawBmp))
                {
                    if (capturingPin && pinPlaceholder)
                    {
                        g.Clear(Color.FromArgb(12, 18, 32));
                        using (Font f = new Font("Segoe UI", 18f, FontStyle.Bold))
                        using (Brush b = new SolidBrush(Color.FromArgb(226, 232, 240)))
                        using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        {
                            g.DrawString(pinMsg, f, b, new RectangleF(24, 24, srcW - 48, srcH - 48), sf);
                        }
                    }
                    else if (capturingPin)
                    {
                        g.Clear(Color.FromArgb(6, 9, 17));
                        IntPtr hdcDest = g.GetHdc();
                        try
                        {
                            if (!PrintWindow(_pinnedWindowHwnd, hdcDest, PW_RENDERFULLCONTENT))
                            {
                                PrintWindow(_pinnedWindowHwnd, hdcDest, 0);
                            }
                        }
                        finally
                        {
                            g.ReleaseHdc(hdcDest);
                        }
                    }
                    else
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
                }

                int effectiveMaxW = _maxWidth;
                if (_congestionLevel >= 2 && effectiveMaxW > 1280)
                {
                    effectiveMaxW = 1280;
                }

                int dstW = srcW;
                int dstH = srcH;
                if (srcW > effectiveMaxW)
                {
                    dstW = effectiveMaxW;
                    dstH = Math.Max(1, (int)Math.Round(srcH * ((double)effectiveMaxW / srcW)));
                }
                outWidth = dstW;
                outHeight = dstH;

                Bitmap targetBmp = _rawBmp;
                if (dstW != srcW || dstH != srcH)
                {
                    if (_scaledBmp == null || _scaledBmp.Width != dstW || _scaledBmp.Height != dstH)
                    {
                        if (_scaledBmp != null) _scaledBmp.Dispose();
                        _scaledBmp = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb);
                    }
                    using (Graphics sg = Graphics.FromImage(_scaledBmp))
                    {
                        sg.InterpolationMode = InterpolationMode.Bilinear;
                        sg.CompositingQuality = CompositingQuality.HighSpeed;
                        sg.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                        sg.DrawImage(_rawBmp, 0, 0, dstW, dstH);
                    }
                    targetBmp = _scaledBmp;
                }
                _hasTargetBmp = targetBmp != null;
                _targetBmpW = dstW;
                _targetBmpH = dstH;
                _targetBmpUtc = DateTime.UtcNow;

                ulong[] curHashes = ComputeGridHashes(targetBmp, GRID_COLS, GRID_ROWS);
                bool canDiff = !forceFull && _prevDstW == dstW && _prevDstH == dstH;
                if (canDiff)
                {
                    int minC = GRID_COLS, maxC = -1, minR = GRID_ROWS, maxR = -1;
                    int changedCells = 0;
                    for (int r = 0; r < GRID_ROWS; r++)
                    {
                        for (int c = 0; c < GRID_COLS; c++)
                        {
                            int idx = r * GRID_COLS + c;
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
                        if (_needsSharpSettle && _congestionLevel == 0)
                        {
                            _needsSharpSettle = false;
                            _motionStreak = 0;
                            _prevTileHashes = curHashes;
                            byte[] settled = EncodeJpeg(targetBmp, _quality);
                            UpdateFullCache(settled, dstW, dstH);
                            return settled;
                        }
                        _motionStreak = Math.Max(0, _motionStreak - 3);
                        _skippedFrames++;
                        return null;
                    }

                    int boxCells = (maxC - minC + 1) * (maxR - minR + 1);
                    if (boxCells >= 20) _motionStreak = Math.Min(60, _motionStreak + 1);
                    else _motionStreak = Math.Max(0, _motionStreak - 1);

                    int tileQuality = _quality;
                    if (_motionStreak >= 3) { tileQuality = Math.Min(tileQuality, 48); _needsSharpSettle = true; }
                    if (_congestionLevel >= 1) { tileQuality = Math.Min(tileQuality, 38); _needsSharpSettle = true; }

                    if (boxCells <= (GRID_COLS * GRID_ROWS) / 2 && dstW >= 64 && dstH >= 64)
                    {
                        _prevTileHashes = curHashes;
                        tx = (minC * dstW) / GRID_COLS;
                        ty = (minR * dstH) / GRID_ROWS;
                        int x2 = ((maxC + 1) * dstW) / GRID_COLS;
                        int y2 = ((maxR + 1) * dstH) / GRID_ROWS;
                        tw = x2 - tx;
                        th = y2 - ty;
                        isTilePatch = true;
                        _tileFrames++;
                        using (Bitmap patch = targetBmp.Clone(new Rectangle(tx, ty, tw, th), PixelFormat.Format24bppRgb))
                        {
                            return EncodeJpeg(patch, tileQuality);
                        }
                    }
                }
                else
                {
                    _motionStreak = Math.Min(60, _motionStreak + 1);
                }

                int fullQuality = _quality;
                if (_motionStreak >= 3 && !forceFull) { fullQuality = Math.Min(fullQuality, 46); _needsSharpSettle = true; }
                if (_congestionLevel >= 1) { fullQuality = Math.Min(fullQuality, 38); _needsSharpSettle = true; }

                _prevTileHashes = curHashes;
                _prevDstW = dstW;
                _prevDstH = dstH;
                _lastFrameHash = curHashes[0];
                byte[] fullJpg = EncodeJpeg(targetBmp, fullQuality);
                UpdateFullCache(fullJpg, dstW, dstH);
                return fullJpg;
            }
        }

        private void UpdateFullCache(byte[] jpeg, int w, int h)
        {
            _lastFullJpegCache = jpeg;
            _lastFullJpegW = w;
            _lastFullJpegH = h;
            _lastFullJpegUtc = DateTime.UtcNow;
        }

        public byte[] EncodeLastCapturedFullJpeg(out int outWidth, out int outHeight)
        {
            lock (_capLock)
            {
                if (_lastFullJpegCache != null && (DateTime.UtcNow - _lastFullJpegUtc).TotalMilliseconds <= 55)
                {
                    outWidth = _lastFullJpegW;
                    outHeight = _lastFullJpegH;
                    return _lastFullJpegCache;
                }
                if (_hasTargetBmp && (DateTime.UtcNow - _targetBmpUtc).TotalMilliseconds <= 300)
                {
                    Bitmap target = (_scaledBmp != null && _rawBmp != null && _targetBmpW != _rawBmp.Width) ? _scaledBmp : _rawBmp;
                    if (target != null && target.Width == _targetBmpW && target.Height == _targetBmpH)
                    {
                        outWidth = _targetBmpW;
                        outHeight = _targetBmpH;
                        byte[] jpg = EncodeJpeg(target, _quality);
                        UpdateFullCache(jpg, outWidth, outHeight);
                        return jpg;
                    }
                }
            }
            return CaptureJpegFrame(out outWidth, out outHeight);
        }

        public byte[] GetCachedOrFreshFullJpeg(int maxAgeMs, out int outWidth, out int outHeight)
        {
            lock (_capLock)
            {
                if (_lastFullJpegCache != null && (DateTime.UtcNow - _lastFullJpegUtc).TotalMilliseconds <= maxAgeMs)
                {
                    outWidth = _lastFullJpegW;
                    outHeight = _lastFullJpegH;
                    return _lastFullJpegCache;
                }
            }
            return EncodeLastCapturedFullJpeg(out outWidth, out outHeight);
        }

        public void Dispose()
        {
            lock (_capLock)
            {
                _hasTargetBmp = false;
                _lastFullJpegCache = null;
                if (_scaledBmp != null) { _scaledBmp.Dispose(); _scaledBmp = null; }
                if (_rawBmp != null) { _rawBmp.Dispose(); _rawBmp = null; }
                if (_encodeStream != null) { _encodeStream.Dispose(); _encodeStream = null; }
            }
        }

        private ulong[] ComputeGridHashes(Bitmap bmp, int cols, int rows)
        {
            ulong[] hashes = new ulong[cols * rows];
            for (int i = 0; i < hashes.Length; i++) hashes[i] = 14695981039346656037UL;

            int width = bmp.Width, height = bmp.Height;
            BitmapData data = bmp.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                if (_hashRowBuf == null || _hashRowBuf.Length < stride)
                {
                    _hashRowBuf = new byte[stride];
                    _hashWords = new ulong[(stride + 7) / 8];
                }
                for (int y = 0; y < height; y++)
                {
                    // Match the integer boundaries used to crop each outgoing patch.
                    int gr = ((y + 1) * rows - 1) / height;
                    IntPtr ptr = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
                    Marshal.Copy(ptr, _hashRowBuf, 0, stride);
                    Buffer.BlockCopy(_hashRowBuf, 0, _hashWords, 0, stride);
                    for (int gc = 0; gc < cols; gc++)
                    {
                        int begin = (gc * width / cols) * 3;
                        int end = ((gc + 1) * width / cols) * 3;
                        int idx = gr * cols + gc;
                        ulong h = hashes[idx];
                        int pos = begin;
                        for (; pos < end && (pos & 7) != 0; pos++)
                            h = (h ^ _hashRowBuf[pos]) * 1099511628211UL;
                        for (; pos + 8 <= end; pos += 8)
                            h = (h ^ _hashWords[pos / 8]) * 1099511628211UL;
                        for (; pos < end; pos++)
                            h = (h ^ _hashRowBuf[pos]) * 1099511628211UL;
                        hashes[idx] = h;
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
            if (_encodeStream == null) _encodeStream = new MemoryStream(65536);
            _encodeStream.Position = 0;
            _encodeStream.SetLength(0);
            if (_jpegCodec != null)
            {
                using (EncoderParameters ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
                    bmp.Save(_encodeStream, _jpegCodec, ep);
                }
            }
            else
            {
                bmp.Save(_encodeStream, ImageFormat.Jpeg);
            }
            return _encodeStream.ToArray();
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
