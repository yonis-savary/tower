using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using App.Infrastructure.Push;

namespace Tests.Domain;

// Decrypts as a browser would (RFC 8291 and its aesgcm draft): what Tower encrypts must read back
public sealed class WebPushTest
{
    readonly ECDiffieHellman browser = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
    readonly byte[] auth = RandomNumberGenerator.GetBytes(16);

    byte[] BrowserKey => WebPushMessage.PublicKeyOf(browser.ExportParameters(false));


    [Fact]
    public void AnAes128GcmMessageIsReadByTheBrowser()
    {
        var message = WebPushMessage.Encrypt(
            """{"title":"Déployé"}"""u8.ToArray(),
            Base64Url.Encode(BrowserKey),
            Base64Url.Encode(auth),
            WebPushMessage.Aes128Gcm);
        var body = message.Body;

        Assert.Equal("aes128gcm", message.Headers["Content-Encoding"]);
        var salt = body[..16];
        Assert.Equal(4096u, BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(16)));
        var serverKey = body[21..(21 + body[20])];

        var inputKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Shared(serverKey),
            32,
            auth,
            [.. "WebPush: info\0"u8, .. BrowserKey, .. serverKey]);
        var plaintext = Open(
            HKDF.DeriveKey(HashAlgorithmName.SHA256, inputKey, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray()),
            HKDF.DeriveKey(HashAlgorithmName.SHA256, inputKey, 12, salt, "Content-Encoding: nonce\0"u8.ToArray()),
            body[(21 + body[20])..]);

        Assert.Equal(0x02, plaintext[^1]);
        Assert.Equal("""{"title":"Déployé"}""", Encoding.UTF8.GetString(plaintext[..^1]));
    }


    [Fact]
    public void AnAesGcmMessageIsReadByTheBrowser()
    {
        var message = WebPushMessage.Encrypt(
            "hello"u8.ToArray(),
            Base64Url.Encode(BrowserKey),
            Base64Url.Encode(auth),
            WebPushMessage.AesGcm);

        var salt = Base64Url.Decode(message.Headers["Encryption"]["salt=".Length..]);
        var serverKey = Base64Url.Decode(message.Headers["Crypto-Key"]["dh=".Length..]);
        var inputKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Shared(serverKey),
            32,
            auth,
            "Content-Encoding: auth\0"u8.ToArray());
        byte[] context = [.. "P-256\0"u8, 0, 65, .. BrowserKey, 0, 65, .. serverKey];
        var plaintext = Open(
            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                inputKey,
                16,
                salt,
                [.. "Content-Encoding: aesgcm\0"u8, .. context]),
            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                inputKey,
                12,
                salt,
                [.. "Content-Encoding: nonce\0"u8, .. context]),
            message.Body);

        Assert.Equal("hello", Encoding.UTF8.GetString(plaintext[2..]));
    }


    [Fact]
    public void TheVapidTokenIsSignedForTheOriginOfThePushService()
    {
        var (publicKey, privateKey) = Vapid.CreateKeys();
        var configuration = new PushConfiguration(publicKey, privateKey, "mailto:admin@example.com");

        var token = Vapid.TokenFor(new Uri("https://fcm.googleapis.com/fcm/send/abc"), configuration, DateTime.UtcNow)
            .Split('.');

        var claims = JsonDocument.Parse(Base64Url.Decode(token[1])).RootElement;
        Assert.Equal("https://fcm.googleapis.com", claims.GetProperty("aud").GetString());
        Assert.Equal("mailto:admin@example.com", claims.GetProperty("sub").GetString());
        using var verifier = ECDsa.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = WebPushMessage.PointOf(Base64Url.Decode(publicKey)),
            });
        Assert.True(
            verifier.VerifyData(
                Encoding.ASCII.GetBytes($"{token[0]}.{token[1]}"),
                Base64Url.Decode(token[2]),
                HashAlgorithmName.SHA256));
    }


    byte[] Shared(byte[] serverKey)
    {
        using var server = ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = WebPushMessage.PointOf(serverKey),
            });
        return browser.DeriveRawSecretAgreement(server.PublicKey);
    }


    static byte[] Open(byte[] key, byte[] nonce, byte[] sealedText)
    {
        using var aes = new AesGcm(key, 16);
        var plaintext = new byte[sealedText.Length - 16];
        aes.Decrypt(nonce, sealedText[..^16], sealedText[^16..], plaintext);
        return plaintext;
    }
}
