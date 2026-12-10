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

The same layout as `Legacy/App`: business code in `App/Domain/<Feature>/`, the HTTP layer
(`Controllers`, `Requests`, `Resources`, `Middlewares`) and the infrastructure (`Channels`,
`Security`, `Web`...) at the root of `App/`. A `Domain` folder named after a model is in the plural
(`Workspaces`, `AccessKeys`, `Histories`): a namespace `App.Domain.Workspace` would hide the
`Workspace` model inside it. Hand-written members of a model go in `App/Models/<Model>.cs`, never in
its `.g.cs`.

## Tests

`Tests/` is an xUnit v3 project on `Cube.Testing` (`dotnet test --project Tests/Tests.csproj`): each
test gets an in-memory SQLite database on which every migration ran. A channel is tested by calling
its hooks with a `ChannelSubscriber` over `Tests/Support/RecordingWebSocket`.
