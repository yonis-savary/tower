using App.Domain.Integrations.Bitbucket;
using App.Domain.Integrations.GitHub;
using App.Domain.Integrations.Jira;
using App.Models;
using Cube.Data.Sql;
using Cube.Security;

namespace App.Domain.Integrations;

public sealed class IntegrationService
{
    public const string TypeBitbucket = "bitbucket";
    public const string TypeGitHub = "github";
    public const string TypeJira = "jira";

    // The forges, with the setting naming the account their repositories are read in
    static readonly IReadOnlyDictionary<string, string> RepositoryOwnerSettings = new Dictionary<string, string>
    {
        [TypeBitbucket] = "workspace",
        [TypeGitHub] = "owner",
    };

    public static IReadOnlyList<string> ForgeTypes => [.. RepositoryOwnerSettings.Keys];


    public Task<Integration?> FindBitbucket(long workspace) => Find(workspace, TypeBitbucket);


    public Task<Integration?> FindGitHub(long workspace) => Find(workspace, TypeGitHub);


    public async Task<IReadOnlyList<Integration>> Forges(long workspace) =>
        await Integration.Select()
            .Where("workspace", workspace)
            .Where("type", ForgeTypes)
            .Order("type", "ASC")
            .FetchAsync();


    public static string RepositoryOf(Integration forge, string slug) =>
        $"{forge.Setting(RepositoryOwnerSettings[forge.Type])}/{slug}";


    public Task<Integration?> FindJira(long workspace) => Find(workspace, TypeJira);


    // `token` null keeps the current one
    public async Task<Integration> SaveBitbucket(long workspace, string bitbucketWorkspace, string email, string? token)
    {
        var existing = await FindBitbucket(workspace);
        var integration = existing ?? New(workspace, TypeBitbucket);

        // Another account or workspace: what is stored describes someone else, and the next run is a new reference
        if (existing is not null
            && (existing.Setting("workspace") != bitbucketWorkspace || existing.Setting("email") != email))
        {
            await ForgetPullRequests(existing);
            existing.LastSyncedAt = null;
        }

        integration.Settings = new Dictionary<string, object?>
        {
            ["workspace"] = bitbucketWorkspace,
            ["email"] = email,
        };
        if (token is not null)
            integration.Credentials = Encryption.Encrypt(token);

        return await integration.SaveAsync();
    }


    // The login of the account of a GitHub token, null when GitHub refuses it
    public Task<string?> GitHubAccountOf(string token) => new GitHubClient(token).Account();


    // `token` and `account` null keep the current ones
    public async Task<Integration> SaveGitHub(long workspace, string owner, string? token, string? account)
    {
        var existing = await FindGitHub(workspace);
        var integration = existing ?? New(workspace, TypeGitHub);
        account ??= existing?.Setting("account");

        // The followed pull requests are those of the account wherever they are: only another account describes someone else
        if (existing is not null && existing.Setting("account") != account)
        {
            await ForgetPullRequests(existing);
            existing.LastSyncedAt = null;
        }

        integration.Settings = new Dictionary<string, object?>
        {
            ["owner"] = owner,
            ["account"] = account,
        };
        if (token is not null)
            integration.Credentials = Encryption.Encrypt(token);

        return await integration.SaveAsync();
    }


    // `site` is https://<name>.atlassian.net; `token` null keeps the current one
    public async Task<Integration> SaveJira(long workspace, string site, string email, string? token)
    {
        var existing = await FindJira(workspace);
        var integration = existing ?? New(workspace, TypeJira);
        var settings = new Dictionary<string, object?>(existing?.SettingValues ?? new Dictionary<string, object?>());

        // Another account or site: what is stored describes someone else, and the next run is a new reference
        if (existing is not null && (existing.Setting("site") != site || existing.Setting("email") != email))
        {
            // The boards of the profiles are numbered by their site
            if (existing.Setting("site") == site)
                await ForgetIssues(existing);
            else
                await ForgetProfiles(existing);
            existing.LastSyncedAt = null;
            settings.Clear();
        }

        settings["site"] = site;
        settings["email"] = email;
        integration.Settings = settings;
        if (token is not null)
            integration.Credentials = Encryption.Encrypt(token);

        return await integration.SaveAsync();
    }


    public async Task Delete(Integration integration)
    {
        if (integration.Type == TypeJira)
            await ForgetProfiles(integration);
        else
            await ForgetPullRequests(integration);

        await Integration.DeleteIdAsync(integration.Id);
    }


    public IPullRequestProvider ProviderFor(Integration integration) =>
        integration.Type switch
        {
            TypeBitbucket => new BitbucketProvider(
                new BitbucketClient(integration.Setting("email")!, Encryption.Decrypt(integration.Credentials)),
                integration.Setting("workspace")!),
            TypeGitHub => new GitHubProvider(new GitHubClient(Encryption.Decrypt(integration.Credentials))),
            _ => throw new ArgumentException(
                $"The integration {integration.Id} of type {integration.Type} is not a forge",
                nameof(integration)),
        };


    // The account id of the token, known after the first sync
    public static string? JiraAccountOf(Integration integration) => integration.Setting("account");


    public JiraProvider JiraProviderFor(Integration integration) =>
        new(
            new JiraClient(
                integration.Setting("site")!,
                integration.Setting("email")!,
                Encryption.Decrypt(integration.Credentials)));


    // Forgets the pull requests closed for longer than the retention
    public void PurgeClosedPullRequests(IntegrationConfiguration configuration)
    {
        var limit = DateTime.UtcNow.AddDays(-configuration.ClosedPullRequestRetentionDays);
        var expired = Query.Select("pull_request")
            .SelectField("id", "pull_request")
            .Where("state", PullRequestData.StateOpen, "<>", "pull_request")
            .Where("synced_at", limit, "<", "pull_request");
        PullRequestApprovals.Delete()
            .Where("pull_request", expired, "IN")
            .Execute();
        PullRequest.Delete()
            .Where("state", PullRequestData.StateOpen, "<>")
            .Where("synced_at", limit, "<")
            .Execute();
    }


    async Task ForgetProfiles(Integration integration)
    {
        await ForgetIssues(integration);
        await JiraProfile.Delete()
            .Where("integration", integration.Id)
            .ExecuteAsync();
    }


    static async Task ForgetIssues(Integration integration)
    {
        var profiles = Query.Select("jira_profile")
            .SelectField("id", "jira_profile")
            .Where("integration", integration.Id, table: "jira_profile");
        await JiraIssueProfile.Delete()
            .Where("jira_profile", profiles, "IN")
            .ExecuteAsync();

        var issues = Query.Select("jira_issue")
            .SelectField("id", "jira_issue")
            .Where("integration", integration.Id, table: "jira_issue");
        await TaskModel.Update()
            .Set("jira_issue", null)
            .Where("jira_issue", issues, "IN")
            .ExecuteAsync();
        await JiraIssue.Update()
            .Set("parent", null)
            .Where("integration", integration.Id)
            .ExecuteAsync();
        await JiraIssue.Delete()
            .Where("integration", integration.Id)
            .ExecuteAsync();
    }


    static async Task ForgetPullRequests(Integration integration)
    {
        var pullRequests = Query.Select("pull_request")
            .SelectField("id", "pull_request")
            .Where("integration", integration.Id, table: "pull_request");
        await PullRequestApprovals.Delete()
            .Where("pull_request", pullRequests, "IN")
            .ExecuteAsync();
        await PullRequest.Delete()
            .Where("integration", integration.Id)
            .ExecuteAsync();
    }


    static Task<Integration?> Find(long workspace, string type) =>
        Integration.FindWhereAsync(
            new Dictionary<string, object?>
            {
                ["workspace"] = workspace,
                ["type"] = type,
            });


    static Integration New(long workspace, string type) =>
        new()
        {
            Workspace = workspace,
            Type = type,
            CreatedAt = DateTime.UtcNow,
        };
}
