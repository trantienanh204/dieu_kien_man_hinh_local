using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;

namespace NexLink.Net
{
    public static class Protocol
    {
        public const byte FRAME_LAPTOP_SCREEN = 0x01;
        public const byte FRAME_PHONE_MIRROR = 0x02;
        public const byte FRAME_LAPTOP_AUDIO = 0x03;
        public const byte FRAME_LAPTOP_TILE = 0x04;

        /// <summary>
        /// Packs a dirty-region tile update packet (0x04):
        /// [0] = 0x04
        /// [1..2] = fullW, [3..4] = fullH
        /// [5..6] = tileX, [7..8] = tileY
        /// [9..10] = tileW, [11..12] = tileH
        /// [13..N] = JPEG payload
        /// </summary>
        public static byte[] PackTileFrame(int fullW, int fullH, int tx, int ty, int tw, int th, byte[] payload)
        {
            int len = payload != null ? payload.Length : 0;
            byte[] pkt = new byte[13 + len];
            pkt[0] = FRAME_LAPTOP_TILE;
            pkt[1] = (byte)(fullW & 0xFF); pkt[2] = (byte)((fullW >> 8) & 0xFF);
            pkt[3] = (byte)(fullH & 0xFF); pkt[4] = (byte)((fullH >> 8) & 0xFF);
            pkt[5] = (byte)(tx & 0xFF); pkt[6] = (byte)((tx >> 8) & 0xFF);
            pkt[7] = (byte)(ty & 0xFF); pkt[8] = (byte)((ty >> 8) & 0xFF);
            pkt[9] = (byte)(tw & 0xFF); pkt[10] = (byte)((tw >> 8) & 0xFF);
            pkt[11] = (byte)(th & 0xFF); pkt[12] = (byte)((th >> 8) & 0xFF);
            if (len > 0) Buffer.BlockCopy(payload, 0, pkt, 13, len);
            return pkt;
        }

        public static bool TryUnpackTileFrame(byte[] pkt, out int fullW, out int fullH, out int tx, out int ty, out int tw, out int th, out byte[] payload)
        {
            fullW = fullH = tx = ty = tw = th = 0;
            payload = null;
            if (pkt == null || pkt.Length < 13 || pkt[0] != FRAME_LAPTOP_TILE) return false;
            fullW = pkt[1] | (pkt[2] << 8);
            fullH = pkt[3] | (pkt[4] << 8);
            tx = pkt[5] | (pkt[6] << 8);
            ty = pkt[7] | (pkt[8] << 8);
            tw = pkt[9] | (pkt[10] << 8);
            th = pkt[11] | (pkt[12] << 8);
            int len = pkt.Length - 13;
            payload = new byte[len];
            if (len > 0) Buffer.BlockCopy(pkt, 13, payload, 0, len);
            return true;
        }

        /// <summary>
        /// Packs a PCM16 audio binary frame:
        /// [0] = FRAME_LAPTOP_AUDIO (0x03)
        /// [1..2] = sampleRate (uint16 LE)
        /// [3] = channels (1 or 2)
        /// [4] = bitsPerSample (16)
        /// A zero 16-bit rate indicates an extended 32-bit LE rate at [5..8].
        /// PCM16 bytes start at offset 5 (normal) or 9 (extended).
        /// </summary>
        public static byte[] PackAudioFrame(int sampleRate, int channels, byte[] pcmBytes)
        {
            int len = pcmBytes != null ? pcmBytes.Length : 0;
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException("sampleRate");
            int offset = sampleRate > ushort.MaxValue ? 9 : 5;
            byte[] pkt = new byte[offset + len];
            pkt[0] = FRAME_LAPTOP_AUDIO;
            if (offset == 9)
            {
                for (int i = 0; i < 4; i++) pkt[5 + i] = (byte)(sampleRate >> (8 * i));
            }
            else
            {
                pkt[1] = (byte)sampleRate;
                pkt[2] = (byte)(sampleRate >> 8);
            }
            pkt[3] = (byte)(channels & 0xFF);
            pkt[4] = 16;
            if (len > 0)
            {
                Buffer.BlockCopy(pcmBytes, 0, pkt, offset, len);
            }
            return pkt;
        }

        public static string ToJson(object value)
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 16 * 1024 * 1024;
            return ser.Serialize(value);
        }

        public static Dictionary<string, object> ParseJson(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return new Dictionary<string, object>();
            }
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 16 * 1024 * 1024;
            object parsed = ser.DeserializeObject(json);
            Dictionary<string, object> dict = parsed as Dictionary<string, object>;
            if (dict != null)
            {
                return dict;
            }
            return new Dictionary<string, object>();
        }

        public static string GetString(Dictionary<string, object> dict, string key, string fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                return val.ToString();
            }
            return fallback;
        }

        public static int GetInt(Dictionary<string, object> dict, string key, int fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                int parsed;
                if (val is int) return (int)val;
                if (val is double) return (int)(double)val;
                if (val is decimal) return (int)(decimal)val;
                if (int.TryParse(val.ToString(), out parsed)) return parsed;
            }
            return fallback;
        }

        public static double GetDouble(Dictionary<string, object> dict, string key, double fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                double parsed;
                if (val is double) return (double)val;
                if (val is int) return (double)(int)val;
                if (val is decimal) return (double)(decimal)val;
                if (double.TryParse(val.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed))
                {
                    return parsed;
                }
            }
            return fallback;
        }

        public static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                if (val is bool) return (bool)val;
                bool parsed;
                if (bool.TryParse(val.ToString(), out parsed)) return parsed;
            }
            return fallback;
        }

        /// <summary>
        /// Packs a video/screen binary frame:
        /// [0] = frameType (1 byte)
        /// [1..2] = width (uint16 LE)
        /// [3..4] = height (uint16 LE)
        /// [5..8] = timestampMs (uint32 LE)
        /// [9..N] = JPEG payload
        /// </summary>
        public static byte[] PackMediaFrame(byte frameType, int width, int height, uint timestampMs, byte[] payload)
        {
            int payloadLen = payload != null ? payload.Length : 0;
            byte[] packet = new byte[9 + payloadLen];
            packet[0] = frameType;
            packet[1] = (byte)(width & 0xFF);
            packet[2] = (byte)((width >> 8) & 0xFF);
            packet[3] = (byte)(height & 0xFF);
            packet[4] = (byte)((height >> 8) & 0xFF);
            packet[5] = (byte)(timestampMs & 0xFF);
            packet[6] = (byte)((timestampMs >> 8) & 0xFF);
            packet[7] = (byte)((timestampMs >> 16) & 0xFF);
            packet[8] = (byte)((timestampMs >> 24) & 0xFF);
            if (payloadLen > 0)
            {
                Buffer.BlockCopy(payload, 0, packet, 9, payloadLen);
            }
            return packet;
        }

        public static bool TryUnpackMediaFrame(byte[] packet, out byte frameType, out int width, out int height, out uint timestampMs, out byte[] payload)
        {
            frameType = 0;
            width = 0;
            height = 0;
            timestampMs = 0;
            payload = null;
            if (packet == null || packet.Length < 9)
            {
                return false;
            }
            frameType = packet[0];
            width = packet[1] | (packet[2] << 8);
            height = packet[3] | (packet[4] << 8);
            timestampMs = (uint)(packet[5] | (packet[6] << 8) | (packet[7] << 16) | (packet[8] << 24));
            int payloadLen = packet.Length - 9;
            payload = new byte[payloadLen];
            if (payloadLen > 0)
            {
                Buffer.BlockCopy(packet, 9, payload, 0, payloadLen);
            }
            return true;
        }
    }
}
