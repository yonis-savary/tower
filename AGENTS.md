# Agent guidelines

This application is built on the Cube framework. Before writing code, read
`vendor/yonis-savary/cube/ai/FRAMEWORK.md` and follow it. The full documentation is in
`vendor/yonis-savary/cube/docs/`, and the framework source in `vendor/yonis-savary/cube/src/`.

@vendor/yonis-savary/cube/ai/FRAMEWORK.md

## Project rules

### Every feature has an MCP side

Tower is also an MCP server (`/mcp`, see `ARCHITECTURE.md` § Serveur MCP) : agents use the same
routes as the frontend. When you add or change a feature, decide in the same change what an agent
can do with it :

- **Expose a route as a tool** with `#[McpTool('snake_case_name')]`, and `write: true` when it
  changes data or sends events : a write tool is only listed for a write token on a workspace
  open to writing. Nothing else is needed, the schema comes from the slugs and the `Request` rules.
- **Write the `#[Endpoint]` description for an agent too** : what it returns, how to narrow it.
- **Keep answers small** : a list that can grow takes filters or pages (`Param` rules), so that an
  agent does not have to read the whole table. A file answers with its own content type and a size limit :
  an image reaches the agent as an image.
- **Never expose** secrets and access management (keys, webhook secrets, integration credentials,
  members, API tokens), nor deletions. The one exception is `create_beacon` : the secrets it answers
  are made for the beacon, reach only its own events, and die with it (`ARCHITECTURE.md` § Beacons).
- Add the tool to the table of `Frontend/src/views/docs/{fr,en}/DocsAgents.vue`, and a case to
  `Tests/Integration/McpTest.php` when the call is not a plain JSON route.
- A new source of activity also has its place in the history origins and the home circuit
  (`HomeFlow`).

### Helpers for recurring expressions

A short expression repeated across the project becomes a namespaced function in `App/Helpers/`
(loaded at boot by Cube), rather than a private method copied into each class. A helper that uses a
component takes it as a nullable last parameter, like any method outside a constructor.

- `App\currentWorkspace()` / `App\currentWorkspaceId()` : the workspace the logged user, or the
  MCP token, acts on.

### Query chains

From three chained calls, a query puts one call per line. A query used inside a `foreach`, an `if`
or as a sub-query of `whereIn()` is first named in a variable. A query ending in a `Bunch` uses
`toBunch()`, never `Bunch::wrap(...->fetch())`.

### Where code goes

Business code lives in `App/Domain/<Feature>/` : the feature's service and its classes side by side,
a sub-folder only for a real sub-concern (`Integrations/Jira`, `Task/Notes`). The root of `App/`
keeps the HTTP layer (`Controllers`, `Requests`, `Resources`, `Middlewares`), the infrastructure
(`Security`, `Mcp`, `Push`, `Channels`, `Queues`...) and the directories Cube reads by name
(`Models`, `Migrations`, `Routes`, `Schedules`, `Helpers`, `Requires`), which only work at that level.
