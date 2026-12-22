using System.Buffers.Binary;

namespace App.Domain.Documentation;

// The type of an image, read from its header the way PHP's getimagesizefromstring() does: a known signature followed
// by a header that gives the image a size. No SVG: it can carry scripts
public static class ImageFormat
{
    public static readonly IReadOnlyDictionary<string, string> Extensions = new Dictionary<string, string>
    {
        ["image/png"] = "png",
        ["image/jpeg"] = "jpg",
        ["image/gif"] = "gif",
        ["image/webp"] = "webp",
    };


    public static string? TypeOf(ReadOnlySpan<byte> content)
    {
        if (IsPng(content))
            return "image/png";
        if (IsGif(content))
            return "image/gif";
        if (IsWebp(content))
            return "image/webp";
        if (IsJpeg(content))
            return "image/jpeg";

        return null;
    }


    // The IHDR chunk comes first and gives the size
    static bool IsPng(ReadOnlySpan<byte> content) =>
        content.Length >= 24
        && content[..8].SequenceEqual(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A })
        && content[12..16].SequenceEqual("IHDR"u8)
        && BinaryPrimitives.ReadUInt32BigEndian(content[16..20]) > 0
        && BinaryPrimitives.ReadUInt32BigEndian(content[20..24]) > 0;


    static bool IsGif(ReadOnlySpan<byte> content) =>
        content.Length >= 10
        && (content[..6].SequenceEqual("GIF87a"u8) || content[..6].SequenceEqual("GIF89a"u8))
        && BinaryPrimitives.ReadUInt16LittleEndian(content[6..8]) > 0
        && BinaryPrimitives.ReadUInt16LittleEndian(content[8..10]) > 0;


    static bool IsWebp(ReadOnlySpan<byte> content)
    {
        if (content.Length < 30 || !content[..4].SequenceEqual("RIFF"u8) || !content[8..12].SequenceEqual("WEBP"u8))
            return false;

        var chunk = content[12..16];
        if (chunk.SequenceEqual("VP8 "u8))
            return content[23] == 0x9D && content[24] == 0x01 && content[25] == 0x2A
                   && (BinaryPrimitives.ReadUInt16LittleEndian(content[26..28]) & 0x3FFF) > 0
                   && (BinaryPrimitives.ReadUInt16LittleEndian(content[28..30]) & 0x3FFF) > 0;

        return chunk.SequenceEqual("VP8L"u8) ? content[20] == 0x2F : chunk.SequenceEqual("VP8X"u8);
    }


    // Walks the segments up to a start of frame, which gives the size
    static bool IsJpeg(ReadOnlySpan<byte> content)
    {
        if (content.Length < 4 || content[0] != 0xFF || content[1] != 0xD8 || content[2] != 0xFF)
            return false;

        var offset = 2;
        while (offset + 4 <= content.Length)
        {
            if (content[offset] != 0xFF)
                return false;

            var marker = content[offset + 1];
            if (marker == 0xFF)
            {
                offset++;
                continue;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(content[(offset + 2)..(offset + 4)]);
            if (length < 2)
                return false;

            // SOF0 to SOF15, but DHT (C4), JPG (C8) and DAC (CC)
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                return offset + 9 <= content.Length
                       && BinaryPrimitives.ReadUInt16BigEndian(content[(offset + 5)..(offset + 7)]) > 0
                       && BinaryPrimitives.ReadUInt16BigEndian(content[(offset + 7)..(offset + 9)]) > 0;

            offset += 2 + length;
        }

        return false;
    }
}
