using System.IO.Compression;
using System.Text.RegularExpressions;
using App.Domain.AccessKeys.Connector;

namespace App.Domain.AgentKit;

public sealed partial class AgentKitService(AgentKitConfiguration configuration, ConnectorPackager connector)
{
    public const string ArchiveName = "tower-agent-kit.zip";
    public const string ConnectorName = "tower-connector.pyz";


    // The guidelines (tower_*.md) first, then the skills (skills/tower-*/SKILL.md), each by name
    public IReadOnlyList<AgentKitFile> Files()
    {
        var root = configuration.Directory;
        var files = new List<AgentKitFile>();
        if (!Directory.Exists(root))
            return files;

        foreach (var file in Directory.GetFiles(root, "tower_*.md").Order(StringComparer.Ordinal))
        {
            var content = File.ReadAllText(file);
            files.Add(
                new AgentKitFile(
                    Path.GetFileNameWithoutExtension(file),
                    AgentKitFile.KindGuidelines,
                    Path.GetFileName(file),
                    FirstHeadingOf(content),
                    content));
        }

        var skills = Path.Combine(root, "skills");
        foreach (var folder in Directory.Exists(skills)
                     ? Directory.GetDirectories(skills, "tower-*")
                         .Order(StringComparer.Ordinal)
                         .ToArray()
                     : [])
        {
            var file = Path.Combine(folder, "SKILL.md");
            if (!File.Exists(file))
                continue;

            var content = File.ReadAllText(file);
            var name = Path.GetFileName(folder);
            files.Add(
                new AgentKitFile(
                    name,
                    AgentKitFile.KindSkill,
                    $"skills/{name}/SKILL.md",
                    DescriptionOf(content),
                    content));
        }

        return files;
    }


    // By the names listed only: a name never becomes a path
    public AgentKitFile? Find(string name) => Files().FirstOrDefault(file => file.Name == name);


    // Every file at its path, and the connector when it is built into the image, in memory
    public byte[] Archive()
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var file in Files())
            {
                using var writer = new StreamWriter(archive.CreateEntry(file.Path).Open());
                writer.Write(file.Content);
            }

            if (connector.IsAvailable)
                archive.CreateEntryFromFile(connector.ArchivePath, ConnectorName);
        }

        return buffer.ToArray();
    }


    // The `description:` line of the YAML front matter that opens a skill
    static string DescriptionOf(string skill) =>
        SkillDescription().Match(skill) is { Success: true } match ? match.Groups[1].Value : "";


    static string FirstHeadingOf(string markdown) =>
        FirstHeading().Match(markdown) is { Success: true } match ? match.Groups[1].Value : "";


    [GeneratedRegex(
        @"\A---\r?\n.*?^description:[ \t]*(.+?)[ \t]*\r?$.*?^---\r?$",
        RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex SkillDescription();


    [GeneratedRegex(@"^#[ \t]+(.+?)[ \t]*\r?$", RegexOptions.Multiline)]
    private static partial Regex FirstHeading();
}
