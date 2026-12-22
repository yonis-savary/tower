using System.Security.Cryptography;
using System.Text;

namespace App.Infrastructure.Push;

// A notification encrypted for one browser (RFC 8291), with the headers its content encoding asks for
public sealed record WebPushMessage(byte[] Body, IReadOnlyDictionary<string, string> Headers)
{
    public const string Aes128Gcm = "aes128gcm";

    // The draft encoding older browsers announce
    public const string AesGcm = "aesgcm";

    const int RecordSize = 4096;


    // `p256dh` and `auth` are the keys of the subscription, base64url
    public static WebPushMessage Encrypt(byte[] plaintext, string p256dh, string auth, string contentEncoding)
    {
        var browserKey = Base64Url.Decode(p256dh);
        var authSecret = Base64Url.Decode(auth);
        if (browserKey.Length != 65 || browserKey[0] != 0x04)
            throw new ArgumentException("The p256dh key of a subscription is an uncompressed P-256 point of 65 bytes");

        using var local = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var localKey = PublicKeyOf(local.ExportParameters(false));
        using var browser = ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = PointOf(browserKey),
            });
        var shared = local.DeriveRawSecretAgreement(browser.PublicKey);
        var salt = RandomNumberGenerator.GetBytes(16);

        return contentEncoding == AesGcm
            ? EncryptAesGcm(plaintext, browserKey, localKey, authSecret, shared, salt)
            : EncryptAes128Gcm(plaintext, browserKey, localKey, authSecret, shared, salt);
    }


    static WebPushMessage EncryptAes128Gcm(
        byte[] plaintext,
        byte[] browserKey,
        byte[] localKey,
        byte[] authSecret,
        byte[] shared,
        byte[] salt)
    {
        var keyInfo = Concat("WebPush: info\0"u8.ToArray(), browserKey, localKey);
        var inputKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, authSecret, keyInfo);
        var contentKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            inputKey,
            16,
            salt,
            "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            inputKey,
            12,
            salt,
            "Content-Encoding: nonce\0"u8.ToArray());

        // One record, ended by the delimiter of the last one
        var encrypted = Seal(contentKey, nonce, Concat(plaintext, [0x02]));
        var header = new byte[16 + 4 + 1];
        salt.CopyTo(header, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16), RecordSize);
        header[20] = (byte)localKey.Length;

        return new WebPushMessage(
            Concat(header, localKey, encrypted),
            new Dictionary<string, string> { ["Content-Encoding"] = Aes128Gcm });
    }


    static WebPushMessage EncryptAesGcm(
        byte[] plaintext,
        byte[] browserKey,
        byte[] localKey,
        byte[] authSecret,
        byte[] shared,
        byte[] salt)
    {
        var inputKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            shared,
            32,
            authSecret,
            "Content-Encoding: auth\0"u8.ToArray());
        var context = Concat(
            "P-256\0"u8.ToArray(),
            [0, (byte)browserKey.Length],
            browserKey,
            [0, (byte)localKey.Length],
            localKey);
        var contentKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            inputKey,
            16,
            salt,
            Concat("Content-Encoding: aesgcm\0"u8.ToArray(), context));
        var nonce = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            inputKey,
            12,
            salt,
            Concat("Content-Encoding: nonce\0"u8.ToArray(), context));

        // Two bytes giving the length of the padding, none here
        var encrypted = Seal(contentKey, nonce, Concat([0, 0], plaintext));

        return new WebPushMessage(
            encrypted,
            new Dictionary<string, string>
            {
                ["Content-Encoding"] = AesGcm,
                ["Encryption"] = $"salt={Base64Url.Encode(salt)}",
                ["Crypto-Key"] = $"dh={Base64Url.Encode(localKey)}",
            });
    }


    static byte[] Seal(byte[] key, byte[] nonce, byte[] plaintext)
    {
        using var aes = new AesGcm(key, 16);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        aes.Encrypt(nonce, plaintext, ciphertext, tag);
        return Concat(ciphertext, tag);
    }


    public static ECPoint PointOf(byte[] uncompressed) =>
        new()
        {
            X = uncompressed[1..33],
            Y = uncompressed[33..65],
        };


    public static byte[] PublicKeyOf(ECParameters parameters) => Concat([0x04], parameters.Q.X!, parameters.Q.Y!);


    static byte[] Concat(params byte[][] parts)
    {
        var all = new byte[parts.Sum(part => part.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(all, offset);
            offset += part.Length;
        }

        return all;
    }


    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
}
