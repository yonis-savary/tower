using System.Security.Cryptography;
using System.Text.Json.Nodes;
using App.Domain.AccessKeys;
using App.Domain.Flows.Nodes;
using App.Domain.Histories;
using App.Models;
using Cube.Data;
using Cube.Data.Sql;

namespace App.Domain.Flows;

// `listen` is derived from the triggers on every save, so that an event finds its flows without reading their graphs.
// A private flow is seen by its author alone, and stays out of the shared history
public sealed class FlowService(AccessKeyService keys, HistoryService history, FlowSecretService secrets)
{
    public const int MaxFlows = 100;
    public const int MaxNameLength = 100;
    const string CopySuffix = " (copy)";
    public const int MaxGraphBytes = 262144;
    public const int KeptRuns = 50;


    public Task<Bunch<Flow>> FlowsOf(long workspace, long user) =>
        Flow.Select()
            .Where("workspace", workspace)
            .WhereGroup(VisibleTo(user))
            .Order("name", "ASC")
            .Order("id", "ASC")
            .ToBunchAsync();


    public Task<Flow?> Find(long workspace, long id) =>
        Flow.FindWhereAsync(
            new Dictionary<string, object?>
            {
                ["id"] = id,
                ["workspace"] = workspace,
            });


    public Task<Flow?> FindVisible(long workspace, long id, long user) =>
        Flow.Select()
            .Where("id", id)
            .Where("workspace", workspace)
            .WhereGroup(VisibleTo(user))
            .FirstAsync();


    public async Task<int> CountOf(long workspace) =>
        (int)await Flow.Select()
            .Where("workspace", workspace)
            .CountAsync();


    // `graph` passed FlowGraphCheck
    public async Task<Flow> Create(long workspace, long user, string name, string graph, bool enabled, bool isPrivate)
    {
        var now = DateTime.UtcNow;
        var flow = await Fill(
                new Flow
                {
                    Workspace = workspace,
                    User = user,
                    Enabled = enabled,
                    Private = isPrivate,
                    CreatedAt = now,
                },
                name,
                await WithHookKeys(null, graph))
            .SaveAsync();
        await SaveHooks(flow);
        await Log(flow, "flow.created", user);

        return flow;
    }


    // A copy waits, paused, for the secrets of its source and for its triggers to be told apart from theirs
    public Task<Flow> Duplicate(Flow source, long user, string? name = null) =>
        Create(source.Workspace, user, name ?? CopyNameOf(source.Name), source.Graph, enabled: false, source.Private);


    public Task<Flow> Import(long workspace, long user, FlowCode code, string? name = null) =>
        Create(workspace, user, name ?? code.Name, code.Graph, enabled: false, isPrivate: false);


    public async Task<Flow> Update(Flow flow, long user, string name, string graph, bool enabled, bool isPrivate)
    {
        var wasEnabled = flow.Enabled;
        flow.Enabled = enabled;
        flow.Private = isPrivate;
        await Fill(flow, name, await WithHookKeys(flow, graph)).SaveAsync();
        await SaveHooks(flow);

        var type = wasEnabled == enabled ? "flow.updated" : enabled ? "flow.enabled" : "flow.disabled";
        await Log(flow, type, user);

        return flow;
    }


    public async Task Delete(Flow flow, long user)
    {
        await FlowRun.Delete()
            .Where("flow", flow.Id)
            .ExecuteAsync();
        await FlowHook.Delete()
            .Where("flow", flow.Id)
            .ExecuteAsync();
        await ApiToken.Delete()
            .Where("flow", flow.Id)
            .ExecuteAsync();
        await secrets.DeleteAllOf(flow);
        await Flow.DeleteIdAsync(flow.Id);
        await Log(flow, "flow.deleted", user);
    }


    public async Task DeleteAllOf(long workspace)
    {
        await secrets.DeleteAllOfWorkspace(workspace);
        foreach (var flow in await Flow.Select()
                     .Where("workspace", workspace)
                     .FetchAsync())
        {
            await FlowRun.Delete()
                .Where("flow", flow.Id)
                .ExecuteAsync();
            await FlowHook.Delete()
                .Where("flow", flow.Id)
                .ExecuteAsync();
            await ApiToken.Delete()
                .Where("flow", flow.Id)
                .ExecuteAsync();
        }

        await Flow.Delete()
            .Where("workspace", workspace)
            .ExecuteAsync();
    }


    // Asked for every event: it is only queued when a flow may answer it
    public async Task<bool> MayRun(long workspace, string @event) =>
        (await ListeningFlows(workspace, @event)).Count > 0;


    public async Task<IReadOnlyList<Flow>> ListeningFlows(long workspace, string @event) =>
    [
        .. (await Flow.Select()
            .Where("workspace", workspace)
            .Where("enabled", true)
            .Order("id", "ASC")
            .FetchAsync())
        .Where(flow => keys.Listens(flow.ListenPatterns, @event))
    ];


    public Task<Bunch<Flow>> EnabledFlows() =>
        Flow.Select()
            .Where("enabled", true)
            .Order("id", "ASC")
            .ToBunchAsync();


    public Task<FlowHook?> FindHook(string key) =>
        FlowHook.FindWhereAsync(new Dictionary<string, object?> { ["key"] = key });


    public Task<Bunch<FlowHook>> HooksOf(Flow flow) =>
        FlowHook.Select()
            .Where("flow", flow.Id)
            .Order("id", "ASC")
            .ToBunchAsync();


    public Task<Bunch<FlowRun>> RunsOf(Flow flow) =>
        FlowRun.Select()
            .Where("flow", flow.Id)
            .Order("id", "DESC")
            .WithLimit(KeptRuns)
            .ToBunchAsync();


    public Task<FlowRun?> LastRunOf(Flow flow) =>
        FlowRun.Select()
            .Where("flow", flow.Id)
            .Order("id", "DESC")
            .FirstAsync();


    public async Task<bool> DeleteRun(Flow flow, long run) =>
        await FlowRun.Delete()
            .Where("flow", flow.Id)
            .Where("id", run)
            .ExecuteAsync() > 0;


    public Task ClearRuns(Flow flow) =>
        FlowRun.Delete()
            .Where("flow", flow.Id)
            .ExecuteAsync();


    public async Task Record(FlowRun run)
    {
        await run.SaveAsync();
        var kept = await FlowRun.Select()
            .Where("flow", run.Flow)
            .Order("id", "DESC")
            .WithLimit(KeptRuns)
            .FetchAsync();
        if (kept.Count == KeptRuns)
            await FlowRun.Delete()
                .Where("flow", run.Flow)
                .Where("id", kept[^1].Id, "<")
                .ExecuteAsync();
    }


    // A webhook trigger keeps its key unless another node, here or in another flow, holds it already: a copied node
    // gets a URL of its own
    static async Task<string> WithHookKeys(Flow? flow, string graph)
    {
        var root = JsonNode.Parse(graph)!.AsObject();
        var seen = new HashSet<string>();
        foreach (var node in root["nodes"]?.AsArray().OfType<JsonObject>() ?? [])
        {
            if (node["type"]?.GetValue<string>() != WebhookReceived.TypeName)
                continue;

            var inputs = node["inputs"] as JsonObject ?? [];
            node["inputs"] = inputs;
            var key = FlowValues.Text(inputs["key"]);
            if (key.Length != 64 || !seen.Add(key) || await KeyTakenElsewhere(flow, key))
                inputs["key"] = NewKey();
            seen.Add(FlowValues.Text(inputs["key"]));
        }

        return root.ToJsonString();
    }


    static async Task<bool> KeyTakenElsewhere(Flow? flow, string key) =>
        await FlowHook.FindWhereAsync(new Dictionary<string, object?> { ["key"] = key }) is { } hook
        && hook.Flow != flow?.Id;


    static async Task SaveHooks(Flow flow)
    {
        await FlowHook.Delete()
            .Where("flow", flow.Id)
            .ExecuteAsync();
        foreach (var node in FlowGraph.Parse(flow.Graph).Nodes.Where(node => node.Type == WebhookReceived.TypeName))
            await new FlowHook
            {
                Flow = flow.Id,
                Node = node.Id,
                Key = FlowValues.Text(node.Inputs["key"]),
            }.SaveAsync();
    }


    static string CopyNameOf(string name) =>
        name[..Math.Min(name.Length, MaxNameLength - CopySuffix.Length)] + CopySuffix;


    static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));


    static Flow Fill(Flow flow, string name, string graph)
    {
        flow.Name = name;
        flow.Graph = graph;
        flow.Listen = FlowGraphCheck.PatternsOf(FlowGraph.Parse(graph))
            .Cast<object?>()
            .ToList();
        flow.UpdatedAt = DateTime.UtcNow;
        return flow;
    }


    async Task Log(Flow flow, string type, long user)
    {
        if (!flow.Private)
            await history.Log(
                flow.Workspace,
                type,
                new Dictionary<string, object?> { ["name"] = flow.Name },
                user: user);
    }


    static Action<Query<Flow>> VisibleTo(long user) =>
        group => group.Where("private", false)
            .Or()
            .Where("user", user);
}
