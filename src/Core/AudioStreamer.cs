using System;
using System.Runtime.InteropServices;

namespace NexLink.Core
{
    /// <summary>
    /// Zero-dependency WASAPI Loopback audio capturer converting Windows mix output to PCM16.
    /// </summary>
    public class AudioStreamer : IDisposable
    {
        private const int eRender = 0;
        private const int eConsole = 0;
        private const int CLSCTX_ALL = 23;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr pClient);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr pClient);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig] int GetState(out int pdwState);
        }

        [ComImport]
        [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig] int Initialize(int ShareMode, int StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
            [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
            [PreserveSig] int GetStreamLatency(out long phnsLatency);
            [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
            [PreserveSig] int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
            [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
            [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr eventHandle);
            [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport]
        [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out int pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
            [PreserveSig] int ReleaseBuffer(uint NumFramesRead);
            [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }

        private IAudioClient _audioClient;
        private IAudioCaptureClient _captureClient;
        private int _sampleRate = 48000;
        private int _srcChannels = 2;
        private int _outChannels = 2;
        private int _bitsPerSample = 32;
        private int _blockAlign = 8;
        private bool _isFloat = true;
        private bool _initialized = false;

        public int SampleRate { get { return _sampleRate; } }
        public int Channels { get { return _outChannels; } }
        public bool IsInitialized { get { return _initialized; } }

        public bool TryStart(out string error)
        {
            error = "";
            if (_initialized) return true;
            try
            {
                IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDevice device;
                int hr = enumerator.GetDefaultAudioEndpoint(eRender, eConsole, out device);
                if (hr != 0 || device == null)
                {
                    error = "No default audio playback device found (hr=" + hr + ")";
                    return false;
                }

                Guid iidAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
                object acObj;
                hr = device.Activate(ref iidAudioClient, CLSCTX_ALL, IntPtr.Zero, out acObj);
                if (hr != 0 || acObj == null)
                {
                    error = "Failed to activate IAudioClient (hr=" + hr + ")";
                    return false;
                }
                _audioClient = (IAudioClient)acObj;

                IntPtr pMixFmt = IntPtr.Zero;
                hr = _audioClient.GetMixFormat(out pMixFmt);
                if (hr != 0 || pMixFmt == IntPtr.Zero)
                {
                    error = "GetMixFormat failed (hr=" + hr + ")";
                    return false;
                }

                try
                {
                    ParseWaveFormat(pMixFmt);
                    // 100ms buffer (1,000,000 * 100ns units)
                    hr = _audioClient.Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_LOOPBACK, 1000000, 0, pMixFmt, IntPtr.Zero);
                    if (hr != 0)
                    {
                        error = "AudioClient.Initialize failed (hr=" + hr + ")";
                        return false;
                    }
                }
                finally
                {
                    Marshal.FreeCoTaskMem(pMixFmt);
                }

                Guid iidCapture = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
                object capObj;
                hr = _audioClient.GetService(ref iidCapture, out capObj);
                if (hr != 0 || capObj == null)
                {
                    error = "GetService(IAudioCaptureClient) failed (hr=" + hr + ")";
                    return false;
                }
                _captureClient = (IAudioCaptureClient)capObj;

                hr = _audioClient.Start();
                if (hr != 0)
                {
                    error = "AudioClient.Start failed (hr=" + hr + ")";
                    return false;
                }

                _initialized = true;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                Dispose();
                return false;
            }
        }

        private void ParseWaveFormat(IntPtr pFmt)
        {
            ushort tag = (ushort)Marshal.ReadInt16(pFmt, 0);
            _srcChannels = Math.Max(1, (int)(ushort)Marshal.ReadInt16(pFmt, 2));
            _outChannels = _srcChannels >= 2 ? 2 : 1;
            _sampleRate = Marshal.ReadInt32(pFmt, 4);
            _blockAlign = Math.Max(1, (int)(ushort)Marshal.ReadInt16(pFmt, 12));
            _bitsPerSample = (int)(ushort)Marshal.ReadInt16(pFmt, 14);

            _isFloat = (tag == 3);
            if (tag == 0xFFFE)
            {
                int subData1 = Marshal.ReadInt32(pFmt, 24);
                _isFloat = (subData1 == 3);
            }
            if (_isFloat ? _bitsPerSample != 32 : (_bitsPerSample != 16 && _bitsPerSample != 24 && _bitsPerSample != 32))
                throw new NotSupportedException("Unsupported audio sample format.");
        }

        public byte[] ReadAvailablePcm16(out bool hasSound)
        {
            hasSound = false;
            if (!_initialized || _captureClient == null) return null;

            uint packetSize;
            if (_captureClient.GetNextPacketSize(out packetSize) != 0)
            {
                Dispose();
                return null;
            }
            if (packetSize == 0)
            {
                return null;
            }

            using (System.IO.MemoryStream ms = new System.IO.MemoryStream())
            {
                while (packetSize > 0)
                {
                    IntPtr pData;
                    uint numFrames;
                    int flags;
                    ulong devPos, qpcPos;
                    int hr = _captureClient.GetBuffer(out pData, out numFrames, out flags, out devPos, out qpcPos);
                    if (hr != 0) break;

                    try
                    {
                        bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || pData == IntPtr.Zero;
                        if (numFrames > 0 && !silent)
                        {
                            bool audible;
                            byte[] chunk = ConvertFramesToPcm16(pData, (int)numFrames, out audible);
                            hasSound |= audible;
                            if (chunk != null && chunk.Length > 0)
                            {
                                ms.Write(chunk, 0, chunk.Length);
                            }
                        }
                    }
                    finally
                    {
                        _captureClient.ReleaseBuffer(numFrames);
                    }

                    if (_captureClient.GetNextPacketSize(out packetSize) != 0)
                    {
                        Dispose();
                        break;
                    }
                }

                byte[] result = ms.ToArray();
                return result.Length > 0 ? result : null;
            }
        }

        private byte[] ConvertFramesToPcm16(IntPtr pData, int numFrames, out bool nonZero)
        {
            nonZero = false;
            int outLen = numFrames * _outChannels * 2;
            byte[] outBytes = new byte[outLen];
            int outIdx = 0;

            if (_isFloat && _bitsPerSample == 32)
            {
                int totalFloats = numFrames * _srcChannels;
                float[] fbuf = new float[totalFloats];
                Marshal.Copy(pData, fbuf, 0, totalFloats);
                for (int i = 0; i < numFrames; i++)
                {
                    int baseIdx = i * _srcChannels;
                    for (int ch = 0; ch < _outChannels; ch++)
                    {
                        float sample = fbuf[baseIdx + ch];
                        if (sample > 1.0f) sample = 1.0f;
                        else if (sample < -1.0f) sample = -1.0f;
                        short s = (short)(sample * 32767.0f);
                        if (s > 8 || s < -8) nonZero = true;
                        outBytes[outIdx++] = (byte)(s & 0xFF);
                        outBytes[outIdx++] = (byte)((s >> 8) & 0xFF);
                    }
                }
            }
            else
            {
                // WASAPI integer PCM is little-endian and left-aligned in its container.
                int bytes = _bitsPerSample / 8;
                int stride = Math.Max(_blockAlign, bytes * _srcChannels);
                byte[] source = new byte[numFrames * stride];
                Marshal.Copy(pData, source, 0, source.Length);
                for (int i = 0; i < numFrames; i++)
                {
                    for (int ch = 0; ch < _outChannels; ch++)
                    {
                        int offset = i * stride + (ch + 1) * bytes - 2;
                        short sample = (short)(source[offset] | source[offset + 1] << 8);
                        if (sample > 8 || sample < -8) nonZero = true;
                        outBytes[outIdx++] = source[offset];
                        outBytes[outIdx++] = source[offset + 1];
                    }
                }
            }
            return outBytes;
        }

        public void Dispose()
        {
            _initialized = false;
            try { if (_audioClient != null) _audioClient.Stop(); } catch { }
            if (_captureClient != null)
            {
                try { Marshal.ReleaseComObject(_captureClient); } catch { }
                _captureClient = null;
            }
            if (_audioClient != null)
            {
                try { Marshal.ReleaseComObject(_audioClient); } catch { }
                _audioClient = null;
            }
        }
    }
}
