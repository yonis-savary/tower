using System.Text.Json;
using App.Helpers;

namespace App.Domain.LiveHandlers;

// What a version of a handler holds. `Config` is a JSON object, as stored
public sealed record LiveHandlerContent(string Name, string Language, string Source, string Config, IReadOnlyList<string> Listen)
{
    public LiveHandlerContent With(string? name = null, string? language = null, string? source = null, string? config = null, IReadOnlyList<string>? listen = null) =>
        new(name ?? Name, language ?? Language, source ?? Source, config ?? Config, listen ?? Listen);

    public string? SourceError() => Language == LiveHandlerService.LanguageJson ? HandlerJson.ErrorOf(Source) : null;

    public bool SameAs(LiveHandlerContent other) =>
        Name == other.Name
        && Language == other.Language
        && Source == other.Source
        && JsonElement.DeepEquals(JsonPayload.Parse(Config), JsonPayload.Parse(other.Config))
        && Listen.Distinct().SequenceEqual(other.Listen.Distinct());
}
