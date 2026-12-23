using System;
using System.IO;
using System.Text;
using NexLink.Net;

namespace NexLink.Core
{
    internal static class JsonFile
    {
        internal static void Save(string path, object data, string backup = null)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, Protocol.ToJson(data), Encoding.UTF8);
                if (File.Exists(path)) File.Replace(temp, path, backup);
                else File.Move(temp, path);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException("Không có quyền lưu " + Path.GetFileName(path), ex);
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
        }
    }
}
