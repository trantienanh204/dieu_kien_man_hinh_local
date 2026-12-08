using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using NexLink.Net;

namespace NexLink.Core
{
    public class AppSettingsData
    {
        public bool StartWithWindows { get; set; }
        public bool SilentTrayStartup { get; set; }
        public int HttpPort { get; set; }
        public bool AutoStartHttps { get; set; }

        public bool KeepFixedPin { get; set; }
        public string FixedPin { get; set; }
        public bool PinRequired { get; set; }
        public bool ProximityLock { get; set; }
        public int ProximityDelaySec { get; set; }

        public int Quality { get; set; }
        public int MaxWidth { get; set; }
        public int TargetFps { get; set; }
        public bool FocusActiveWindow { get; set; }
        public bool KeepAwake { get; set; }
        public bool AutoPhotoClip { get; set; }
        public bool EdgeSwitchEnabled { get; set; }
        public string EdgeSwitchSide { get; set; }

        public bool ReplayEnabled { get; set; }
        public int ReplayMaxMb { get; set; }
        public string CustomFilesRoot { get; set; }
    }

    /// <summary>
    /// Persists NexLink Studio preferences to AppSettings.json and manages Windows Run startup.
    /// </summary>
    public class AppSettingsManager
    {
        private const string StartupRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string StartupValueName = "NexLinkStudio";

        private readonly string _settingsPath;
        private readonly object _lock = new object();
        private AppSettingsData _current;

        public AppSettingsManager(string dataDir)
        {
            Directory.CreateDirectory(dataDir);
            _settingsPath = Path.Combine(dataDir, "AppSettings.json");
            _current = LoadOrDefault();
        }

        public static AppSettingsData CreateDefaults()
        {
            return new AppSettingsData
            {
                StartWithWindows = false,
                SilentTrayStartup = false,
                HttpPort = 9876,
                AutoStartHttps = false,
                KeepFixedPin = false,
                FixedPin = "",
                PinRequired = true,
                ProximityLock = false,
                ProximityDelaySec = 15,
                Quality = 76,
                MaxWidth = 1920,
                TargetFps = 30,
                FocusActiveWindow = false,
                KeepAwake = false,
                AutoPhotoClip = true,
                EdgeSwitchEnabled = false,
                EdgeSwitchSide = "right",
                ReplayEnabled = true,
                ReplayMaxMb = 96,
                CustomFilesRoot = ""
            };
        }

        public AppSettingsData GetSnapshot()
        {
            lock (_lock)
            {
                return NormalizeAndClone(_current);
            }
        }

        public AppSettingsData UpdateFromDict(Dictionary<string, object> dict, string currentPinForSticky, bool applyWindowsStartup)
        {
            AppSettingsData next;
            lock (_lock)
            {
                next = NormalizeAndClone(_current);
                if (dict != null)
                {
                    if (dict.ContainsKey("startWithWindows")) next.StartWithWindows = Protocol.GetBool(dict, "startWithWindows", next.StartWithWindows);
                    if (dict.ContainsKey("silentTrayStartup")) next.SilentTrayStartup = Protocol.GetBool(dict, "silentTrayStartup", next.SilentTrayStartup);
                    if (dict.ContainsKey("httpPort")) next.HttpPort = ClampInt(Protocol.GetInt(dict, "httpPort", next.HttpPort), 1024, 65530);
                    if (dict.ContainsKey("autoStartHttps")) next.AutoStartHttps = Protocol.GetBool(dict, "autoStartHttps", next.AutoStartHttps);

                    if (dict.ContainsKey("keepFixedPin")) next.KeepFixedPin = Protocol.GetBool(dict, "keepFixedPin", next.KeepFixedPin);
                    if (dict.ContainsKey("fixedPin")) next.FixedPin = SanitizePin(Protocol.GetString(dict, "fixedPin", next.FixedPin));
                    if (next.KeepFixedPin && string.IsNullOrEmpty(next.FixedPin) && !string.IsNullOrEmpty(currentPinForSticky))
                    {
                        next.FixedPin = SanitizePin(currentPinForSticky);
                    }
                    if (dict.ContainsKey("pinRequired")) next.PinRequired = Protocol.GetBool(dict, "pinRequired", next.PinRequired);
                    if (dict.ContainsKey("proximityLock")) next.ProximityLock = Protocol.GetBool(dict, "proximityLock", next.ProximityLock);
                    if (dict.ContainsKey("proximityDelaySec")) next.ProximityDelaySec = ClampInt(Protocol.GetInt(dict, "proximityDelaySec", next.ProximityDelaySec), 5, 120);

                    if (dict.ContainsKey("quality")) next.Quality = ClampInt(Protocol.GetInt(dict, "quality", next.Quality), 15, 95);
                    if (dict.ContainsKey("maxWidth")) next.MaxWidth = ClampInt(Protocol.GetInt(dict, "maxWidth", next.MaxWidth), 480, 3840);
                    if (dict.ContainsKey("targetFps")) next.TargetFps = ClampInt(Protocol.GetInt(dict, "targetFps", next.TargetFps), 5, 60);
                    if (dict.ContainsKey("focusWindow")) next.FocusActiveWindow = Protocol.GetBool(dict, "focusWindow", next.FocusActiveWindow);
                    if (dict.ContainsKey("focusActiveWindow")) next.FocusActiveWindow = Protocol.GetBool(dict, "focusActiveWindow", next.FocusActiveWindow);
                    if (dict.ContainsKey("keepAwake")) next.KeepAwake = Protocol.GetBool(dict, "keepAwake", next.KeepAwake);
                    if (dict.ContainsKey("autoPhotoClip")) next.AutoPhotoClip = Protocol.GetBool(dict, "autoPhotoClip", next.AutoPhotoClip);
                    if (dict.ContainsKey("edgeSwitchEnabled")) next.EdgeSwitchEnabled = Protocol.GetBool(dict, "edgeSwitchEnabled", next.EdgeSwitchEnabled);
                    if (dict.ContainsKey("edgeSwitchSide"))
                    {
                        string s = Protocol.GetString(dict, "edgeSwitchSide", next.EdgeSwitchSide);
                        next.EdgeSwitchSide = string.Equals(s, "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right";
                    }

                    if (dict.ContainsKey("replayEnabled")) next.ReplayEnabled = Protocol.GetBool(dict, "replayEnabled", next.ReplayEnabled);
                    if (dict.ContainsKey("replayMaxMb")) next.ReplayMaxMb = ClampInt(Protocol.GetInt(dict, "replayMaxMb", next.ReplayMaxMb), 32, 512);
                    if (dict.ContainsKey("customFilesRoot"))
                    {
                        string dir = (Protocol.GetString(dict, "customFilesRoot", "") ?? "").Trim();
                        next.CustomFilesRoot = ValidateCustomDir(dir);
                    }
                }
                _current = next;
                SaveToDisk(_current);
            }

            if (applyWindowsStartup)
            {
                ApplyWindowsStartup(next.StartWithWindows);
            }
            return NormalizeAndClone(next);
        }

        public AppSettingsData ResetDefaults(bool applyWindowsStartup)
        {
            AppSettingsData def = CreateDefaults();
            lock (_lock)
            {
                _current = def;
                SaveToDisk(_current);
            }
            if (applyWindowsStartup)
            {
                ApplyWindowsStartup(false);
            }
            return NormalizeAndClone(def);
        }

        public void SaveSnapshot(AppSettingsData data)
        {
            if (data == null) return;
            lock (_lock)
            {
                _current = NormalizeAndClone(data);
                SaveToDisk(_current);
            }
        }

        public static bool ApplyWindowsStartup(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(StartupRunKey, true))
                {
                    if (key == null) return false;
                    if (enabled)
                    {
                        string exePath = System.Reflection.Assembly.GetEntryAssembly() != null
                            ? System.Reflection.Assembly.GetEntryAssembly().Location
                            : System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                        if (string.IsNullOrEmpty(exePath)) return false;
                        key.SetValue(StartupValueName, "\"" + exePath + "\" --no-browser");
                    }
                    else
                    {
                        if (key.GetValue(StartupValueName) != null)
                        {
                            key.DeleteValue(StartupValueName, false);
                        }
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string ValidateCustomDir(string rawPath)
        {
            if (string.IsNullOrEmpty(rawPath)) return "";
            try
            {
                string full = Path.GetFullPath(rawPath);
                Directory.CreateDirectory(full);
                return full;
            }
            catch
            {
                return "";
            }
        }

        private static string SanitizePin(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < raw.Length && sb.Length < 8; i++)
            {
                if (char.IsDigit(raw[i])) sb.Append(raw[i]);
            }
            return sb.Length >= 4 ? sb.ToString() : "";
        }

        private static int ClampInt(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private static AppSettingsData NormalizeAndClone(AppSettingsData s)
        {
            AppSettingsData def = CreateDefaults();
            if (s == null) return def;
            return new AppSettingsData
            {
                StartWithWindows = s.StartWithWindows,
                SilentTrayStartup = s.SilentTrayStartup,
                HttpPort = s.HttpPort > 1023 && s.HttpPort <= 65530 ? s.HttpPort : 9876,
                AutoStartHttps = s.AutoStartHttps,
                KeepFixedPin = s.KeepFixedPin,
                FixedPin = SanitizePin(s.FixedPin),
                PinRequired = s.PinRequired,
                ProximityLock = s.ProximityLock,
                ProximityDelaySec = ClampInt(s.ProximityDelaySec > 0 ? s.ProximityDelaySec : 15, 5, 120),
                Quality = ClampInt(s.Quality > 0 ? s.Quality : 76, 15, 95),
                MaxWidth = ClampInt(s.MaxWidth > 0 ? s.MaxWidth : 1920, 480, 3840),
                TargetFps = ClampInt(s.TargetFps > 0 ? s.TargetFps : 30, 5, 60),
                FocusActiveWindow = s.FocusActiveWindow,
                KeepAwake = s.KeepAwake,
                AutoPhotoClip = s.AutoPhotoClip,
                EdgeSwitchEnabled = s.EdgeSwitchEnabled,
                EdgeSwitchSide = string.Equals(s.EdgeSwitchSide, "left", StringComparison.OrdinalIgnoreCase) ? "left" : "right",
                ReplayEnabled = s.ReplayEnabled,
                ReplayMaxMb = ClampInt(s.ReplayMaxMb > 0 ? s.ReplayMaxMb : 96, 32, 512),
                CustomFilesRoot = ValidateCustomDir(s.CustomFilesRoot)
            };
        }

        private AppSettingsData LoadOrDefault()
        {
            try
            {
                if (!File.Exists(_settingsPath)) return CreateDefaults();
                string json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                JavaScriptSerializer js = new JavaScriptSerializer();
                AppSettingsData parsed = js.Deserialize<AppSettingsData>(json);
                return NormalizeAndClone(parsed);
            }
            catch
            {
                return CreateDefaults();
            }
        }

        private void SaveToDisk(AppSettingsData s)
        {
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                File.WriteAllText(_settingsPath, js.Serialize(s), Encoding.UTF8);
            }
            catch { }
        }
    }
}
