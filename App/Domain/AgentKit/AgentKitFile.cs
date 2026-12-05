namespace App.Domain.AgentKit;

// `Path` is where an agent reads it, inside the archive
public sealed record AgentKitFile(string Name, string Kind, string Path, string Description, string Content)
{
    public const string KindGuidelines = "guidelines";
    public const string KindSkill = "skill";
}
