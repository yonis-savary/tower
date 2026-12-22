namespace App.Infrastructure.Push;

public static class Base64Url
{
    public static string Encode(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');


    public static byte[] Decode(string text)
    {
        var standard = text.Trim()
            .TrimEnd('=')
            .Replace('-', '+')
            .Replace('_', '/');
        return Convert.FromBase64String(standard.PadRight(standard.Length + (4 - standard.Length % 4) % 4, '='));
    }
}
