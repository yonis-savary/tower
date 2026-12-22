using System.Buffers.Binary;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using App.Infrastructure.Favicons;
using App.Models;
using Cube.Env;
using Cube.Web.Http;

namespace App.Domain.Workspaces;

// The icon of a workspace: an image uploaded by a member, else the logo of Tower in the workspace color
public sealed partial class WorkspaceIconService
{
    public const long MaxSize = Upload.MB;

    // The color of Tower, for a workspace without one: keep it in sync with Frontend/src/components/TowerLogo.vue
    public const string DefaultColor = "#2190FF";

    static readonly IReadOnlyDictionary<string, string> Extensions =
        new Dictionary<string, string>
        {
            ["image/png"] = "png",
            ["image/jpeg"] = "jpg",
        };

    // Same drawing as Frontend/public/favicon.svg, `{color}` standing for its accent
    const string Logo = """
                        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512" width="512" height="512">
                          <rect width="512" height="512" rx="112" fill="{color}"/>
                          <g fill="#FFFFFF">
                            <rect x="128" y="108" width="52" height="70" rx="12"/>
                            <rect x="230" y="108" width="52" height="70" rx="12"/>
                            <rect x="332" y="108" width="52" height="70" rx="12"/>
                            <rect x="128" y="150" width="256" height="63.752" rx="16"/>
                            <rect x="188" y="186" width="136" height="228" rx="18.133"/>
                          </g>
                          <g fill="{color}">
                            <rect x="246.933" y="256" width="18.133" height="44" rx="9.067" ry="8"/>
                            <path d="M224.267 414 V370 a31.733 28 0 0 1 63.467 0 V414 Z"/>
                          </g>
                        </svg>
                        """;


    // The type read from the content, null when it is not a PNG or a JPEG image with dimensions
    public string? TypeOf(byte[] content) => IsPng(content) ? "image/png" : IsJpeg(content) ? "image/jpeg" : null;


    public async Task<Workspace> Set(Workspace workspace, byte[] content, string type, Storage? storage = null)
    {
        storage = IconStorage(storage);
        var name = $"{workspace.Id}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}.{Extensions[type]}";
        storage.Write(name, content);

        DeleteFile(workspace, storage);
        workspace.Icon = name;
        return await workspace.SaveAsync();
    }


    public async Task<Workspace> Remove(Workspace workspace, Storage? storage = null)
    {
        DeleteFile(workspace, storage);
        workspace.Icon = null;
        return await workspace.SaveAsync();
    }


    // The stored image only, the row is left as is: for a workspace being deleted
    public void DeleteFile(Workspace workspace, Storage? storage = null)
    {
        storage = IconStorage(storage);
        if (workspace.Icon is { } icon && storage.IsFile(icon))
            storage.Delete(icon);
    }


    public Favicon Of(Workspace workspace, Storage? storage = null)
    {
        storage = IconStorage(storage);
        if (workspace.Icon is { } icon && storage.IsFile(icon))
        {
            var type = Extensions.FirstOrDefault(entry => entry.Value == Path.GetExtension(icon).TrimStart('.')).Key;
            return new Favicon(type ?? "application/octet-stream", File: storage.GetPath(icon));
        }

        var color = SecurityElement.Escape(workspace.AccentColor ?? DefaultColor);
        return new Favicon("image/svg+xml", Text: Logo.Replace("{color}", color) + "\n");
    }


    public async Task<Favicon?> OfPublicFile(string file, Storage? storage = null)
    {
        if (!PublicFileName().IsMatch(file))
            return null;

        return await Workspace.FindWhereAsync(new Dictionary<string, object?> { ["icon"] = file }) is { } workspace
            ? Of(workspace, storage)
            : null;
    }


    // The address of the uploaded image, open without a session: a push notification shows it
    public string? PublicPath(Workspace workspace) =>
        workspace.Icon is { } icon ? $"/api/workspace-icons/{Uri.EscapeDataString(icon)}" : null;


    // Changes whenever Of() would answer something else: it busts the browser cache of the icon
    public string Version(Workspace workspace) =>
        workspace.Icon is { } icon
            ? Path.GetFileNameWithoutExtension(icon)
            : (workspace.AccentColor ?? DefaultColor).TrimStart('#');


    static Storage IconStorage(Storage? storage) => (storage ?? Storage.Instance).Child("WorkspaceIcons");


    // A valid signature followed by anything else is not an image: the header must give dimensions
    static bool IsPng(byte[] content) =>
        content.Length >= 24
        && content.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
        && content.AsSpan(12, 4).SequenceEqual("IHDR"u8)
        && BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(16)) > 0
        && BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(20)) > 0;


    static bool IsJpeg(byte[] content)
    {
        if (content.Length < 4 || content[0] != 0xFF || content[1] != 0xD8)
            return false;

        var offset = 2;
        while (offset + 9 <= content.Length && content[offset] == 0xFF)
        {
            var marker = content[offset + 1];
            var length = BinaryPrimitives.ReadUInt16BigEndian(content.AsSpan(offset + 2));
            if (IsStartOfFrame(marker))
                return BinaryPrimitives.ReadUInt16BigEndian(content.AsSpan(offset + 5)) > 0
                       && BinaryPrimitives.ReadUInt16BigEndian(content.AsSpan(offset + 7)) > 0;
            if (length < 2)
                return false;

            offset += 2 + length;
        }

        return false;
    }


    // SOF0 to SOF15, except DHT (C4), JPG (C8) and DAC (CC), which share the range
    static bool IsStartOfFrame(byte marker) => marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC);


    // The random part of the file name is all that guards its public address: 64 bits before, 128 since
    [GeneratedRegex(@"^\d+-(?:[0-9a-f]{16}|[0-9a-f]{32})\.(?:png|jpg)$")]
    private static partial Regex PublicFileName();
}
