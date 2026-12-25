using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace TouchTechLab.Security;

/// <summary>
/// Manages local X.509 certificate generation for TLS 1.2/1.3 transport and anti-rogue-server certificate pinning.
/// </summary>
public static class LabCertificateAuthority
{
    public static X509Certificate2 CreateSelfSignedServerCertificate(string serverCommonName = "TouchTechLab-Server", int validYears = 5)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            $"CN={serverCommonName}, O=TouchTech Lab, OU=LAN Controller",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false)); // Server Authentication

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddDnsName(serverCommonName);
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        sanBuilder.AddIpAddress(IPAddress.IPv6Loopback);
        req.CertificateExtensions.Add(sanBuilder.Build());

        var now = DateTimeOffset.UtcNow;
        using var cert = req.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(validYears));

        // Re-import via PFX so private key is cleanly exportable and usable by SslStream on Windows & Linux
        byte[] pfxBytes = cert.Export(X509ContentType.Pfx);
        return new X509Certificate2(pfxBytes, (string?)null, X509KeyStorageFlags.Exportable);
    }

    public static X509Certificate2 LoadOrCreateServerCertificate(string pfxPath, string password)
    {
        if (File.Exists(pfxPath))
        {
            return new X509Certificate2(pfxPath, password, X509KeyStorageFlags.Exportable);
        }

        string? dir = Path.GetDirectoryName(pfxPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var cert = CreateSelfSignedServerCertificate();
        byte[] pfx = cert.Export(X509ContentType.Pfx, password);
        File.WriteAllBytes(pfxPath, pfx);
        return new X509Certificate2(pfx, password, X509KeyStorageFlags.Exportable);
    }

    public static string GetSha256Thumbprint(X509Certificate2 certificate)
    {
        return certificate.GetCertHashString(HashAlgorithmName.SHA256);
    }

    public static bool ValidatePinnedThumbprint(X509Certificate? remoteCertificate, string? expectedSha256Thumbprint)
    {
        if (remoteCertificate is null || string.IsNullOrWhiteSpace(expectedSha256Thumbprint))
        {
            return false;
        }

        using var cert2 = new X509Certificate2(remoteCertificate);
        string actual = GetSha256Thumbprint(cert2);
        return string.Equals(actual, expectedSha256Thumbprint.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public static string SignDataWithCertificate(X509Certificate2 serverCert, byte[] data)
    {
        using var rsa = serverCert.GetRSAPrivateKey()
            ?? throw new InvalidOperationException("Server certificate does not contain an RSA private key.");
        byte[] sig = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        return Convert.ToBase64String(sig);
    }

    public static bool VerifyDataWithCertificate(X509Certificate2 cert, byte[] data, string signatureBase64)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64))
        {
            return false;
        }

        using var rsa = cert.GetRSAPublicKey();
        if (rsa is null)
        {
            return false;
        }

        try
        {
            byte[] sig = Convert.FromBase64String(signatureBase64);
            return rsa.VerifyData(data, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }
        catch
        {
            return false;
        }
    }
}
