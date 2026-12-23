using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NexLink.Core
{
    internal static class ProcessRunner
    {
        public static bool TryRun(string exe, string args, int timeoutMs, out string output,
            MemoryStream binary = null, CancellationToken cancel = default(CancellationToken))
        {
            var psi = new ProcessStartInfo(exe, args) {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            try
            {
                cancel.ThrowIfCancellationRequested();
                var timer = Stopwatch.StartNew();
                using (var proc = Process.Start(psi))
                using (cancel.Register(delegate { Kill(proc); }))
                {
                    var stderr = proc.StandardError.ReadToEndAsync();
                    var stdout = binary == null ? proc.StandardOutput.ReadToEndAsync() : null;
                    Task read = binary == null ? (Task)stdout : proc.StandardOutput.BaseStream.CopyToAsync(binary);
                    if (!proc.WaitForExit(Math.Max(0, timeoutMs - (int)timer.ElapsedMilliseconds)) ||
                        !Task.WaitAll(new Task[] { read, stderr }, Math.Max(0, timeoutMs - (int)timer.ElapsedMilliseconds), cancel))
                    {
                        Kill(proc);
                        proc.WaitForExit(500);
                        output = "Quá thời gian chờ " + Path.GetFileName(exe);
                        return false;
                    }
                    cancel.ThrowIfCancellationRequested();
                    output = stdout == null ? "" : stdout.Result;
                    if (proc.ExitCode == 0) return true;
                    if (!string.IsNullOrWhiteSpace(stderr.Result)) output = stderr.Result;
                    if (string.IsNullOrWhiteSpace(output)) output = Path.GetFileName(exe) + " (mã " + proc.ExitCode + ")";
                    return false;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
        }

        private static void Kill(Process proc)
        {
            try { if (!proc.HasExited) proc.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
