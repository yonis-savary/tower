# Agent guidelines

Tower is being reimplemented in C# on [cube-cs](https://github.com/yonis-savary/cube-cs), embedded as
a submodule in `lib/cube` (`git submodule update --init` after a clone). Before writing code, read
`lib/cube/README.md` and the documentation in `lib/cube/docs/`; the framework source is in
`lib/cube/Cube/`.

@lib/cube/guidelines/framework-version.md

The C# application lives in `App/` (`dotnet run --project App -- cube:help`). The PHP application it
replaces is kept in `Legacy/` as the reference for the port, with its own rules in
`Legacy/AGENTS.md`. The data and `Storage/` stay the same.

## Where code goes

Business code in `App/Domain/<Feature>/`, the HTTP layer
(`Controllers`, `Requests`, `Resources`, `Middlewares`) and the other framework folders (`Models`,
`Commands`, `Channels`, `Queues`...) at the root of `App/`. The technical code that serves the domains
without being business code (`Favicons`, `Mcp`, `Push`, `Sandbox`, `Security`, `Web`) goes in
`App/Infrastructure/<Name>/`. Requests are grouped by domain, in `App/Requests/<Feature>/`, and the
field rules they share in `App/Requests/Rules/`. A `Domain` folder named after a model is in the plural
(`Workspaces`, `AccessKeys`, `Histories`): a namespace `App.Domain.Workspace` would hide the
`Workspace` model inside it. Hand-written members of a model go in `App/Models/<Model>.cs`, never in
its `.g.cs`.

## C# style

`make format` applies it to `App/` and `Tests/` (`.g.cs` files excluded), run it before handing over C# changes:

- two blank lines between methods, single-line ones included;
- one property per line, with a trailing comma, as soon as an object has two;
- one call per line from three chained calls on, the first one staying with its receiver;
- one argument per line, its value on the same line, as soon as an attribute has two and sets a property
  (`Description = …`);
- the body of a `=>` method on its line when it all fits there, otherwise starting on the next line;
- 120 characters per line, beyond which arguments and parameters go one per line; long texts are not cut.

The rules live in `.editorconfig`, except for chains, attributes and trailing commas, in `Tools/FormatCSharp.cs`.

## Tests

`Tests/` is an xUnit v3 project on `Cube.Testing` (`dotnet test --project Tests/Tests.csproj`): each
test gets an in-memory SQLite database on which every migration ran. A channel is tested by calling
its hooks with a `ChannelSubscriber` over `Tests/Support/RecordingWebSocket`.
