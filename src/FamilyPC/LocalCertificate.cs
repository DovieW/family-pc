using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace FamilyPC;

public static class LocalCertificate
{
    public static void Create(Files files,string host)=>Create(files,host,
        OperatingSystem.IsWindows()?LocalVault.Open(files):null,DateTimeOffset.UtcNow);

    internal static void Create(Files files,string host,LocalVault? vault,DateTimeOffset now)
    {
        var pfx=files.PathOf("server.pfx");
        var ca=files.PathOf("FamilyPC.cer");
        Guard.That(!File.Exists(pfx) && !File.Exists(ca),"Certificate already exists. Rotate explicitly.");
        using var issuerKey=RSA.Create(3072);
        var issuerRequest=new CertificateRequest("CN=Family PC "+Guid.NewGuid().ToString("N")[..8],
            issuerKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        issuerRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,true,0,true));
        issuerRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign,true));
        issuerRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(issuerRequest.PublicKey,false));
        using var issuer=issuerRequest.CreateSelfSigned(now.AddMinutes(-10),now.AddYears(8));
        using var certificate=Issue(issuer,host,now);
        if(vault!=null)
        {
            var key=issuer.Export(X509ContentType.Pfx);
            try {LocalVault.WriteAtomic(vault.PathOf("issuer.bin"),vault.Purpose("issuer."+host).Protect(key),false);}
            finally{CryptographicOperations.ZeroMemory(key);}
        }
        LocalVault.WriteAtomic(ca,issuer.Export(X509ContentType.Cert),false);
        WriteLeaf(pfx,certificate,false);
        Console.WriteLine($"Public CA {issuer.Subject}, SHA256 {issuer.GetCertHashString(HashAlgorithmName.SHA256)}");
        Console.WriteLine($"Dashboard https://{host}:8443, renew before {certificate.NotAfter:yyyy-MM-dd}");
    }

    private static X509Certificate2 Issue(X509Certificate2 issuer,string host,DateTimeOffset now)
    {
        Guard.That(issuer.NotAfter.ToUniversalTime()>now.AddDays(365),"Review local trust before renewing.");
        using var serverKey=RSA.Create(3072);
        var request=new CertificateRequest("CN=Family PC",serverKey,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature |
            X509KeyUsageFlags.KeyEncipherment,true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") },false));
        var names=new SubjectAlternativeNameBuilder();
        if(IPAddress.TryParse(host,out var ip))names.AddIpAddress(ip);else names.AddDnsName(host);
        request.CertificateExtensions.Add(names.Build());
        using var issued=request.Create(issuer,now.AddMinutes(-5),now.AddDays(365),RandomNumberGenerator.GetBytes(16));
        return issued.CopyWithPrivateKey(serverKey);
    }

    private static void WriteLeaf(string path,X509Certificate2 certificate,bool overwrite)
    {
        byte[] key=certificate.Export(X509ContentType.Pfx);
        try{LocalVault.WriteAtomic(path,key,overwrite);}
        finally{CryptographicOperations.ZeroMemory(key);}
    }

    internal static bool Renew(Files files,LocalVault vault,string host,DateTimeOffset now)
    {
        var path=files.PathOf("server.pfx");
        using var current=X509CertificateLoader.LoadPkcs12FromFile(path,null,X509KeyStorageFlags.EphemeralKeySet);
        if(current.NotAfter.ToUniversalTime()>now.AddDays(35))return false;
        // External certificates and older, single-use CAs are never replaced.
        using var ca=X509CertificateLoader.LoadCertificateFromFile(files.PathOf("FamilyPC.cer"));
        var key=vault.Purpose("issuer."+host).Unprotect(File.ReadAllBytes(vault.PathOf("issuer.bin")));
        try
        {
            using var issuer=X509CertificateLoader.LoadPkcs12(key,null,X509KeyStorageFlags.EphemeralKeySet);
            using var chain=new X509Chain();
            chain.ChainPolicy.TrustMode=X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(issuer);
            chain.ChainPolicy.RevocationMode=X509RevocationMode.NoCheck;
            chain.ChainPolicy.DisableCertificateDownloads=true;
            chain.ChainPolicy.VerificationTime=current.NotBefore.AddMinutes(1);
            Guard.That(issuer.HasPrivateKey && ca.Equals(issuer) && current.MatchesHostname(host) && chain.Build(current),
                "Review the local trust anchor and LAN name.");
            using var renewed=Issue(issuer,host,now);
            WriteLeaf(path,renewed,true);
            return true;
        }
        finally{CryptographicOperations.ZeroMemory(key);}
    }

    internal static string Health(Files files,DateTimeOffset now)
    {
        using var leaf=X509CertificateLoader.LoadPkcs12FromFile(files.PathOf("server.pfx"),null,X509KeyStorageFlags.EphemeralKeySet);
        bool saved=File.Exists(files.PathOf("private/issuer.bin"));
        bool soon=leaf.NotAfter.ToUniversalTime()<=now.AddDays(saved?30:60);
        string label=$"Dashboard expires {leaf.NotAfter:MMM d, yyyy}";
        if(!saved)return (soon?"Check · ":"")+label+" · manual renewal";
        using var ca=X509CertificateLoader.LoadCertificateFromFile(files.PathOf("FamilyPC.cer"));
        return (soon || ca.NotAfter.ToUniversalTime()<=now.AddDays(400)?"Check · ":"")+label+$" · trust through {ca.NotAfter:yyyy}";
    }
}

internal sealed class DashboardCertificate : IDisposable
{
    private readonly string path,host;
    private X509Certificate2 current;
    private X509Certificate2? previous;
    private DateTime lastWrite;
    private DateTimeOffset checkAt;
    private readonly object gate=new();

    public DashboardCertificate(Files files,string host)
    {
        path=files.PathOf("server.pfx");
        this.host=host;
        lastWrite=File.GetLastWriteTimeUtc(path);
        current=Load();
    }
    private X509Certificate2 Load()
    {
        var cert=X509CertificateLoader.LoadPkcs12FromFile(path,null,
            OperatingSystem.IsWindows()?X509KeyStorageFlags.DefaultKeySet:X509KeyStorageFlags.EphemeralKeySet);
        if(cert.HasPrivateKey && cert.MatchesHostname(host) && cert.NotAfter>DateTime.Now && cert.NotBefore<=DateTime.Now)return cert;
        cert.Dispose();
        throw new InvalidDataException("Check the LAN certificate and name.");
    }
    public X509Certificate2 Select(DateTimeOffset now)
    {
        lock(gate)
        {
            if(now>=checkAt)
            {
                checkAt=now.AddSeconds(15);
                try
                {
                    var modified=File.GetLastWriteTimeUtc(path);
                    if(modified!=lastWrite)
                    {
                        var replacement=Load();
                        previous?.Dispose();
                        previous=current;
                        current=replacement;
                        lastWrite=modified;
                    }
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException or CryptographicException or InvalidDataException)
                { /* Keep serving the last working leaf and retry. The worker reports the file error. */ }
            }
            return current;
        }
    }
    public void Dispose(){lock(gate){current.Dispose();previous?.Dispose();}}
}
