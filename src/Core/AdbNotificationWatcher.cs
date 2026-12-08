using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace NexLink.Core
{
    public class AndroidBatteryInfo
    {
        public int Level { get; set; }
        public bool Charging { get; set; }
        public double TemperatureC { get; set; }
    }

    public class AndroidNotificationItem
    {
        public string Key { get; set; }
        public string PackageName { get; set; }
        public string AppLabel { get; set; }
        public string Title { get; set; }
        public string Text { get; set; }
        public string SeenAt { get; set; }
    }

    /// <summary>
    /// Reads Android battery level and recent notifications over ADB without installing any phone APK.
    /// </summary>
    public static class AdbNotificationWatcher
    {
        public static AndroidBatteryInfo ParseBattery(string dumpsysOutput)
        {
            AndroidBatteryInfo info = new AndroidBatteryInfo { Level = -1, Charging = false, TemperatureC = 0 };
            if (string.IsNullOrEmpty(dumpsysOutput)) return info;

            Match lvl = Regex.Match(dumpsysOutput, @"level:\s*(\d+)");
            if (lvl.Success)
            {
                int v;
                if (int.TryParse(lvl.Groups[1].Value, out v)) info.Level = v;
            }
            if (Regex.IsMatch(dumpsysOutput, @"(AC|USB|Wireless) powered:\s*true", RegexOptions.IgnoreCase))
            {
                info.Charging = true;
            }
            Match temp = Regex.Match(dumpsysOutput, @"temperature:\s*(\d+)");
            if (temp.Success)
            {
                int t;
                if (int.TryParse(temp.Groups[1].Value, out t)) info.TemperatureC = Math.Round(t / 10.0, 1);
            }
            return info;
        }

        public static List<AndroidNotificationItem> ParseNotifications(string dumpsysOutput)
        {
            List<AndroidNotificationItem> list = new List<AndroidNotificationItem>();
            if (string.IsNullOrEmpty(dumpsysOutput)) return list;

            string[] blocks = Regex.Split(dumpsysOutput, @"NotificationRecord\(");
            HashSet<string> seen = new HashSet<string>();
            for (int i = 1; i < blocks.Length; i++)
            {
                string blk = blocks[i];
                if (blk.Length > 4000) blk = blk.Substring(0, 4000);

                Match pkgM = Regex.Match(blk, @"pkg=([^\s]+)");
                if (!pkgM.Success) continue;
                string pkg = pkgM.Groups[1].Value;
                if (pkg == "android" || pkg == "com.android.systemui" || pkg == "com.miui.securitycenter" ||
                    pkg == "com.miui.newhome" || pkg == "com.android.providers.downloads") continue;

                Match titleM = Regex.Match(blk, @"android\.title=(?:SpannableString|String)?\s*\(?([^\r\n]+)");
                Match textM = Regex.Match(blk, @"android\.text=(?:SpannableString|String)?\s*\(?([^\r\n]+)");

                string title = titleM.Success ? CleanField(titleM.Groups[1].Value) : "";
                string text = textM.Success ? CleanField(textM.Groups[1].Value) : "";
                if (string.IsNullOrEmpty(title) && string.IsNullOrEmpty(text)) continue;
                if (title == "null" && text == "null") continue;

                string dedup = pkg + "|" + title + "|" + text;
                if (seen.Contains(dedup)) continue;
                seen.Add(dedup);

                list.Add(new AndroidNotificationItem
                {
                    Key = dedup,
                    PackageName = pkg,
                    AppLabel = FriendlyAppName(pkg),
                    Title = title == "null" ? "" : title,
                    Text = text == "null" ? "" : text,
                    SeenAt = DateTime.Now.ToString("HH:mm:ss")
                });
                if (list.Count >= 12) break;
            }
            return list;
        }

        public static AndroidBatteryInfo QueryBattery(string adbPath, string serial)
        {
            if (string.IsNullOrEmpty(adbPath)) return new AndroidBatteryInfo { Level = -1 };
            string arg = (string.IsNullOrEmpty(serial) ? "" : ("-s \"" + serial + "\" ")) + "shell dumpsys battery";
            return ParseBattery(RunAdbQuick(adbPath, arg, 2500));
        }

        public static List<AndroidNotificationItem> QueryNotifications(string adbPath, string serial)
        {
            if (string.IsNullOrEmpty(adbPath)) return new List<AndroidNotificationItem>();
            string arg = (string.IsNullOrEmpty(serial) ? "" : ("-s \"" + serial + "\" ")) + "shell dumpsys notification --noredact";
            return ParseNotifications(RunAdbQuick(adbPath, arg, 3500));
        }

        public static bool OpenPackageOnDevice(string adbPath, string serial, string packageName)
        {
            if (string.IsNullOrEmpty(adbPath) || string.IsNullOrEmpty(packageName)) return false;
            string safePkg = Regex.Replace(packageName, @"[^a-zA-Z0-9._]", "");
            if (string.IsNullOrEmpty(safePkg)) return false;
            string arg = (string.IsNullOrEmpty(serial) ? "" : ("-s \"" + serial + "\" ")) +
                         "shell monkey -p " + safePkg + " -c android.intent.category.LAUNCHER 1";
            string res = RunAdbQuick(adbPath, arg, 3000);
            return res.IndexOf("Events injected: 1", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string FixUtf8Mojibake(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            // Detect typical UTF-8 bytes decoded as Windows-1252 / Latin-1 (e.g. "Ã¡", "â€”", "Ä‘")
            if (input.IndexOf('Ã') < 0 && input.IndexOf("â€", StringComparison.Ordinal) < 0 &&
                input.IndexOf('Ä') < 0 && input.IndexOf("á»", StringComparison.Ordinal) < 0 &&
                input.IndexOf("áº", StringComparison.Ordinal) < 0)
            {
                return input;
            }
            try
            {
                Encoding cp1252 = Encoding.GetEncoding(1252);
                byte[] raw = cp1252.GetBytes(input);
                string decoded = Encoding.UTF8.GetString(raw);
                if (!string.IsNullOrEmpty(decoded) && decoded.IndexOf('\uFFFD') < 0)
                {
                    return decoded;
                }
            }
            catch { }
            return input;
        }

        private static string CleanField(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = FixUtf8Mojibake(raw.Trim());
            if (s.StartsWith("SpannableString (")) s = s.Substring("SpannableString (".Length);
            else if (s.StartsWith("String (")) s = s.Substring("String (".Length);
            if (s.EndsWith(")")) s = s.Substring(0, s.Length - 1);
            return s.Trim();
        }

        private static string FriendlyAppName(string pkg)
        {
            string p = (pkg ?? "").ToLowerInvariant();
            if (p.Contains("zing")) return "Zalo";
            if (p.Contains("orca")) return "Messenger";
            if (p.Contains("katana")) return "Facebook";
            if (p.Contains("whatsapp")) return "WhatsApp";
            if (p.Contains("telegram")) return "Telegram";
            if (p.Contains("gmail") || p.Contains(".gm")) return "Gmail";
            if (p.Contains("mms") || p.Contains("messaging")) return "Tin nhắn";
            if (p.Contains("dialer") || p.Contains("incallui")) return "Cuộc gọi";
            if (p.Contains("youtube")) return "YouTube";
            if (p.Contains("tiktok")) return "TikTok";
            int lastDot = pkg.LastIndexOf('.');
            return lastDot >= 0 && lastDot < pkg.Length - 1 ? pkg.Substring(lastDot + 1) : pkg;
        }

        private static string RunAdbQuick(string exe, string args, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exe;
                psi.Arguments = args;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    string outStr = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(timeoutMs);
                    return outStr;
                }
            }
            catch
            {
                return "";
            }
        }
    }
}
