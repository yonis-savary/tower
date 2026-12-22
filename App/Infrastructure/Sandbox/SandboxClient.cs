using System.Text;
using System.Text.Json;
using App.Helpers;
using Cube.Web.Http.Client;

namespace App.Infrastructure.Sandbox;

public sealed class SandboxClient
{
    const string Address = "http://sandbox/runs";


    // `towerToken` lets the handler read the workspace through the MCP server while it runs
    public async Task<SandboxRun> Run(string pair, string language, string source, object message, string? towerToken)
    {
        var configuration = SandboxConfiguration.Resolve();
        if (!configuration.IsEnabled)
            return SandboxRun.NotRun("The sandbox is not set up on this server: SANDBOX_TOKEN is empty");

        var body = JsonPayload.Of(
            new
            {
                pair,
                language,
                source,
                @event = message,
                timeout = configuration.TimeoutSeconds,
                tower_token = towerToken,
            });
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/json",
            ["Authorization"] = $"Bearer {configuration.Token}",
        };

        using var fetcher = new SandboxFetcher(configuration);
        var result = await fetcher.Send(
            new HttpFetchRequest("POST", new Uri(Address), headers, Encoding.UTF8.GetBytes(body)));
        if (result.Response is not { } response)
            return SandboxRun.NotRun($"The sandbox cannot be reached: {result.Message}");

        var answer = AnswerOf(response.Text);
        var error = answer is { ValueKind: JsonValueKind.Object } found && found.TryGetProperty("error", out var given)
                                                                        && given.ValueKind == JsonValueKind.String
            ? given.GetString()
            : null;

        if (response.Status is 429 or 503)
            throw new SandboxBusy(error ?? $"The sandbox answered {response.Status}");
        if (response.Status != 200 || answer is not { ValueKind: JsonValueKind.Object } run)
            return SandboxRun.NotRun($"The sandbox answered {response.Status}: {error ?? Cut(response.Text, 500)}");

        return SandboxRun.FromAnswer(run);
    }


    static JsonElement? AnswerOf(string text)
    {
        try
        {
            return JsonPayload.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }


    static string Cut(string text, int length) => text.Length <= length ? text : text[..length];
}
