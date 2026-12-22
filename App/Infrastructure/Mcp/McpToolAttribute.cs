namespace App.Infrastructure.Mcp;

[AttributeUsage(AttributeTargets.Method)]
public sealed class McpToolAttribute(string name, bool write = false) : Attribute
{
    public string Name { get; } = name;

    public bool Write { get; } = write;
}
