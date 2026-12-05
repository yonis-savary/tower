# Port to C#

Tower is being rewritten in C# on [cube-cs](https://github.com/yonis-savary/cube-cs) (`lib/cube`). The
PHP application stays in `Legacy/` (not versioned) as the reference; the database, `Storage/`, the
frontend and the connector stay the same. Each step ports a domain whole: its services, routes,
requests, resources, MCP tools and tests.

## Done

- [x] Project `App/`, cube-cs as a submodule, configuration (`TowerConfiguration`)
- [x] The 44 migrations, under their PHP names: the existing database sees them as applied
- [x] Models generated from the schema
- [x] Sessions in the database, login of active users only (`ActiveUserAuthentication`, `IsAuthenticated`)
- [x] `GET /api/health`, `GET /api/release`, the frontend build (`FrontendServer`)
- [x] **Step 1, real time**: `WorkspaceDevicesChannel` and `WorkspaceSignals`, `ConnectedDevices`,
  `DevicesChannel` (connection, filtered deliveries, answers, forced disconnection), with the parts
  of `AccessKeyService` and `HistoryService` they use. The browser channel is opened with the
  session: `WorkspaceSocketToken` is gone
- [x] **Step 2, history**: `HistoryService` (pages, children, recent events, deliveries, daily purge
  in `HistorySchedule`), `HistoryController` and its resources, the current workspace kept in the
  session (`SelectedWorkspace`, `CurrentWorkspaceId()`)
- [x] **Step 3, workspaces and accounts**: `WorkspaceService`, `WorkspaceIconService`,
  `WorkspaceController`, registration, login, login throttling and history, password change,
  `app:create-user`. The websocket address the frontend reads no longer carries a token. Deleting a
  workspace answers 501 until step 10 (it deletes the push subscriptions and the sandboxed live
  handlers)
- [x] **Step 4, tasks and sprints**: `TaskService`, `TaskTimelineService`, `TaskNotesParser`,
  `TaskController` (tasks, notes, timeline, sprints, their links and documentation pages), with
  `EventAnnouncer` brought forward for the devices: the changes of tasks and sprints, and the login
  lines, reach the connectors. The icon of a sprint link is read by `FaviconService`, through
  `HttpFetcher` subclasses restricted to public addresses. `EventAnnouncer` sends to the devices
  only, until the push notifications and the live handlers (step 10)
- [x] **Step 5, events**: `EventService` (events triggered by a user or a schedule, the `next` events
  a connector answers, under `ConnectorConfiguration`), quick actions and their `PayloadTemplate`,
  `ScheduledEventService` and its minute schedule, `EventController`, `ScheduledEventController`.
  The suggested event types come from the `IEventTypeSource` classes found at startup: the quick
  actions, the schedules and the history for now. Each later step brings its own:
  - step 6: the events of a webhook and their types (`WebhookTypes`), done;
  - step 7: the `next` types of the device handlers (`DeviceHandlerTypes`), done;
  - step 10: the events of a live handler and their types (`LiveHandlerTypes`)
- [x] **Step 6, webhooks**: `WebhookService` (secret or HMAC signature, unsecured webhooks, traced
  calls, refused calls signalled to the browsers), `WebhookController`, and the beacon checks of a
  call (expired beacon, `WebhookRateLimiter`). The secrets are encrypted with `APP_KEY` in the format
  of Cube PHP, so the existing ones still work. The webhook of a beacon is shown with the beacons (step 7)
- [x] **Step 7, devices**: `AccessKeyController` (keys, listened events, handler rules in the format of
  the connector through `HandlerRules`, secret rotation, single-use download links of
  `ConfigDownloadService`, the connector and its preconfigured copy built in memory by
  `ConnectorPackager`), `DeviceController`, `BeaconService` and `BeaconController` (with the MCP tools
  `list_beacons`, `create_beacon`, `expire_beacon`), their schedules, and `DeviceHandlerTypes`. The
  `tower_url` of a configuration is read from the request, like the address of the browser socket.
  cube-cs gained `Response.Bytes()` for the archive, which holds a secret and never touches the disk
- [x] **Step 8, integrations**: `IntegrationService` (encrypted tokens; another account, workspace or
  site forgets what it no longer describes) and, for Bitbucket, `PullRequestSync` (read first, applied
  in a transaction, the first run as the reference, the pipeline only asked when it can have changed,
  change detectors in `PullRequestChanges/`), `PullRequestService` and `PullRequestController` (read,
  search, diff narrowed by path, create, mark ready, comment, resolve), the purge of closed pull
  requests. For Jira, `JiraIssueSync` (the boards of the profiles, the issues of the account announced,
  subtasks under their parent, an issue with a task kept off the board), `JiraProfileService`,
  `JiraIssueService` (transitions, tasks, discussion, attachments, worked issues placed by
  `TimelineSpan`) and `JiraIssueController`, with their MCP tools. Both syncs run every minute; two
  Jira runs of one integration wait for each other in the process (the PHP used `flock`). The tests
  simulate Bitbucket and Jira over HTTP (`FakeBitbucket`, `FakeJira`)
- [x] **Step 9, documentation, agenda, search**: `DocumentationService` (pages, sub-pages, versions
  with a stale version refused, edits found exactly once, archiving and deleting a branch, the daily
  purge of old versions), `DocumentationImages` (PNG, JPEG, GIF and WebP checked by their header in
  `ImageFormat`, stored in `Storage/DocImages`) and `DocumentationController`. `AgendaService`
  (recurrences in `Recurrence`, counted in the application timezone where the days of a rule and of
  a removed occurrence are; a change or a deletion of one occurrence, the following ones or the
  series; the reminder announced every minute), `ScheduleOccurrences` and `AgendaController`.
  `WorkspaceSearch` over the `ISearchSource` classes found at startup, and `SearchController`. A
  merge request is now `done` in a search once it is no longer open: the PHP compared its state
  with `OPEN`, which the sync never writes
- [x] **Step 10, push notifications, live handlers, deleting a workspace**: `PushService`
  (subscriptions per browser and workspace, rules with templates, retries) sends through
  `PushSender`: the Web Push encryption (`aes128gcm`, and `aesgcm` for older browsers) and the VAPID
  signature are written on the BCL, without a package; `app:push-keys` prints a pair of keys.
  `LiveHandlerService` (versions, order, runs, HandlerJSON checked by `HandlerJson`),
  `LiveHandlerRunner` and `SandboxClient`, which reaches the sandbox on its Unix socket through an
  `HttpFetcher` (`UnixSocketPath`, added to cube-cs), with a read token living as long as the run
  (`ApiTokenService.CreateForLiveHandler`, the rest of that service waiting for step 11). Their next
  events go through `EventService.TriggerFromLiveHandler`, five live handlers in a chain at most.
  `EventAnnouncer` queues both in `PushQueue` and `LiveHandlerQueue`, except for a beacon that does
  not emit to the workspace. `WorkspaceService.Delete` deletes everything a workspace holds in one
  transaction, then its icon and the files of its images
- [x] **Step 11, MCP server, API tokens, agent kit**: `ApiTokenService` (a hashed `tower_` value given
  once, `read` or `write`, an expiry, the use recorded; the token of a member who leaves is deleted),
  `ApiTokenController`, and `McpServer` on `/mcp` (Streamable HTTP without session nor stream, a
  bearer token only). A tool is a route marked `[McpTool]`, its input schema read from the OpenAPI
  description of the route by `McpToolCatalog`, and its call routed in the process as the user of the
  token by `ApiTokenIdentity`, in a session in memory, under the `mcp` origin, with `mcp.called`
  signalled to the browsers. The effective right is the narrower of the token and of the
  `mcp_access` of the workspace. `AgentKitService` serves the guidelines and skills of `Agents/`, one
  by one and in a zip with the connector

- [x] **Step 12, deployment**: `Docker/Dockerfile` (the connector, the frontend build, the published
  binary and `Agents/` on the ASP.NET image; a `dev` target running `dotnet watch`), `docker-compose.yml`
  reduced to Tower, the sandbox and MySQL (no nginx: the sandbox relays to `http://app:8080`), the
  `Makefile` (`make exec <command>` runs `App <command>`, `make test` in the SDK image) and
  `Docker/release.sh` watching the one container. The schedules run in the web process
  (`WebProcessRunnersConfiguration(scheduler: true)`), `TRUSTED_PROXIES` names the reverse proxy. The
  connector configurations are not regenerated: port `8088` is published to the HTTP port, where
  `/devices` now is, and a configuration downloaded again gives the address of the application

## Decisions

- **Queues**: the push notifications and the live handlers are queued in the database
  (`DatabaseQueueDriver`) and run by workers of the web process (`WebProcessRunnersConfiguration`),
  not by `cube:queue` processes of their own. A live handler version written
  through an API token has the `mcp` origin.

- **Websocket address**: cube-cs serves the websockets on the HTTP port, not on a port of their
  own (8088). The host port 8088 stays published to it, so the configurations already given out
  keep working.
- **The `Task` model** keeps its name. `App/GlobalUsings.cs` aliases `Task` to
  `System.Threading.Tasks.Task` and `TaskModel` to `App.Models.Task` everywhere outside
  `App.Models`.
