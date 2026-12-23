using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

namespace NexLink.Core
{
    public class ReplayFrameEntry
    {
        public byte[] JpegBytes;
        public int Width;
        public int Height;
        public long TickMs;
        public long CapturedMonoMs;
    }

    public class ReplayBufferService
    {
        private readonly object _lock = new object();
        private readonly List<ReplayFrameEntry> _frames = new List<ReplayFrameEntry>();
        private long _totalBytes = 0;
        private long _maxBytes;
        private readonly int _windowMs;
        private volatile bool _enabled = true;
        private volatile bool _privacyPaused = false;
        private long _lastCaptureTick = 0;
        private int _savedCount = 0;

        public ReplayBufferService(long maxBytes, int windowSeconds)
        {
            _maxBytes = Math.Max(1024, maxBytes);
            _windowMs = Math.Max(5, windowSeconds) * 1000;
        }

        public bool Enabled { get { return _enabled && !_privacyPaused; } }
        public bool PrivacyPaused { get { return _privacyPaused; } }
        public long BufferedBytes { get { lock (_lock) { return _totalBytes; } } }
        public int BufferedFrames { get { lock (_lock) { return _frames.Count; } } }
        public int SavedCount { get { return _savedCount; } }

        private int ExportStartLocked()
        {
            int last = _frames.Count - 1, start = last;
            while (start > 0 && _frames[start - 1].Width == _frames[last].Width &&
                   _frames[start - 1].Height == _frames[last].Height) start--;
            return start;
        }

        public Dictionary<string, object> GetStatus()
        {
            lock (_lock)
            {
                PruneExpiredLocked(NowMonoMs(), 0, false);
                int start = ExportStartLocked();
                long ms = start < 0 ? 0 : _frames[_frames.Count - 1].TickMs - _frames[start].TickMs;
                return new Dictionary<string, object> {
                    { "enabled", Enabled }, { "privacyPaused", PrivacyPaused },
                    { "bufferedSeconds", Math.Round(ms / 1000.0, 1) },
                    { "bufferedFrames", _frames.Count }, { "bufferedMB", Math.Round(_totalBytes / 1048576.0, 1) },
                    { "savedCount", SavedCount }
                };
            }
        }

        public void SetMaxBytes(long maxBytes)
        {
            lock (_lock)
            {
                _maxBytes = Math.Max(1024, maxBytes);
                PruneExpiredLocked(NowMonoMs(), 0, false);
            }
        }

        public void SetEnabled(bool enabled)
        {
            _enabled = enabled;
            if (!enabled) Clear();
        }

        public void SetPrivacyMode(bool privateOn)
        {
            _privacyPaused = privateOn;
            if (privateOn) Clear();
        }

        public void Clear()
        {
            lock (_lock)
            {
                for (int i = 0; i < _frames.Count; i++)
                {
                    byte[] b = _frames[i].JpegBytes;
                    if (b != null) Array.Clear(b, 0, b.Length);
                }
                _frames.Clear();
                _totalBytes = 0;
            }
        }

        private static long NowMonoMs()
        {
            return (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency));
        }

        private void PruneExpiredLocked(long nowMonoMs, long currentTickMs, bool checkTick)
        {
            while (_frames.Count > 0)
            {
                bool monoExpired = (nowMonoMs - _frames[0].CapturedMonoMs) > _windowMs;
                bool tickExpired = checkTick && (currentTickMs >= _frames[0].TickMs) && ((currentTickMs - _frames[0].TickMs) > _windowMs);
                if (!monoExpired && !tickExpired) break;
                byte[] old = _frames[0].JpegBytes;
                if (old != null) _totalBytes -= old.Length;
                _frames.RemoveAt(0);
            }
            while (_frames.Count > 0 && _totalBytes > _maxBytes)
            {
                byte[] old = _frames[0].JpegBytes;
                if (old != null) _totalBytes -= old.Length;
                _frames.RemoveAt(0);
            }
        }

        public void PushFrame(byte[] jpegBytes, int width, int height, long tickMs)
        {
            if (!_enabled || _privacyPaused || jpegBytes == null || jpegBytes.Length < 64) return;
            if (width <= 0 || height <= 0) return;

            long nowMono = NowMonoMs();
            lock (_lock)
            {
                if (_privacyPaused || !_enabled) return;
                if (tickMs < _lastCaptureTick)
                {
                    // Rebase timestamps if a 32-bit caller clock wrapped around
                    for (int i = 0; i < _frames.Count; i++) _frames[i].TickMs = tickMs;
                    _lastCaptureTick = 0;
                }
                // Target ~10-12fps spacing in ring buffer so 30s stays light and smooth
                if (_lastCaptureTick > 0 && (tickMs - _lastCaptureTick) < 80) return;
                _lastCaptureTick = tickMs;

                byte[] copy = new byte[jpegBytes.Length];
                Buffer.BlockCopy(jpegBytes, 0, copy, 0, jpegBytes.Length);
                _frames.Add(new ReplayFrameEntry
                {
                    JpegBytes = copy,
                    Width = width,
                    Height = height,
                    TickMs = tickMs,
                    CapturedMonoMs = nowMono
                });
                _totalBytes += copy.Length;
                PruneExpiredLocked(nowMono, tickMs, true);
            }
        }

        public string SaveAviToDirectory(string outputDir, out int frameCount, out string error)
        {
            return SaveAviToDirectory(outputDir, -1, out frameCount, out error);
        }

        public string SaveAviToDirectory(string outputDir, long currentTickMs, out int frameCount, out string error)
        {
            frameCount = 0;
            error = "";
            if (_privacyPaused)
            {
                error = "Chế độ Riêng tư đang bật — Replay Buffer đang trống và tạm khóa.";
                return null;
            }

            long nowMono = NowMonoMs();
            List<ReplayFrameEntry> snapshot;
            lock (_lock)
            {
                PruneExpiredLocked(nowMono, currentTickMs, currentTickMs >= 0);
                if (_frames.Count == 0)
                {
                    error = "Chưa có khung hình nào còn hiệu lực trong bộ đệm Replay.";
                    return null;
                }
                int start = ExportStartLocked();
                snapshot = _frames.GetRange(start, _frames.Count - start);
            }

            try
            {
                Directory.CreateDirectory(outputDir);
                int seq = System.Threading.Interlocked.Increment(ref _savedCount);
                string fileName = "replay_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + seq + ".avi";
                string fullPath = Path.Combine(outputDir, fileName);
                long duration = snapshot[snapshot.Count - 1].TickMs - snapshot[0].TickMs;
                // AVI stores a rational timebase. Keep even sub-1 fps recordings in real time.
                uint interval = duration > 0 ? (uint)Math.Max(1, Math.Round(duration * 1000.0 / snapshot.Count)) : 100000;
                WriteTimedAvi(fullPath, snapshot, interval);
                frameCount = snapshot.Count;
                return fileName;
            }
            catch (Exception ex)
            {
                error = "Lỗi lưu Replay: " + ex.Message;
                return null;
            }
        }

        public static void WriteMjpegAvi(string filePath, List<ReplayFrameEntry> frames, int fps)
        {
            WriteTimedAvi(filePath, frames, (uint)Math.Max(1, 1000000 / Math.Max(1, fps)));
        }

        private static void WriteTimedAvi(string filePath, List<ReplayFrameEntry> frames, uint usPerFrame)
        {
            int width = frames[frames.Count - 1].Width;
            int height = frames[frames.Count - 1].Height;

            using (FileStream fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (BinaryWriter bw = new BinaryWriter(fs))
            {
                uint moviDataLen = 4; // "movi"
                uint maxJpg = 0;
                for (int i = 0; i < frames.Count; i++)
                {
                    uint len = (uint)frames[i].JpegBytes.Length;
                    if (len > maxJpg) maxJpg = len;
                    uint padded = (len + 1u) & ~1u;
                    moviDataLen += 8 + padded;
                }

                uint idxLen = (uint)(frames.Count * 16);
                uint hdrlListSize = 4 + (8 + 56) + (8 + 4 + (8 + 56) + (8 + 40)); // 212 bytes payload
                uint riffPayloadSize = 4 + (8 + hdrlListSize) + (8 + moviDataLen) + (8 + idxLen);

                WriteFourCc(bw, "RIFF");
                bw.Write(riffPayloadSize);
                WriteFourCc(bw, "AVI ");

                WriteFourCc(bw, "LIST");
                bw.Write(hdrlListSize);
                WriteFourCc(bw, "hdrl");

                // 'avih' (56 bytes)
                WriteFourCc(bw, "avih");
                bw.Write((uint)56);
                bw.Write(usPerFrame);
                bw.Write((uint)Math.Min(uint.MaxValue, maxJpg * 1000000.0 / usPerFrame));
                bw.Write((uint)0);
                bw.Write((uint)0x10); // AVIF_HASINDEX
                bw.Write((uint)frames.Count);
                bw.Write((uint)0);
                bw.Write((uint)1); // streams
                bw.Write(maxJpg);
                bw.Write((uint)width);
                bw.Write((uint)height);
                bw.Write((uint)0); bw.Write((uint)0); bw.Write((uint)0); bw.Write((uint)0);

                uint strlPayload = 4 + (8 + 56) + (8 + 40);
                WriteFourCc(bw, "LIST");
                bw.Write(strlPayload);
                WriteFourCc(bw, "strl");

                // 'strh' (56 bytes)
                WriteFourCc(bw, "strh");
                bw.Write((uint)56);
                WriteFourCc(bw, "vids");
                WriteFourCc(bw, "MJPG");
                bw.Write((uint)0); // flags
                bw.Write((ushort)0); // priority
                bw.Write((ushort)0); // language
                bw.Write((uint)0); // initial frames
                bw.Write(usPerFrame); // scale
                bw.Write(1000000u); // rate
                bw.Write((uint)0); // start
                bw.Write((uint)frames.Count); // length
                bw.Write(maxJpg);
                bw.Write((uint)10000); // quality
                bw.Write((uint)0); // sample size
                bw.Write((short)0); bw.Write((short)0); bw.Write((short)width); bw.Write((short)height);

                // 'strf' BITMAPINFOHEADER (40 bytes)
                WriteFourCc(bw, "strf");
                bw.Write((uint)40);
                bw.Write((uint)40);
                bw.Write(width);
                bw.Write(height);
                bw.Write((ushort)1); // planes
                bw.Write((ushort)24); // bitcount
                WriteFourCc(bw, "MJPG");
                bw.Write((uint)(width * height * 3));
                bw.Write(0); bw.Write(0); bw.Write((uint)0); bw.Write((uint)0);

                WriteFourCc(bw, "LIST");
                bw.Write(moviDataLen);
                WriteFourCc(bw, "movi");

                uint[] offsets = new uint[frames.Count];
                uint[] lengths = new uint[frames.Count];
                uint curOffset = 4; // relative to 'movi' start

                for (int i = 0; i < frames.Count; i++)
                {
                    byte[] jpg = frames[i].JpegBytes;
                    offsets[i] = curOffset;
                    lengths[i] = (uint)jpg.Length;

                    WriteFourCc(bw, "00dc");
                    bw.Write((uint)jpg.Length);
                    bw.Write(jpg);
                    if ((jpg.Length & 1) != 0) bw.Write((byte)0);

                    curOffset += 8 + (((uint)jpg.Length + 1u) & ~1u);
                }

                WriteFourCc(bw, "idx1");
                bw.Write(idxLen);
                for (int i = 0; i < frames.Count; i++)
                {
                    WriteFourCc(bw, "00dc");
                    bw.Write((uint)0x10); // AVIIF_KEYFRAME
                    bw.Write(offsets[i]);
                    bw.Write(lengths[i]);
                }
            }
        }

        private static void WriteFourCc(BinaryWriter bw, string fourcc)
        {
            byte[] b = Encoding.ASCII.GetBytes(fourcc);
            bw.Write(b, 0, 4);
        }

        public static byte[] ComposeStudioFrame(byte[] screenJpeg, byte[] camJpeg, string studioMode, bool camOnline, ImageCodecInfo jpegCodec)
        {
            string mode = (studioMode ?? "both").ToLowerInvariant();
            if (mode == "screen" && screenJpeg != null) return screenJpeg;
            if (mode == "cam" && camOnline && camJpeg != null) return camJpeg;

            try
            {
                using (Bitmap canvas = new Bitmap(1280, 720, PixelFormat.Format24bppRgb))
                using (Graphics g = Graphics.FromImage(canvas))
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.FromArgb(6, 10, 19));

                    if (mode == "cam")
                    {
                        DrawOfflineCamBanner(g, new Rectangle(340, 240, 600, 240), "Mất kết nối Camera điện thoại");
                    }
                    else if (screenJpeg != null && screenJpeg.Length > 32)
                    {
                        using (MemoryStream sms = new MemoryStream(screenJpeg))
                        using (Image sImg = Image.FromStream(sms))
                        {
                            Rectangle fit = FitRect(sImg.Width, sImg.Height, 1280, 720);
                            g.DrawImage(sImg, fit);
                        }
                    }

                    if (mode == "both")
                    {
                        Rectangle pip = new Rectangle(940, 470, 316, 226);
                        using (SolidBrush br = new SolidBrush(Color.FromArgb(220, 8, 13, 24)))
                        {
                            g.FillRectangle(br, pip);
                        }
                        if (camOnline && camJpeg != null && camJpeg.Length > 32)
                        {
                            using (MemoryStream cms = new MemoryStream(camJpeg))
                            using (Image cImg = Image.FromStream(cms))
                            {
                                Rectangle camFit = FitRect(cImg.Width, cImg.Height, pip.Width - 4, pip.Height - 4);
                                camFit.Offset(pip.X + 2, pip.Y + 2);
                                g.DrawImage(cImg, camFit);
                            }
                        }
                        else
                        {
                            DrawOfflineCamBanner(g, pip, "Camera mất kết nối");
                        }
                        using (Pen borderPen = new Pen(Color.FromArgb(0, 229, 255), 3))
                        {
                            g.DrawRectangle(borderPen, pip);
                        }
                    }

                    using (MemoryStream outMs = new MemoryStream(65536))
                    {
                        if (jpegCodec != null)
                        {
                            using (EncoderParameters ep = new EncoderParameters(1))
                            {
                                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 72L);
                                canvas.Save(outMs, jpegCodec, ep);
                            }
                        }
                        else
                        {
                            canvas.Save(outMs, ImageFormat.Jpeg);
                        }
                        return outMs.ToArray();
                    }
                }
            }
            catch
            {
                return screenJpeg ?? camJpeg;
            }
        }

        private static void DrawOfflineCamBanner(Graphics g, Rectangle box, string text)
        {
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(24, 32, 48)))
            using (SolidBrush fg = new SolidBrush(Color.FromArgb(252, 165, 165)))
            using (Font f = new Font("Segoe UI", 13, FontStyle.Bold))
            {
                g.FillRectangle(bg, box);
                StringFormat sf = new StringFormat();
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(text, f, fg, box, sf);
            }
        }

        private static Rectangle FitRect(int srcW, int srcH, int maxW, int maxH)
        {
            if (srcW <= 0 || srcH <= 0) return new Rectangle(0, 0, maxW, maxH);
            double scale = Math.Min((double)maxW / srcW, (double)maxH / srcH);
            int w = Math.Max(1, (int)Math.Round(srcW * scale));
            int h = Math.Max(1, (int)Math.Round(srcH * scale));
            return new Rectangle((maxW - w) / 2, (maxH - h) / 2, w, h);
        }
    }
}
