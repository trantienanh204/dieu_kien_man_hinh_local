using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography.X509Certificates;

namespace NexLink.Core
{
    /// <summary>
    /// Creates or loads a local self-signed PFX certificate for optional HTTPS/WSS LAN streaming
    /// (enables getUserMedia / getDisplayMedia on mobile browsers over LAN).
    /// </summary>
    public static class CertHelper
    {
        public static X509Certificate2 EnsureSelfSignedCert(string dataDir, string[] sanIps, out string error)
        {
            error = null;
            string pfxPath = Path.Combine(dataDir, "nexlink-lan.pfx");
            string password = "nexlink-local-cert";

            if (File.Exists(pfxPath))
            {
                try
                {
                    X509Certificate2 existing = new X509Certificate2(pfxPath, password, X509KeyStorageFlags.Exportable);
                    if (existing.NotAfter > DateTime.Now.AddDays(7))
                    {
                        return existing;
                    }
                }
                catch { }
            }

            try
            {
                Directory.CreateDirectory(dataDir);
                string dnsList = "'localhost','127.0.0.1'";
                if (sanIps != null)
                {
                    for (int i = 0; i < sanIps.Length; i++)
                    {
                        if (!string.IsNullOrEmpty(sanIps[i]))
                        {
                            dnsList += ",'" + sanIps[i].Replace("'", "") + "'";
                        }
                    }
                }

                string script = string.Format(
                    "$ErrorActionPreference='Stop';" +
                    "$c = New-SelfSignedCertificate -DnsName @({0}) -CertStoreLocation 'Cert:\\CurrentUser\\My' -FriendlyName 'NexLink Studio LAN' -NotAfter (Get-Date).AddYears(2);" +
                    "$pw = ConvertTo-SecureString -String '{1}' -Force -AsPlainText;" +
                    "Export-PfxCertificate -Cert $c -FilePath '{2}' -Password $pw | Out-Null;" +
                    "Remove-Item -Path ('Cert:\\CurrentUser\\My\\' + $c.Thumbprint) -Force -ErrorAction SilentlyContinue;",
                    dnsList,
                    password,
                    pfxPath.Replace("'", "''")
                );

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"";
                psi.UseShellExecute = false;
                psi.RedirectStandardError = true;
                psi.RedirectStandardOutput = true;
                psi.CreateNoWindow = true;

                using (Process p = Process.Start(psi))
                {
                    string err = p.StandardError.ReadToEnd();
                    p.WaitForExit(15000);
                    if (p.ExitCode != 0 || !File.Exists(pfxPath))
                    {
                        error = string.IsNullOrEmpty(err) ? "Could not generate self-signed certificate." : err.Trim();
                        return null;
                    }
                }

                return new X509Certificate2(pfxPath, password, X509KeyStorageFlags.Exportable);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }
    }
}
