using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace FamilyPC;

public static class LocalCertificate
{
    // Optional, single-installation issuer. The issuer's private key is never exported.
    public static void Create(Files files, string host)
    {
        var pfx = files.PathOf("server.pfx");
        var ca = files.PathOf("FamilyPC.cer");
        Guard.That(!File.Exists(pfx) && !File.Exists(ca), "Certificate already exists. Rotate explicitly.");
        using var issuerKey = RSA.Create(3072);
        using var serverKey = RSA.Create(3072);
        var now = DateTimeOffset.UtcNow;
        var issuerRequest = new CertificateRequest("CN=Family PC " + Guid.NewGuid().ToString("N")[..8],
            issuerKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        issuerRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        issuerRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        issuerRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(issuerRequest.PublicKey, false));
        using var issuer = issuerRequest.CreateSelfSigned(now.AddMinutes(-10), now.AddDays(390));
        var request = new CertificateRequest("CN=Family PC", serverKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature |
            X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var names = new SubjectAlternativeNameBuilder();
        if (IPAddress.TryParse(host, out var ip)) names.AddIpAddress(ip); else names.AddDnsName(host);
        request.CertificateExtensions.Add(names.Build());
        using var issued = request.Create(issuer, now.AddMinutes(-5), now.AddDays(365), RandomNumberGenerator.GetBytes(16));
        using var certificate = issued.CopyWithPrivateKey(serverKey);
        using (var output = new FileStream(pfx, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            output.Write(certificate.Export(X509ContentType.Pfx));
        File.WriteAllBytes(ca, issuer.Export(X509ContentType.Cert));
        Console.WriteLine($"Public CA {issuer.Subject}, SHA256 {issuer.GetCertHashString(HashAlgorithmName.SHA256)}");
        Console.WriteLine($"Dashboard https://{host}:8443, renew before {certificate.NotAfter:yyyy-MM-dd}");
    }
}
