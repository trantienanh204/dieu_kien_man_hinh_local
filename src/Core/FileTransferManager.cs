using System;
using System.Collections.Generic;
using System.IO;

namespace NexLink.Core
{
    public class FileEntryItem
    {
        public string Name { get; set; }
        public long SizeBytes { get; set; }
        public string ModifiedUtc { get; set; }
        public string Bucket { get; set; }
    }

    /// <summary>
    /// Manages ReceivedFiles (phone -> laptop) and SharedFiles (laptop -> phone) with path-traversal guards.
    /// </summary>
    public class FileTransferManager
    {
        private readonly string _receivedDir;
        private readonly string _sharedDir;

        public FileTransferManager(string baseDataDir)
        {
            _receivedDir = Path.GetFullPath(Path.Combine(baseDataDir, "ReceivedFiles"));
            _sharedDir = Path.GetFullPath(Path.Combine(baseDataDir, "SharedFiles"));
            Directory.CreateDirectory(_receivedDir);
            Directory.CreateDirectory(_sharedDir);
        }

        public string ReceivedDir
        {
            get { return _receivedDir; }
        }

        public string SharedDir
        {
            get { return _sharedDir; }
        }

        public string SanitizeFileName(string rawName)
        {
            string name = Path.GetFileName(rawName ?? "file.bin");
            if (string.IsNullOrEmpty(name)) name = "file.bin";
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++)
            {
                name = name.Replace(invalid[i], '_');
            }
            name = name.Trim();
            if (name == "." || name == ".." || name.Length == 0)
            {
                name = "file_" + DateTime.UtcNow.Ticks + ".bin";
            }
            return name;
        }

        public string SaveFile(string bucket, string fileName, byte[] data)
        {
            string dir = GetBucketDir(bucket);
            string safe = SanitizeFileName(fileName);
            string target = ResolveUniquePath(dir, safe);
            File.WriteAllBytes(target, data ?? new byte[0]);
            return Path.GetFileName(target);
        }

        public bool TryResolveFilePath(string bucket, string fileName, out string fullPath)
        {
            fullPath = null;
            if (string.IsNullOrEmpty(fileName)) return false;
            string dir = GetBucketDir(bucket);
            string safe = SanitizeFileName(fileName);
            string candidate = Path.GetFullPath(Path.Combine(dir, safe));
            if (!candidate.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            if (!File.Exists(candidate))
            {
                return false;
            }
            fullPath = candidate;
            return true;
        }

        public bool DeleteFile(string bucket, string fileName)
        {
            string path;
            if (!TryResolveFilePath(bucket, fileName, out path)) return false;
            File.Delete(path);
            return true;
        }

        public List<FileEntryItem> ListFiles(string bucket)
        {
            string dir = GetBucketDir(bucket);
            List<FileEntryItem> list = new List<FileEntryItem>();
            if (!Directory.Exists(dir)) return list;

            DirectoryInfo di = new DirectoryInfo(dir);
            FileInfo[] files = di.GetFiles();
            Array.Sort(files, delegate(FileInfo a, FileInfo b)
            {
                return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc);
            });

            for (int i = 0; i < files.Length; i++)
            {
                FileInfo f = files[i];
                list.Add(new FileEntryItem
                {
                    Name = f.Name,
                    SizeBytes = f.Length,
                    ModifiedUtc = f.LastWriteTimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    Bucket = string.Equals(bucket, "shared", StringComparison.OrdinalIgnoreCase) ? "shared" : "received"
                });
            }
            return list;
        }

        private string GetBucketDir(string bucket)
        {
            if (string.Equals(bucket, "shared", StringComparison.OrdinalIgnoreCase))
            {
                return _sharedDir;
            }
            return _receivedDir;
        }

        private static string ResolveUniquePath(string dir, string fileName)
        {
            string path = Path.Combine(dir, fileName);
            if (!File.Exists(path)) return path;

            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            int counter = 1;
            while (counter < 10000)
            {
                string candidate = Path.Combine(dir, string.Format("{0}_{1}{2}", stem, counter, ext));
                if (!File.Exists(candidate)) return candidate;
                counter++;
            }
            return Path.Combine(dir, Guid.NewGuid().ToString("N") + ext);
        }
    }
}
