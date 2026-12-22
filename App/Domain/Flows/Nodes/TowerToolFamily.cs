using System.Runtime.CompilerServices;
using App.Infrastructure.Mcp;

namespace App.Domain.Flows.Nodes;

// One node per read tool of the MCP server: a flow reads the workspace as an agent would, with the rights of its author
public sealed class TowerToolFamily : IFlowNodeFamily
{
    static readonly ConditionalWeakTable<McpToolCatalog, IReadOnlyList<FlowNodeType>> built = [];

    public IReadOnlyList<FlowNodeType> Types =>
        built.GetValue(
            McpToolCatalog.Instance,
            catalog => [.. catalog.Tools.Where(tool => !tool.Write).Select(tool => new TowerTool(tool))]);
}
