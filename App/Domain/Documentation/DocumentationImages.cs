using System.Security.Cryptography;
using App.Models;
using Cube.Env;
using Cube.Web.Http;

namespace App.Domain.Documentation;

public sealed class DocumentationImages
{
    public const long MaxSize = 5 * Upload.MB;


    public async Task<DocumentationOutcome<DocImage>> Store(long workspace, long user, string name, Upload image)
    {
        if (image.Size > MaxSize)
            return DocumentationRefusal.ImageTooLarge(image.Size);

        var content = image.ReadAllBytes();
        if (ImageFormat.TypeOf(content) is not { } type)
            return DocumentationRefusal.NotAnImage();

        var file =
            $"{workspace}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12))}.{ImageFormat.Extensions[type]}";
        Files().Write(file, content);

        return await new DocImage
        {
            Workspace = workspace,
            Name = name,
            Type = type,
            Size = content.Length,
            File = file,
            User = user,
            CreatedAt = DateTime.UtcNow,
        }.SaveAsync();
    }


    public async Task<DocImage?> Find(long workspace, long id) =>
        await DocImage.FindAsync(id) is { } image && image.Workspace == workspace ? image : null;


    public byte[] ContentOf(DocImage image) => Files().ReadBytes(image.File);


    public async Task<IReadOnlyList<string>> FilesOf(long workspace) =>
    [
        .. (await DocImage.Select()
            .Where("workspace", workspace)
            .FetchAsync()).Select(image => image.File)
    ];


    public void DeleteFiles(IEnumerable<string> files)
    {
        var storage = Files();
        foreach (var file in files)
            if (storage.IsFile(file))
                storage.Delete(file);
    }


    public static string UrlOf(DocImage image) => $"/api/docs/images/{image.Id}";


    static Storage Files() => Storage.Instance.Child("DocImages");
}
