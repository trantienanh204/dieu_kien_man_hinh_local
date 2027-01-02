using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NexLink.Core
{
    public class FileEntryItem
    {
        public string Name { get; set; }
        public long SizeBytes { get; set; }
        public string ModifiedUtc { get; set; }
        public string Bucket { get; set; }
    }

    public class FileTransferManager
    {
        private readonly string _defaultBaseDir;
        private volatile string _root;

        public FileTransferManager(string baseDataDir, string customRootDir = "")
        {
            _defaultBaseDir = Path.GetFullPath(baseDataDir);
            try { SetBaseRoot(customRootDir); }
            catch (IOException)
            {
                if (string.IsNullOrEmpty(customRootDir)) throw;
                SetBaseRoot("");
            }
        }

        internal static string PrepareRoot(string path)
        {
            try
            {
                string root = Path.GetFullPath(path);
                Directory.CreateDirectory(Path.Combine(root, "ReceivedFiles"));
                Directory.CreateDirectory(Path.Combine(root, "SharedFiles"));
                return root;
            }
            catch (Exception ex)
            {
                throw new IOException("Không thể sử dụng thư mục nhận tệp.", ex);
            }
        }

        public void SetBaseRoot(string customRootDir)
        {
            string root = PrepareRoot(string.IsNullOrEmpty(customRootDir) ? _defaultBaseDir : customRootDir);
            if (root == _root) return;
            _root = root;
            CleanupStalePartFiles(TimeSpan.FromHours(48));
        }

        public int CleanupStalePartFiles(TimeSpan maxAge)
        {
            int removed = 0;
            DateTime cutoff = DateTime.UtcNow - maxAge;
            string[] buckets = new string[] { "received", "shared" };
            for (int b = 0; b < buckets.Length; b++)
            {
                try
                {
                    string partsDir = Path.Combine(GetBucketDir(buckets[b]), ".parts");
                    if (!Directory.Exists(partsDir)) continue;
                    var files = new DirectoryInfo(partsDir).GetFiles().Where(f =>
                        f.Extension == ".part" || f.Extension == ".meta" || f.Extension == ".done" || f.Extension == ".tmp");
                    foreach (var session in files.GroupBy(f => f.Name.Split('.')[0], StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            if (session.Any(f => f.LastWriteTimeUtc >= cutoff)) continue;
                            // A locked partial must stop cleanup before its token is removed.
                            foreach (FileInfo fi in session.OrderBy(f => f.Extension == ".part" ? 0 : 1))
                            {
                                fi.Delete();
                                removed++;
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
            return removed;
        }

        public string ReceivedDir
        {
            get { return Path.Combine(_root, "ReceivedFiles"); }
        }

        public string SharedDir
        {
            get { return Path.Combine(_root, "SharedFiles"); }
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
            string safe = SanitizeFileName(fileName);
            string parts = GetPartsDir(bucket);
            string temp = Path.Combine(parts, Guid.NewGuid().ToString("N") + ".tmp");
            var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (stream)
                {
                    if (data != null) stream.Write(data, 0, data.Length);
                }
                return Path.GetFileName(MoveToUniquePath(temp, Path.GetDirectoryName(parts), safe));
            }
            catch
            {
                try { File.Delete(temp); } catch { }
                throw;
            }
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

        public string UnsharedDir { get { return Path.Combine(_root, "UnsharedFiles"); } }

        public string StopSharing(string name)
        {
            string path;
            if (!TryResolveFilePath("shared", name, out path) || !string.Equals(name, Path.GetFileName(path), StringComparison.Ordinal)) return null;
            string archive = UnsharedDir;
            Directory.CreateDirectory(archive);
            string saved = MoveToUniquePath(path, archive, name);
            InvalidateDoneMarkersForFile("shared", name);
            return Path.GetFileName(saved);
        }

        public bool DeleteFile(string bucket, string fileName)
        {
            string path;
            if (!TryResolveFilePath(bucket, fileName, out path)) return false;
            string resolvedName = Path.GetFileName(path);
            File.Delete(path);
            InvalidateDoneMarkersForFile(bucket, resolvedName);
            return true;
        }

        private void InvalidateDoneMarkersForFile(string bucket, string savedFileName)
        {
            if (string.IsNullOrEmpty(savedFileName)) return;
            try
            {
                string partsDir = GetPartsDir(bucket);
                if (!Directory.Exists(partsDir)) return;
                string[] doneFiles = Directory.GetFiles(partsDir, "*.done");
                for (int i = 0; i < doneFiles.Length; i++)
                {
                    string tok, doneName, sKey;
                    long dTotal, dMtime;
                    if (TryReadDone(doneFiles[i], out tok, out doneName, out dTotal, out sKey, out dMtime) &&
                        string.Equals(Path.GetFileName(doneName), savedFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(doneFiles[i]); } catch { }
                    }
                }
            }
            catch { }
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
                return SharedDir;
            }
            return ReceivedDir;
        }

        private static string MoveToUniquePath(string source, string dir, string fileName)
        {
            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            for (int counter = 0; counter < 10000; counter++)
            {
                string candidate = Path.Combine(dir, counter == 0 ? fileName : stem + "_" + counter + ext);
                if (File.Exists(candidate)) continue;
                try
                {
                    File.Move(source, candidate);
                    return candidate;
                }
                catch (IOException)
                {
                    if (!File.Exists(candidate)) throw;
                }
            }
            string fallback = Path.Combine(dir, Guid.NewGuid().ToString("N") + ext);
            File.Move(source, fallback);
            return fallback;
        }

        private string GetPartsDir(string bucket)
        {
            string dir = GetBucketDir(bucket);
            string parts = Path.Combine(dir, ".parts");
            Directory.CreateDirectory(parts);
            return parts;
        }

        private static string SanitizeUploadId(string rawId)
        {
            string clean = Regex.Replace(rawId ?? "", @"[^a-zA-Z0-9_-]", "");
            if (clean.Length > 64) clean = clean.Substring(0, 64);
            return string.IsNullOrEmpty(clean) ? Guid.NewGuid().ToString("N") : clean;
        }

        private readonly object _quotaLock = new object();
        internal Func<long> FreeSpaceProviderForTest { get; set; }
        public long MaxReceivedTotalBytes { get; set; }

        private static long GetDirectorySizeSafe(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return 0;
            long sum = 0;
            foreach (FileInfo f in new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories))
            {
                sum += f.Length;
            }
            return sum;
        }

        private long GetReservedRemainingBytes(string bucket, string excludeUploadId)
        {
            string partsDir = Path.Combine(GetBucketDir(bucket), ".parts");
            if (!Directory.Exists(partsDir)) return 0;
            long reserved = 0;
            foreach (string metaPath in Directory.GetFiles(partsDir, "*.meta"))
            {
                string id = Path.GetFileNameWithoutExtension(metaPath);
                if (!string.IsNullOrEmpty(excludeUploadId) && string.Equals(id, excludeUploadId, StringComparison.OrdinalIgnoreCase))
                    continue;
                long totalSize;
                string fName;
                if (!TryReadMeta(metaPath, out totalSize, out fName) || totalSize <= 0) continue;
                string partPath = Path.Combine(partsDir, id + ".part");
                FileInfo part = new FileInfo(partPath);
                if (!part.Exists || DateTime.UtcNow - part.LastWriteTimeUtc > TimeSpan.FromMinutes(10)) continue;
                long written = part.Length;
                if (totalSize > written) reserved += (totalSize - written);
            }
            return reserved;
        }

        private bool CheckFreeSpaceCore(string bucket, long bytesNeeded, string excludeUploadId, out string error)
        {
            error = "";
            if (bytesNeeded <= 0) return true;
            try
            {
                long quota = MaxReceivedTotalBytes > 0 ? MaxReceivedTotalBytes : 20L * 1024 * 1024 * 1024;
                long used = GetDirectorySizeSafe(ReceivedDir) + GetDirectorySizeSafe(SharedDir);
                bool isShared = string.Equals(bucket, "shared", StringComparison.OrdinalIgnoreCase);
                long reserved = GetReservedRemainingBytes("received", isShared ? null : excludeUploadId) +
                                GetReservedRemainingBytes("shared", isShared ? excludeUploadId : null);
                if (used + reserved + bytesNeeded > quota)
                {
                    error = string.Format("Vượt hạn mức lưu trữ ({0} MB / {1} MB).",
                        Math.Round((used + reserved + bytesNeeded) / 1048576.0, 1),
                        Math.Round(quota / 1048576.0, 1));
                    return false;
                }

                long avail = -1;
                if (FreeSpaceProviderForTest != null)
                {
                    avail = FreeSpaceProviderForTest();
                }
                else
                {
                    string root = Path.GetPathRoot(GetBucketDir(bucket));
                    DriveInfo di = new DriveInfo(root);
                    if (di.IsReady) avail = di.AvailableFreeSpace;
                }
                if (avail >= 0 && avail < bytesNeeded)
                {
                    error = string.Format("Không đủ dung lượng trống (cần {0} MB, còn {1} MB).",
                        Math.Round(bytesNeeded / 1048576.0, 1),
                        Math.Round(avail / 1048576.0, 1));
                    return false;
                }
            }
            catch (IOException)
            {
                error = "Không thể kiểm tra dung lượng ổ đĩa.";
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                error = "Không có quyền truy cập thư mục lưu tệp.";
                return false;
            }
            catch
            {
                error = "Không thể xác minh dung lượng trống để lưu tệp.";
                return false;
            }
            return true;
        }

        public bool CheckFreeSpace(string bucket, long bytesNeeded, out string error)
        {
            lock (_quotaLock)
            {
                return CheckFreeSpaceCore(bucket, bytesNeeded, null, out error);
            }
        }

        public bool BeginChunkUpload(string bucket, string rawUploadId, string fileName, long totalSize, out string uploadId, out long resumeOffset, out string error)
        {
            return BeginChunkUpload(bucket, rawUploadId, "", fileName, totalSize, out uploadId, out resumeOffset, out error);
        }

        public bool BeginChunkUpload(string bucket, string rawUploadId, string senderKey, string fileName, long totalSize, out string uploadId, out long resumeOffset, out string error)
        {
            string _;
            bool __;
            return BeginChunkUploadInternal(bucket, rawUploadId, senderKey, fileName, totalSize, null, false, out uploadId, out _, out resumeOffset, out __, out error);
        }

        public bool BeginChunkUploadWithToken(string bucket, string rawUploadId, string senderKey, string fileName, long totalSize, string providedToken, out string uploadId, out string uploadToken, out long resumeOffset, out string error)
        {
            bool __;
            return BeginChunkUploadInternal(bucket, rawUploadId, senderKey, fileName, totalSize, providedToken, true, out uploadId, out uploadToken, out resumeOffset, out __, out error);
        }

        public bool BeginChunkUploadWithToken(string bucket, string rawUploadId, string senderKey, string fileName, long totalSize, string providedToken, out string uploadId, out string uploadToken, out long resumeOffset, out bool alreadyCompleted, out string error)
        {
            return BeginChunkUploadInternal(bucket, rawUploadId, senderKey, fileName, totalSize, providedToken, true, out uploadId, out uploadToken, out resumeOffset, out alreadyCompleted, out error);
        }

        private bool BeginChunkUploadInternal(string bucket, string rawUploadId, string senderKey, string fileName, long totalSize, string providedToken, bool enforceTokenOnResume, out string uploadId, out string uploadToken, out long resumeOffset, out bool alreadyCompleted, out string error)
        {
            string cleanSender = SanitizeSenderKey(senderKey);
            bool hasClientId = !string.IsNullOrEmpty(rawUploadId);
            uploadId = hasClientId ? SanitizeUploadId(rawUploadId) : ("srv_" + Guid.NewGuid().ToString("N").Substring(0, 16));
            uploadToken = GenerateSecretToken();
            resumeOffset = 0;
            alreadyCompleted = false;
            error = "";
            if (totalSize < 0)
            {
                error = "Kích thước tệp không hợp lệ.";
                return false;
            }

            string partsDir = GetPartsDir(bucket);
            string safeName = SanitizeFileName(fileName);
            string partPath = Path.Combine(partsDir, uploadId + ".part");
            string metaPath = Path.Combine(partsDir, uploadId + ".meta");
            string donePath = Path.Combine(partsDir, uploadId + ".done");

            if (hasClientId && File.Exists(donePath))
            {
                string doneTok, doneName, doneSender;
                long doneTotal;
                if (TryReadValidDone(bucket, donePath, out doneTok, out doneName, out doneTotal, out doneSender))
                {
                    bool tokOk = !enforceTokenOnResume || FixedTimeEquals(providedToken, doneTok);
                    bool senderOk = SameOwner(doneSender, cleanSender, enforceTokenOnResume);
                    if (tokOk && senderOk && doneTotal == totalSize)
                    {
                        uploadToken = string.IsNullOrEmpty(doneTok) ? uploadToken : doneTok;
                        resumeOffset = doneTotal;
                        alreadyCompleted = true;
                        return true;
                    }
                    // Collision with another session's completed upload -> isolate new upload session
                    uploadId = "srv_" + Guid.NewGuid().ToString("N").Substring(0, 16);
                    partPath = Path.Combine(partsDir, uploadId + ".part");
                    metaPath = Path.Combine(partsDir, uploadId + ".meta");
                }
            }

            if (hasClientId && File.Exists(partPath) && File.Exists(metaPath))
            {
                long existingTotal;
                string existingName;
                string existingSender;
                string existingToken;
                if (TryReadMeta(metaPath, out existingTotal, out existingName, out existingSender, out existingToken))
                {
                    bool tokenMatches = !enforceTokenOnResume || FixedTimeEquals(providedToken, existingToken);
                    if (tokenMatches &&
                        existingTotal == totalSize &&
                        string.Equals(existingName, safeName, StringComparison.OrdinalIgnoreCase) &&
                        SameOwner(existingSender, cleanSender, enforceTokenOnResume))
                    {
                        FileInfo fi = new FileInfo(partPath);
                        if (fi.Length >= 0 && fi.Length <= totalSize)
                        {
                            long remainingNeeded = totalSize - fi.Length;
                            lock (_quotaLock)
                            {
                                if (!CheckFreeSpaceCore(bucket, remainingNeeded, uploadId, out error))
                                {
                                    return false;
                                }
                            }
                            resumeOffset = fi.Length;
                            uploadToken = string.IsNullOrEmpty(existingToken) ? uploadToken : existingToken;
                            return true;
                        }
                    }
                }
            }

            // Preserve partial uploads even when the original metadata cannot be read.
            if (File.Exists(partPath) || File.Exists(metaPath))
            {
                uploadId = "srv_" + Guid.NewGuid().ToString("N").Substring(0, 16);
                partPath = Path.Combine(partsDir, uploadId + ".part");
                metaPath = Path.Combine(partsDir, uploadId + ".meta");
            }

            lock (_quotaLock)
            {
                if (!CheckFreeSpaceCore(bucket, totalSize, uploadId, out error))
                {
                    return false;
                }

                try
                {
                    using (FileStream fs = new FileStream(partPath, FileMode.CreateNew, FileAccess.Write)) { }
                    File.WriteAllText(metaPath, totalSize + "\n" + safeName + "\n" + cleanSender + "\n" + uploadToken, Encoding.UTF8);
                    return true;
                }
                catch (Exception ex)
                {
                    error = "Không thể khởi tạo tệp tạm: " + ex.Message;
                    return false;
                }
            }
        }

        public bool ValidateUploadToken(string bucket, string rawUploadId, string suppliedToken)
        {
            string uploadId = SanitizeUploadId(rawUploadId);
            string partsDir = GetPartsDir(bucket);
            string metaPath = Path.Combine(partsDir, uploadId + ".meta");
            if (File.Exists(metaPath))
            {
                long tSize;
                string fName, sKey, mTok;
                if (TryReadMeta(metaPath, out tSize, out fName, out sKey, out mTok))
                {
                    return !string.IsNullOrEmpty(mTok) && FixedTimeEquals(suppliedToken, mTok);
                }
            }
            string donePath = Path.Combine(partsDir, uploadId + ".done");
            if (File.Exists(donePath))
            {
                string doneTok, doneName, doneSender;
                long doneTotal;
                if (TryReadValidDone(bucket, donePath, out doneTok, out doneName, out doneTotal, out doneSender))
                {
                    return !string.IsNullOrEmpty(doneTok) && FixedTimeEquals(suppliedToken, doneTok);
                }
            }
            return false;
        }

        private static string GenerateSecretToken()
        {
            byte[] buf = new byte[16];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(buf);
            }
            return BitConverter.ToString(buf).Replace("-", "").ToLowerInvariant();
        }

        internal static bool FixedTimeEquals(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            byte[] ba = Encoding.UTF8.GetBytes(a.Trim());
            byte[] bb = Encoding.UTF8.GetBytes(b.Trim());
            if (ba.Length != bb.Length) return false;
            int diff = 0;
            for (int i = 0; i < ba.Length; i++) diff |= ba[i] ^ bb[i];
            return diff == 0;
        }

        private static bool SameOwner(string saved, string current, bool requireToken)
        {
            // The upload secret survives a login cookie rotation. Stable sender IDs must still match.
            return saved == current || (requireToken &&
                (saved.StartsWith("sess_", StringComparison.Ordinal) || saved.StartsWith("session_", StringComparison.Ordinal)) &&
                (current.StartsWith("sess_", StringComparison.Ordinal) || current.StartsWith("session_", StringComparison.Ordinal)));
        }

        private static string SanitizeSenderKey(string rawSender)
        {
            string clean = Regex.Replace(rawSender ?? "", @"[^a-zA-Z0-9_.:-]", "");
            if (clean.Length > 64) clean = clean.Substring(0, 64);
            return string.IsNullOrEmpty(clean) ? "anon" : clean;
        }

        public Dictionary<string, object> GetChunkStatus(string bucket, string rawUploadId)
        {
            string uploadId = SanitizeUploadId(rawUploadId);
            string partsDir = GetPartsDir(bucket);
            string partPath = Path.Combine(partsDir, uploadId + ".part");
            string metaPath = Path.Combine(partsDir, uploadId + ".meta");
            long totalSize = 0;
            string name = "";
            if (File.Exists(partPath) && File.Exists(metaPath) && TryReadMeta(metaPath, out totalSize, out name))
            {
                FileInfo fi = new FileInfo(partPath);
                return new Dictionary<string, object>
                {
                    { "exists", true },
                    { "completed", false },
                    { "id", uploadId },
                    { "fileName", name },
                    { "offset", Math.Min(fi.Length, totalSize) },
                    { "totalSize", totalSize }
                };
            }
            string donePath = Path.Combine(partsDir, uploadId + ".done");
            string doneTok, doneName, doneSender;
            long doneTotal;
            if (File.Exists(donePath) && TryReadValidDone(bucket, donePath, out doneTok, out doneName, out doneTotal, out doneSender))
            {
                return new Dictionary<string, object>
                {
                    { "exists", true },
                    { "completed", true },
                    { "id", uploadId },
                    { "fileName", doneName },
                    { "offset", doneTotal },
                    { "totalSize", doneTotal }
                };
            }
            return new Dictionary<string, object>
            {
                { "exists", false },
                { "completed", false },
                { "id", uploadId },
                { "offset", 0L },
                { "totalSize", 0L }
            };
        }

        public bool WriteChunk(string bucket, string rawUploadId, long offset, byte[] data, out long currentSize, out string error)
        {
            currentSize = 0;
            error = "";
            string uploadId = SanitizeUploadId(rawUploadId);
            string partsDir = GetPartsDir(bucket);
            string partPath = Path.Combine(partsDir, uploadId + ".part");
            string metaPath = Path.Combine(partsDir, uploadId + ".meta");
            if (!File.Exists(metaPath))
            {
                error = "Phiên upload không tồn tại hoặc đã hoàn tất.";
                return false;
            }

            long totalSize;
            string fileName;
            if (!TryReadMeta(metaPath, out totalSize, out fileName))
            {
                error = "Lỗi metadata phiên upload.";
                return false;
            }

            if (offset < 0 || (data != null && offset + data.Length > totalSize))
            {
                error = "Vị trí mảnh dữ liệu vượt quá kích thước tệp.";
                return false;
            }

            try
            {
                using (FileStream fs = new FileStream(partPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                {
                    if (offset != fs.Length)
                    {
                        error = "Sai lệch vị trí mảnh dữ liệu (nhận offset " + offset + ", máy chủ đang có " + fs.Length + ").";
                        currentSize = fs.Length;
                        return false;
                    }
                    fs.Seek(offset, SeekOrigin.Begin);
                    if (data != null && data.Length > 0)
                    {
                        fs.Write(data, 0, data.Length);
                    }
                    fs.Flush();
                    currentSize = fs.Length;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "Lỗi ghi ổ đĩa: " + ex.Message;
                return false;
            }
        }

        public bool FinalizeChunkUpload(string bucket, string rawUploadId, string expectedSha256, out string savedName, out string error)
        {
            bool _, __;
            return FinalizeChunkUpload(bucket, rawUploadId, expectedSha256, out savedName, out _, out __, out error);
        }

        public bool FinalizeChunkUpload(string bucket, string rawUploadId, string expectedSha256, out string savedName, out bool alreadyCompleted, out string error)
        {
            bool _;
            return FinalizeChunkUpload(bucket, rawUploadId, expectedSha256, out savedName, out alreadyCompleted, out _, out error);
        }

        public bool FinalizeChunkUpload(string bucket, string rawUploadId, string expectedSha256, out string savedName, out bool alreadyCompleted, out bool transientError, out string error)
        {
            savedName = "";
            alreadyCompleted = false;
            transientError = false;
            error = "";
            string uploadId = SanitizeUploadId(rawUploadId);
            string partsDir = GetPartsDir(bucket);
            string partPath = Path.Combine(partsDir, uploadId + ".part");
            string metaPath = Path.Combine(partsDir, uploadId + ".meta");
            string donePath = Path.Combine(partsDir, uploadId + ".done");

            if (File.Exists(donePath))
            {
                string doneTok, doneName, doneSender;
                long doneTotal;
                if (TryReadValidDone(bucket, donePath, out doneTok, out doneName, out doneTotal, out doneSender))
                {
                    savedName = doneName;
                    alreadyCompleted = true;
                    return true;
                }
            }

            long totalSize;
            string safeName;
            string senderKey;
            string tok;
            if (!File.Exists(partPath) || !File.Exists(metaPath) || !TryReadMeta(metaPath, out totalSize, out safeName, out senderKey, out tok))
            {
                error = "Không tìm thấy dữ liệu upload để hoàn tất.";
                return false;
            }

            FileInfo fi = new FileInfo(partPath);
            if (fi.Length != totalSize)
            {
                error = string.Format("Tệp chưa đủ dữ liệu ({0}/{1} bytes).", fi.Length, totalSize);
                return false;
            }

            if (!string.IsNullOrEmpty(expectedSha256))
            {
                string actual = ComputeSha256Hex(partPath);
                if (!string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    error = "Kiểm tra toàn vẹn SHA-256 thất bại — tệp bị hỏng trên đường truyền.";
                    try { File.Delete(partPath); File.Delete(metaPath); } catch { }
                    return false;
                }
            }

            string movedFinalPath = null;
            try
            {
                string dir = Path.GetDirectoryName(partsDir);
                string finalPath = MoveToUniquePath(partPath, dir, safeName);
                movedFinalPath = finalPath;
                savedName = Path.GetFileName(finalPath);
                long doneMtimeTicks = 0;
                try { doneMtimeTicks = File.GetLastWriteTimeUtc(finalPath).Ticks; } catch { }

                // Write receipt BEFORE deleting .meta. If receipt write fails, roll back move
                // so the session token and .part remain intact for safe client retry.
                string tmpDone = donePath + ".tmp";
                File.WriteAllText(tmpDone, (tok ?? "") + "\n" + savedName + "\n" + totalSize + "\n" + (senderKey ?? "anon") + "\n" + doneMtimeTicks, Encoding.UTF8);
                if (File.Exists(donePath)) File.Delete(donePath);
                File.Move(tmpDone, donePath);

                try { File.Delete(metaPath); } catch { }
                return true;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(donePath + ".tmp")) File.Delete(donePath + ".tmp"); } catch { }
                if (!string.IsNullOrEmpty(movedFinalPath) && File.Exists(movedFinalPath) && !File.Exists(partPath))
                {
                    try { File.Move(movedFinalPath, partPath); } catch { }
                }
                savedName = "";
                transientError = true;
                error = "Không thể lưu tệp hoặc biên nhận hoàn tất: " + ex.Message;
                return false;
            }
        }

        private bool TryReadValidDone(string bucket, string donePath, out string token, out string savedName, out long totalSize, out string senderKey)
        {
            long doneMtimeTicks;
            if (!TryReadDone(donePath, out token, out savedName, out totalSize, out senderKey, out doneMtimeTicks))
            {
                return false;
            }
            string resolvedPath;
            if (!TryResolveFilePath(bucket, savedName, out resolvedPath))
            {
                try { File.Delete(donePath); } catch { }
                token = "";
                savedName = "";
                totalSize = 0;
                senderKey = "anon";
                return false;
            }
            try
            {
                FileInfo fi = new FileInfo(resolvedPath);
                if (fi.Length != totalSize || (doneMtimeTicks > 0 && fi.LastWriteTimeUtc.Ticks != doneMtimeTicks))
                {
                    try { File.Delete(donePath); } catch { }
                    token = "";
                    savedName = "";
                    totalSize = 0;
                    senderKey = "anon";
                    return false;
                }
            }
            catch
            {
                return false;
            }
            return true;
        }

        private static bool TryReadDone(string donePath, out string token, out string savedName, out long totalSize, out string senderKey, out long mtimeTicks)
        {
            token = "";
            savedName = "";
            totalSize = 0;
            senderKey = "anon";
            mtimeTicks = 0;
            try
            {
                string[] lines = File.ReadAllLines(donePath, Encoding.UTF8);
                if (lines.Length >= 2)
                {
                    token = lines[0].Trim();
                    savedName = lines[1].Trim();
                    if (lines.Length >= 3) long.TryParse(lines[2].Trim(), out totalSize);
                    if (lines.Length >= 4 && !string.IsNullOrEmpty(lines[3].Trim())) senderKey = lines[3].Trim();
                    if (lines.Length >= 5) long.TryParse(lines[4].Trim(), out mtimeTicks);
                    return !string.IsNullOrEmpty(savedName);
                }
            }
            catch { }
            return false;
        }

        public static string ComputeSha256Hex(string filePath)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private static bool TryReadMeta(string metaPath, out long totalSize, out string fileName)
        {
            string s, t;
            return TryReadMeta(metaPath, out totalSize, out fileName, out s, out t);
        }

        private static bool TryReadMeta(string metaPath, out long totalSize, out string fileName, out string senderKey, out string uploadToken)
        {
            totalSize = 0;
            fileName = "";
            senderKey = "anon";
            uploadToken = "";
            try
            {
                string[] lines = File.ReadAllLines(metaPath, Encoding.UTF8);
                if (lines.Length >= 2 && long.TryParse(lines[0].Trim(), out totalSize))
                {
                    fileName = lines[1].Trim();
                    if (lines.Length >= 3 && !string.IsNullOrEmpty(lines[2].Trim()))
                    {
                        senderKey = lines[2].Trim();
                    }
                    if (lines.Length >= 4)
                    {
                        uploadToken = lines[3].Trim();
                    }
                    return !string.IsNullOrEmpty(fileName);
                }
            }
            catch { }
            return false;
        }
    }
}
