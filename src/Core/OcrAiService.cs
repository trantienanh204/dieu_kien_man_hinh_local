using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Text;
using NexLink.Net;

namespace NexLink.Core
{
    /// <summary>
    /// Offline Windows.Media.Ocr text extractor and optional local Ollama AI assistant.
    /// </summary>
    public static class OcrAiService
    {
        public static string ExtractTextFromImageBytes(byte[] imageBytes, out string error)
        {
            error = "";
            if (imageBytes == null || imageBytes.Length < 32)
            {
                error = "Dữ liệu ảnh trống.";
                return "";
            }

            string tmpFile = Path.Combine(Path.GetTempPath(), "nexlink_ocr_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (MemoryStream inMs = new MemoryStream(imageBytes))
                using (Image img = Image.FromStream(inMs))
                {
                    img.Save(tmpFile, ImageFormat.Png);
                }

                string safePath = tmpFile.Replace("'", "''");
                string psScript =
                    "$ErrorActionPreference='Stop';" +
                    "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8;" +
                    "Add-Type -AssemblyName System.Runtime.WindowsRuntime;" +
                    "$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime];" +
                    "$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Foundation,ContentType=WindowsRuntime];" +
                    "$null=[Windows.Storage.StorageFile,Windows.Foundation,ContentType=WindowsRuntime];" +
                    "$asTask=([System.WindowsRuntimeSystemExtensions].GetMethods()|Where-Object{$_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'})[0];" +
                    "function Await($op,$t){$m=$asTask.MakeGenericMethod($t);$tk=$m.Invoke($null,@($op));$tk.Wait(8000)|Out-Null;return $tk.Result};" +
                    "$sf=Await([Windows.Storage.StorageFile]::GetFileFromPathAsync('" + safePath + "'))([Windows.Storage.StorageFile]);" +
                    "$st=Await($sf.OpenAsync([Windows.Storage.FileAccessMode]::Read))([Windows.Storage.Streams.IRandomAccessStream]);" +
                    "$dec=Await([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($st))([Windows.Graphics.Imaging.BitmapDecoder]);" +
                    "$sb=Await($dec.GetSoftwareBitmapAsync())([Windows.Graphics.Imaging.SoftwareBitmap]);" +
                    "$eng=[Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages();" +
                    "if($eng -eq $null){$eng=[Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('en-US'))};" +
                    "$res=Await($eng.RecognizeAsync($sb))([Windows.Media.Ocr.OcrResult]);" +
                    "$lines=$res.Lines|ForEach-Object{$_.Text};" +
                    "Write-Output($lines -join [Environment]::NewLine);";

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + psScript.Replace("\"", "\\\"") + "\"";
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.CreateNoWindow = true;

                using (Process p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(12000);
                    if (p.ExitCode != 0 && string.IsNullOrEmpty(stdout))
                    {
                        error = string.IsNullOrEmpty(stderr) ? "OCR thất bại." : stderr.Trim();
                        return "";
                    }
                    return (stdout ?? "").Trim();
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return "";
            }
            finally
            {
                try { if (File.Exists(tmpFile)) File.Delete(tmpFile); } catch { }
            }
        }

        public static byte[] CropImageNormalized(byte[] jpegBytes, double nx, double ny, double nw, double nh)
        {
            if (jpegBytes == null || jpegBytes.Length == 0) return jpegBytes;
            if (nx <= 0.01 && ny <= 0.01 && nw >= 0.98 && nh >= 0.98) return jpegBytes;

            using (MemoryStream ms = new MemoryStream(jpegBytes))
            using (Bitmap src = new Bitmap(ms))
            {
                int x = Math.Max(0, Math.Min(src.Width - 1, (int)Math.Round(nx * src.Width)));
                int y = Math.Max(0, Math.Min(src.Height - 1, (int)Math.Round(ny * src.Height)));
                int w = Math.Max(16, Math.Min(src.Width - x, (int)Math.Round(nw * src.Width)));
                int h = Math.Max(16, Math.Min(src.Height - y, (int)Math.Round(nh * src.Height)));

                using (Bitmap cropped = src.Clone(new Rectangle(x, y, w, h), src.PixelFormat))
                using (MemoryStream outMs = new MemoryStream())
                {
                    cropped.Save(outMs, ImageFormat.Png);
                    return outMs.ToArray();
                }
            }
        }

        public static Dictionary<string, object> GetOllamaStatus()
        {
            List<string> models = new List<string>();
            bool online = false;
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/tags");
                req.Timeout = 1500;
                req.ReadWriteTimeout = 1500;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string json = sr.ReadToEnd();
                    Dictionary<string, object> parsed = Protocol.ParseJson(json);
                    object rawModels;
                    if (parsed.TryGetValue("models", out rawModels) && rawModels is object[])
                    {
                        object[] arr = (object[])rawModels;
                        for (int i = 0; i < arr.Length; i++)
                        {
                            Dictionary<string, object> m = arr[i] as Dictionary<string, object>;
                            if (m != null)
                            {
                                string name = Protocol.GetString(m, "name", "");
                                if (!string.IsNullOrEmpty(name)) models.Add(name);
                            }
                        }
                    }
                    online = true;
                }
            }
            catch { }

            return new Dictionary<string, object>
            {
                { "online", online },
                { "models", models }
            };
        }

        public static string AskOllama(string model, string instruction, string contextText, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(model))
            {
                error = "Chưa chọn model Ollama.";
                return "";
            }
            string fullPrompt = string.IsNullOrEmpty(contextText)
                ? instruction
                : (instruction + "\n\n---\n" + contextText);

            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:11434/api/generate");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 60000;
                req.ReadWriteTimeout = 60000;

                string payload = Protocol.ToJson(new Dictionary<string, object>
                {
                    { "model", model },
                    { "prompt", fullPrompt },
                    { "stream", false }
                });
                byte[] body = Encoding.UTF8.GetBytes(payload);
                using (Stream reqStream = req.GetRequestStream())
                {
                    reqStream.Write(body, 0, body.Length);
                }

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string respJson = sr.ReadToEnd();
                    Dictionary<string, object> parsed = Protocol.ParseJson(respJson);
                    return Protocol.GetString(parsed, "response", "").Trim();
                }
            }
            catch (Exception ex)
            {
                error = "Không kết nối được Ollama (http://127.0.0.1:11434): " + ex.Message;
                return "";
            }
        }

        public static string PickBestModel(List<string> models, string textSample)
        {
            if (models == null || models.Count == 0) return "";
            string sample = (textSample ?? "");
            bool looksLikeCode = sample.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 sample.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 sample.IndexOf("Traceback", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 sample.IndexOf("function", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 sample.IndexOf("public ", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 sample.IndexOf("=>", StringComparison.Ordinal) >= 0;

            if (looksLikeCode)
            {
                for (int i = 0; i < models.Count; i++)
                {
                    if (models[i].IndexOf("coder", StringComparison.OrdinalIgnoreCase) >= 0) return models[i];
                }
            }
            for (int i = 0; i < models.Count; i++)
            {
                if (models[i].IndexOf("qwen", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    models[i].IndexOf("coder", StringComparison.OrdinalIgnoreCase) < 0) return models[i];
            }
            return models[0];
        }

        public static string ParseVoiceIntentActions(string spoken, out string err)
        {
            err = "";
            Dictionary<string, object> st = GetOllamaStatus();
            List<string> models = st["models"] as List<string>;
            if (models == null || models.Count == 0)
            {
                err = "Ollama chưa bật hoặc chưa có model.";
                return "";
            }
            string model = PickBestModel(models, "");
            string sysPrompt =
                "Bạn là bộ điều phối lệnh Laptop Windows. Chỉ trả về duy nhất 1 JSON object dạng:\n" +
                "{\"summary\":\"mô tả ngắn tiếng Việt\",\"openUrl\":\"\",\"powerAction\":\"\",\"powerMinutes\":0,\"keyCombo\":\"\",\"typeText\":\"\"}\n" +
                "- powerAction chỉ nhận: monitor_off, lock, sleep, shutdown, hoặc chuỗi rỗng.\n" +
                "- keyCombo chỉ nhận: MEDIA_PLAY_PAUSE, VOLUME_UP, VOLUME_DOWN, VOLUME_MUTE, CTRL+C, CTRL+V, ALT+TAB, WIN+D, WIN+PRINT, ESC, ENTER, hoặc chuỗi rỗng.\n" +
                "- Nếu yêu cầu mở YouTube/Facebook/Google/Zalo mà không có link cụ thể, điền openUrl tương ứng https://...";
            return AskOllama(model, sysPrompt, "Câu lệnh người dùng: " + (spoken ?? ""), out err);
        }
    }
}
