using System.Text;
using System.Text.Json.Nodes;
using App.Helpers;
using Cube.Web.Http.Client;

namespace App.Domain.Flows.Nodes;

// Calls another server, public addresses only: `then` on a 2xx answer, `failed` otherwise. The secret it names is
// written with {secret} in the url, the headers or the body
public sealed class HttpRequest : FlowAction
{
    public const string Failed = "failed";

    public override string Type => "action.http";

    protected override IReadOnlyList<FlowPin> DataInputs =>
    [
        FlowPin.Choice("method", ["POST", "GET", "PUT", "PATCH", "DELETE"]),
        FlowPin.Secret(),
        FlowPin.Text("url", "https://"),
        FlowPin.Json("headers", new JsonObject()),
        FlowPin.Json("body", new JsonObject { ["event"] = "{event}" }),
    ];

    protected override IReadOnlyList<FlowPin> DataOutputs =>
        [FlowPin.Number("status"), FlowPin.Text("response"), FlowPin.Json("json")];

    protected override IReadOnlyList<string> ExecOutputs => [Then, Failed];


    public override async Task<string?> Execute(FlowStep step)
    {
        var method = await step.Text("method");
        var url = await step.Text("url");
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
            throw new FlowNodeFailure($"url must be an http or https address, got \"{url}\"");

        var headers = (await step.Value("headers") as JsonObject ?? []).ToDictionary(
            header => header.Key,
            header => FlowValues.Text(header.Value));
        var body = method == "GET" ? null : await step.Value("body");
        if (body is not null)
            headers.TryAdd("Content-Type", "application/json");

        if (step.Run.Manual)
        {
            step.Note($"would call {method} {address}");
            return Then;
        }

        using var fetcher = new FlowHttpFetcher();
        var result = await fetcher.Send(
            new HttpFetchRequest(
                method,
                address,
                headers,
                body is null ? null : Encoding.UTF8.GetBytes(JsonPayload.Of(body))));
        if (result.Response is not { } response)
        {
            step.Note(result.Message ?? "the call failed");
            return Failed;
        }

        step.Output("status", JsonValue.Create(response.Status));
        step.Output("response", JsonValue.Create(response.Text));
        step.Output("json", JsonOf(response.Text));
        step.Note($"{method} {address} answered {response.Status}");

        return response.Status is >= 200 and < 300 ? Then : Failed;
    }


    static JsonNode? JsonOf(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

public sealed class FlowHttpFetcher : HttpFetcher
{
    public override bool IsPublicOnly => true;

    public override TimeSpan Timeout => TimeSpan.FromSeconds(15);

    public override long MaxBodyBytes => 256 * 1024;

    public override int MaxRedirections => 3;

    public override string UserAgent => "Tower flows";
}
