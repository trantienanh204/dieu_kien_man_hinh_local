using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace NexLink.Core
{
    public static class CertHelper
    {
        private static X509Certificate2 LoadPfx(string path, string password)
        {
            try { return new X509Certificate2(path, password, X509KeyStorageFlags.Exportable); }
            catch (CryptographicException ex)
            {
                // Windows cannot open the user key store when the profile is unavailable.
                if (ex.HResult != unchecked((int)0x80070002)) throw;
                return new X509Certificate2(path, password, X509KeyStorageFlags.EphemeralKeySet);
            }
        }

        public static X509Certificate2 EnsureSelfSignedCert(string dataDir, string[] sanIps, out string error)
        {
            error = null;
            string pfxPath = Path.Combine(dataDir, "nexlink-lan.pfx");
            string password = "nexlink-local-cert";

            string tempPath = pfxPath + "." + Guid.NewGuid().ToString("N");
            try
            {
                var ips = new SortedSet<string>(StringComparer.Ordinal) { IPAddress.Loopback.ToString() };
                foreach (string ip in sanIps ?? new string[0])
                {
                    if (!string.IsNullOrWhiteSpace(ip)) ips.Add(IPAddress.Parse(ip).ToString());
                }
                var names = new SubjectAlternativeNameBuilder();
                names.AddDnsName("localhost");
                foreach (string ip in ips) names.AddIpAddress(IPAddress.Parse(ip));
                var san = names.Build();
                if (File.Exists(pfxPath))
                {
                    try
                    {
                        var existing = LoadPfx(pfxPath, password);
                        var oldSan = existing.Extensions[san.Oid.Value];
                        if (existing.HasPrivateKey && existing.NotBefore <= DateTime.Now && existing.NotAfter > DateTime.Now.AddDays(7)
                            && oldSan != null && oldSan.RawData.SequenceEqual(san.RawData)) return existing;
                        existing.Dispose();
                    }
                    catch (CryptographicException) { }
                }

                Directory.CreateDirectory(dataDir);
                using (var key = RSA.Create(2048))
                {
                    var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    request.CertificateExtensions.Add(san);
                    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                        new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
                    using (var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(2)))
                        File.WriteAllBytes(tempPath, cert.Export(X509ContentType.Pfx, password));
                }
                var created = LoadPfx(tempPath, password);
                try
                {
                    if (File.Exists(pfxPath)) File.Replace(tempPath, pfxPath, null);
                    else File.Move(tempPath, pfxPath);
                    return created;
                }
                catch { created.Dispose(); throw; }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
            finally { try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch (IOException) { } }
        }
    }
}
