using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace NexLink.Core
{
    /// <summary>
    /// Lightweight frame-to-frame luminance motion detector for Security Cam mode on Phone -> PC stream.
    /// </summary>
    public class MotionDetector
    {
        private byte[] _prevGrid;
        private readonly object _lock = new object();

        public double ProcessJpegAndScore(byte[] jpegBytes)
        {
            if (jpegBytes == null || jpegBytes.Length < 64) return 0;
            try
            {
                using (MemoryStream ms = new MemoryStream(jpegBytes))
                using (Bitmap src = new Bitmap(ms))
                using (Bitmap thumb = new Bitmap(24, 18, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(thumb))
                    {
                        g.DrawImage(src, 0, 0, 24, 18);
                    }
                    byte[] grid = SampleLumaGrid(thumb);
                    lock (_lock)
                    {
                        if (_prevGrid == null || _prevGrid.Length != grid.Length)
                        {
                            _prevGrid = grid;
                            return 0;
                        }
                        int changed = 0;
                        for (int i = 0; i < grid.Length; i++)
                        {
                            if (Math.Abs((int)grid[i] - (int)_prevGrid[i]) > 22)
                            {
                                changed++;
                            }
                        }
                        _prevGrid = grid;
                        return Math.Round((double)changed / grid.Length, 3);
                    }
                }
            }
            catch
            {
                return 0;
            }
        }

        public void Reset()
        {
            lock (_lock) { _prevGrid = null; }
        }

        private static byte[] SampleLumaGrid(Bitmap thumb)
        {
            int w = thumb.Width;
            int h = thumb.Height;
            byte[] grid = new byte[w * h];
            BitmapData data = thumb.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride = Math.Abs(data.Stride);
                byte[] row = new byte[stride];
                for (int y = 0; y < h; y++)
                {
                    IntPtr ptr = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
                    Marshal.Copy(ptr, row, 0, stride);
                    for (int x = 0; x < w; x++)
                    {
                        int off = x * 3;
                        int b = row[off];
                        int g = row[off + 1];
                        int r = row[off + 2];
                        grid[y * w + x] = (byte)((r * 30 + g * 59 + b * 11) / 100);
                    }
                }
            }
            finally
            {
                thumb.UnlockBits(data);
            }
            return grid;
        }
    }
}
