using System.Text;

namespace App.Infrastructure.Favicons;

// The type a site announces is often wrong for .ico files: the content decides
public static class ImageTypes
{
    static readonly (string Type, byte[] Signature, int Offset)[] Signatures =
    [
        ("image/png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], 0),
        ("image/jpeg", [0xFF, 0xD8, 0xFF], 0),
        ("image/gif", "GIF8"u8.ToArray(), 0),
        ("image/webp", "WEBP"u8.ToArray(), 8),
        ("image/bmp", "BM"u8.ToArray(), 0),
        ("image/vnd.microsoft.icon", [0x00, 0x00, 0x01, 0x00], 0),
    ];


    // null when the content is not an image
    public static string? Of(byte[] content)
    {
        foreach (var (type, signature, offset) in Signatures)
        {
            if (content.Length >= offset + signature.Length
                && content.AsSpan(offset, signature.Length).SequenceEqual(signature))
                return type;
        }

        return IsSvg(content) ? "image/svg+xml" : null;
    }


    static bool IsSvg(byte[] content)
    {
        var start = Encoding.UTF8.GetString(content, 0, Math.Min(content.Length, 4096))
            .TrimStart('﻿', ' ', '\t', '\r', '\n');
        return start.StartsWith('<') && start.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }
}
