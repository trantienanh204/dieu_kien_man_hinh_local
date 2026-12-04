using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;

namespace NexLink.Net
{
    /// <summary>
    /// Binary frame types and lightweight JSON helpers for WebSocket communication.
    /// </summary>
    public static class Protocol
    {
        public const byte FRAME_LAPTOP_SCREEN = 0x01;
        public const byte FRAME_PHONE_MIRROR = 0x02;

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
