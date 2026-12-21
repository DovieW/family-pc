using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace FamilyPC;

public sealed record PushAddress(string Endpoint,string P256dh,string Auth)
{
    internal Uri Destination()
    {
        if(Endpoint.Length>2048 || !Uri.TryCreate(Endpoint,UriKind.Absolute,out var url) ||
            url.Scheme!=Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length!=0 ||
            url.Query.Length!=0 || url.Fragment.Length!=0 || url.AbsolutePath.Length<10 ||
            url.Host is not ("web.push.apple.com" or "fcm.googleapis.com" or "updates.push.services.mozilla.com"))
            throw new InvalidDataException("Use a supported Apple, Chrome or Firefox Web Push subscription.");
        return url;
    }

    internal (byte[] Public,byte[] Secret) Decode()
    {
        Guard.That(P256dh.Length<=90 && Auth.Length<=24,"Invalid phone subscription.");
        var key=WebEncoders.Base64UrlDecode(P256dh);
        var secret=WebEncoders.Base64UrlDecode(Auth);
        Guard.That(key is [4,..] && key.Length==65 && secret.Length==16,"Check the phone subscription.");
        return (key,secret);
    }

    public void Validate()
    {
        _=Destination();
        var (key,_)=Decode();
        try {using var recipient=WebPush.Recipient(key);}
        catch(CryptographicException){throw new InvalidDataException("Subscribe again on this phone.");}
    }
}

internal sealed record PushNotice(string Title,string Body,string Route,string Tag,int Badge);

internal static class WebPush
{
    internal static ECDsa Open(Files files,LocalVault vault)
    {
        var path=vault.PathOf("push.bin");
        var protector=vault.Purpose("application-server");
        var signing=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            if(!File.Exists(path))
            {
                var key=signing.ExportPkcs8PrivateKey();
                try{LocalVault.WriteAtomic(path,protector.Protect(key),false);}
                finally{CryptographicOperations.ZeroMemory(key);}
            }
            else
            {
                var key=protector.Unprotect(File.ReadAllBytes(path));
                try{signing.ImportPkcs8PrivateKey(key,out _);}
                finally{CryptographicOperations.ZeroMemory(key);}
            }
            var encoded=WebEncoders.Base64UrlEncode(Point(signing.ExportParameters(false)));
            Files.Write(files.PathOf("push-public.json"),encoded);
            return signing;
        }
        catch{signing.Dispose();throw;}
    }

    internal static byte[] Point(ECParameters key)=>[4,..key.Q.X!,..key.Q.Y!];
    internal static ECDiffieHellman Recipient(byte[] key)=>ECDiffieHellman.Create(new ECParameters
    {
        Curve=ECCurve.NamedCurves.nistP256,Q=new(){X=key[1..33],Y=key[33..]}
    });

    // RFC 8291, section 3.4, using the platform P-256, HKDF and AES-GCM APIs.
    // Single final record. There is no plaintext fallback.
    private static byte[] Body(PushAddress target,PushNotice notice)
    {
        var payload=JsonSerializer.SerializeToUtf8Bytes(notice,ChromeRequests.Json);
        Guard.That(payload.Length<=3000,"Notification too long.");
        var (recipientKey,auth)=target.Decode();
        using var recipient=Recipient(recipientKey);
        using var sender=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        byte[] publicKey=Point(sender.ExportParameters(false));
        var salt=RandomNumberGenerator.GetBytes(16);
        var shared=sender.DeriveRawSecretAgreement(recipient.PublicKey);
        byte[]? material=null,key=null;
        try
        {
            material=HKDF.DeriveKey(HashAlgorithmName.SHA256,shared,32,auth,[.."WebPush: info\0"u8,..recipientKey,..publicKey]);
            key=HKDF.DeriveKey(HashAlgorithmName.SHA256,material,16,salt,"Content-Encoding: aes128gcm\0"u8.ToArray());
            var nonce=HKDF.DeriveKey(HashAlgorithmName.SHA256,material,12,salt,"Content-Encoding: nonce\0"u8.ToArray());
            byte[] record=[..payload,2];
            var body=new byte[86+record.Length+16];
            salt.CopyTo(body,0);
            BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(16),4096);
            body[20]=65;
            publicKey.CopyTo(body,21);
            using var cipher=new AesGcm(key,16);
            cipher.Encrypt(nonce,record,body.AsSpan(86,record.Length),body.AsSpan(86+record.Length,16));
            return body;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(shared);
            CryptographicOperations.ZeroMemory(auth);
            if(material!=null)CryptographicOperations.ZeroMemory(material);
            if(key!=null)CryptographicOperations.ZeroMemory(key);
        }
    }

    internal static HttpRequestMessage Request(ECDsa signing,PushAddress target,PushNotice notice,DateTimeOffset now)
    {
        var url=target.Destination();
        string Encode(object value)=>WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(value));
        var jwt=Encode(new{typ="JWT",alg="ES256"})+"."+Encode(new
        {
            aud=url.GetLeftPart(UriPartial.Authority),exp=now.AddHours(6).ToUnixTimeSeconds(),
            sub="https://github.com/DovieW/family-pc"
        });
        byte[] signature=signing.SignData(Encoding.ASCII.GetBytes(jwt),HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        var request=new HttpRequestMessage(HttpMethod.Post,url){Content=new ByteArrayContent(Body(target,notice))};
        request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
        request.Content.Headers.ContentEncoding.Add("aes128gcm");
        request.Headers.Authorization=new AuthenticationHeaderValue("vapid","t="+jwt+"."+WebEncoders.Base64UrlEncode(signature)+
            ", k="+WebEncoders.Base64UrlEncode(Point(signing.ExportParameters(false))));
        request.Headers.Add("TTL","900");
        request.Headers.Add("Urgency","normal");
        return request;
    }
}
