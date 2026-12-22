using App.Domain.Histories;
using App.Models;
using Cube.Data;
using Cube.Security;

namespace App.Domain.Flows;

// A secret of a flow wins over a secret of the workspace of the same name
public sealed class FlowSecretService(HistoryService history)
{
    public const int MaxSecrets = 100;
    public const int MaxValueLength = 4096;


    public Task<Bunch<FlowSecret>> SecretsOfWorkspace(long workspace) =>
        FlowSecret.Select()
            .Where("workspace", workspace)
            .Where("flow", null)
            .Order("name", "ASC")
            .ToBunchAsync();


    public Task<Bunch<FlowSecret>> SecretsOf(Flow flow) =>
        FlowSecret.Select()
            .Where("flow", flow.Id)
            .Order("name", "ASC")
            .ToBunchAsync();


    public async Task<int> CountOf(long workspace) =>
        (int)await FlowSecret.Select()
            .Where("workspace", workspace)
            .CountAsync();


    public async Task<bool> IsNameTaken(long workspace, long? flow, string name, long? except = null) =>
        await FlowSecret.Select()
            .Where("workspace", workspace)
            .Where("flow", flow)
            .Where("name", name)
            .When(except is not null, query => query.Where("id", except, "<>"))
            .FirstAsync() is not null;


    public async Task<FlowSecret> Create(long workspace, Flow? flow, long user, string name, string value)
    {
        var now = DateTime.UtcNow;
        var secret = await new FlowSecret
        {
            Workspace = workspace,
            Flow = flow?.Id,
            User = user,
            Name = name,
            Value = Encryption.Encrypt(value),
            CreatedAt = now,
            UpdatedAt = now,
        }.SaveAsync();
        await Log(secret, flow, "flow_secret.created", user);

        return secret;
    }


    public async Task<FlowSecret> Update(FlowSecret secret, Flow? flow, long user, string name, string? value)
    {
        secret.Name = name;
        if (value is not null)
            secret.Value = Encryption.Encrypt(value);
        secret.UpdatedAt = DateTime.UtcNow;
        await secret.SaveAsync();
        await Log(secret, flow, "flow_secret.updated", user);

        return secret;
    }


    public async Task Delete(FlowSecret secret, Flow? flow, long user)
    {
        await FlowSecret.DeleteIdAsync(secret.Id);
        await Log(secret, flow, "flow_secret.deleted", user);
    }


    public Task DeleteAllOf(Flow flow) =>
        FlowSecret.Delete()
            .Where("flow", flow.Id)
            .ExecuteAsync();


    public Task DeleteAllOfWorkspace(long workspace) =>
        FlowSecret.Delete()
            .Where("workspace", workspace)
            .ExecuteAsync();


    public async Task<string?> ValueFor(Flow flow, string name) =>
        (await ValuesFor(flow, [name])).GetValueOrDefault(name);


    public async Task<IReadOnlyDictionary<string, string>> ValuesFor(Flow flow, IReadOnlyCollection<string> names)
    {
        if (names.Count == 0)
            return new Dictionary<string, string>();

        var secrets = await FlowSecret.Select()
            .Where("workspace", flow.Workspace)
            .WhereIn("name", names.ToList())
            .WhereGroup(group => group.Where("flow", null)
                .Or()
                .Where("flow", flow.Id))
            .FetchAsync();

        var values = new Dictionary<string, string>();
        foreach (var secret in secrets.OrderBy(secret => secret.Flow is not null))
            values[secret.Name] = Encryption.Decrypt(secret.Value);

        return values;
    }


    // The secrets of a private flow stay out of the shared history, as the flow does
    async Task Log(FlowSecret secret, Flow? flow, string type, long user)
    {
        if (flow is { Private: true })
            return;

        await history.Log(
            secret.Workspace,
            type,
            new Dictionary<string, object?>
            {
                ["name"] = secret.Name,
                ["flow"] = flow?.Name,
            },
            user: user);
    }
}
