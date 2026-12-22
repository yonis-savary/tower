using System.Text.Json;
using App.Domain.Events;

namespace Tests.Domain;

public sealed class EventPlaceholdersTest
{
    static readonly Dictionary<string, string> Values = new() { ["event"] = "pr.opened" };


    static string Render(string template, string payload = """{"branch": "hotfix", "author": null, "empty": ""}""") =>
        EventPlaceholders.Render(template, Values, JsonDocument.Parse(payload).RootElement);


    [Fact]
    public void AFieldThatIsPresentIgnoresItsDefault()
    {
        Assert.Equal("hotfix", Render("{payload.branch:main}"));
        Assert.Equal("", Render("{payload.empty:none}"));
    }


    [Fact]
    public void AMissingOrNullFieldTakesItsDefault()
    {
        Assert.Equal("main", Render("{payload.target:main}"));
        Assert.Equal("someone", Render("{payload.author:someone}"));
        Assert.Equal("", Render("{payload.target:}"));
        Assert.Equal("see http://tower.test/a", Render("see {payload.url:http://tower.test/a}"));
    }


    [Fact]
    public void OnlyAPayloadFieldTakesADefault()
    {
        Assert.Equal("pr.opened", Render("{event:other}"));
        Assert.Equal("{value:.2f}", Render("{value:.2f}"));
        Assert.Equal("{payload.target}", Render("{payload.target}"));
    }
}
