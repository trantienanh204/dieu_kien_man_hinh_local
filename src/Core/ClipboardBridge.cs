using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace NexLink.Core
{
    /// <summary>
    /// Thread-safe Windows Clipboard reader/writer via dedicated STA operations.
    /// </summary>
    public static class ClipboardBridge
    {
        public static string GetText()
        {
            string result = "";
            Exception captured = null;
            Thread t = new Thread(delegate()
            {
                try
                {
                    if (Clipboard.ContainsText())
                    {
                        result = Clipboard.GetText() ?? "";
                    }
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(1000);
            if (captured != null)
            {
                return "";
            }
            return result;
        }

        public static bool SetText(string text)
        {
            bool ok = false;
            string safeText = text ?? "";
            Thread t = new Thread(delegate()
            {
                try
                {
                    if (safeText.Length == 0)
                    {
                        Clipboard.Clear();
                    }
                    else
                    {
                        Clipboard.SetText(safeText);
                    }
                    ok = true;
                }
                catch
                {
                    ok = false;
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(1000);
            return ok;
        }

        public static bool SetImageBytes(byte[] imageBytes)
        {
            if (imageBytes == null || imageBytes.Length < 32) return false;
            bool ok = false;
            Thread t = new Thread(delegate()
            {
                try
                {
                    using (MemoryStream ms = new MemoryStream(imageBytes))
                    using (Image img = Image.FromStream(ms))
                    using (Bitmap copy = new Bitmap(img))
                    {
                        Clipboard.SetImage(copy);
                        ok = true;
                    }
                }
                catch
                {
                    ok = false;
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join(2000);
            return ok;
        }
    }
}
