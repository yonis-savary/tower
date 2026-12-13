# Flows (POC)

A flow is a graph of nodes that Tower runs on the server, edited under *Automations → Flows*. It
replaced the schedules, the workspace webhooks, the notification rules and the beacons
(`M2026_12_07_120000_DropReplacedAutomations`), then the live handlers, whose Python scripts became
the Script block (`M2026_12_07_130000_ReplaceLiveHandlersWithFlowScripts`).

## Execution model

Execution follows the Blueprint model:

- **Exec pins** (white diamonds) carry the run from node to node. An exec output may reach several
  nodes, which run in the order of the edges.
- **Data pins** (coloured) carry values: `text`, `boolean`, `number`, `json`. Any data pin accepts
  any data pin, and the value is converted when it is read (`FlowValues`).
- A data input that no edge reaches uses its inline value. Strings of an inline value are templates
  on the event that started the run: `{event}`, `{workspace}`, `{payload.author.name}`
  (`EventPlaceholders`), and on the variables of the flow: `{var.tracking_number}`. `{payload.branch:main}` reads `main` when the field is missing or null; a
  default holds no brace, and only a payload field takes one. In a `json` pin a template is a JSON string,
  written between quotes (`"{payload.branch:main}"`): unquoted, the editor reads `{…}` as an object being
  typed and keeps the last value that parsed. A few inputs take no inline value and are read only when an edge reaches
  them, such as the default value of *Payload field*: without it, a missing field fails the run
  (a field set to `null` is a value).
- A node may carry a `comment`, text of 2000 characters at most that only the editor shows.
- A **function** node (category `value`) is recomputed each time a pin reads it. An **action**
  node keeps the outputs it set last.

A run stops after 100 steps. A flow cannot answer an event with the same type. Flows answering one
another stop after 5 links.

## What starts a run

A run starts from a *signal* (`FlowSignal`), and each trigger node says which signals it answers:

| Trigger | Signal | Started by |
|---|---|---|
| `event.received` | an event of the workspace whose type matches its patterns | `EventAnnouncer` |
| `schedule.tick` | every N minutes, hours or days, aligned on the clock of the application timezone; no event is sent | `FlowSchedule`, every minute |
| `schedule.daily` | at a time of the application timezone, on the days of the week that are ticked (Monday to Friday by default); no event is sent | `FlowSchedule`, every minute |
| `webhook.received` | a `GET` or `POST /api/flow-hooks/{key}`: the query string, then the fields of a JSON body, as payload | `FlowController::Receive`; the 64-character key is written by Tower when the flow is saved, and `flow_hook` indexes it. The payload weighs 1 MiB at most, the 16 KiB of an event being too little for a forge |

Every signal goes through `FlowQueue`, so the request or the loop that produced it is never slowed
down. A step of a run keeps the first 16 384 characters of its message and its error. A test run from the editor (`POST /api/flows/{id}/runs`) starts from one chosen trigger. Its
actions only report what they would do.

## Variables

A variable configures a flow: a name, a type (`text`, `number`, `boolean` or `json`) and a value, set
in the *Variables* section of the editor. It is kept in the graph, `"variables": [{"name", "type", "value"}]`
(`FlowVariable`), so a copy and an export carry it, and the import dialog shows the variables of a code to
set them before the flow arrives. A run never changes a variable: a value that changes belongs to the flow
of data, not to its configuration.

- The **Variable** block (`value.variable`) gives the value of the variable its `variable` setting names
  (`FlowPin.Variable()`), with its type: a number stays a number, a json value an object.
- `{var.name}` writes it as text in an inline value, as `{payload.…}` does.

A name is a letter or `_` followed by up to 63 letters, digits or `_`, without a dot so that `{var.name}`
never reads as a path; a flow holds 50 variables at most. `FlowGraphCheck` refuses a value of another type
than its variable, and a block or a template naming a variable the flow does not define.

## Secrets

A secret is a name and an encrypted value (`flow_secret`). It is either **of the workspace**
(`flow` null) and usable by every flow, or **of one flow**, which wins over a workspace secret of
the same name. Only its author renames, replaces or deletes a secret. The API never gives a value
back.

A block that needs a secret declares a `FlowPin.Secret()` setting. The user picks a name there, and
the value never becomes a data value of the graph, so it cannot be wired into another block:

| Block | Use of its secret |
|---|---|
| `action.http` | `{secret}` in the inline url, headers or body |
| `action.script` | `tower.message['secret']` |
| `webhook.received` | the call must give it in `X-Tower-Secret`, or sign its body in `X-Hub-Signature-256` / `X-Hub-Signature` (`FlowHookProof`), as GitHub and Bitbucket do; a missing secret refuses every call |

`{secret}` is rendered only in the **inline** values of the node naming the secret. A connected
value is never rendered, so a payload holding `{secret}` cannot pull the secret out. A server or a
script may still answer with what it received, so `FlowExecution` masks every secret value of the
run (`••••`) in the outputs of the nodes and in the messages and errors of the steps.

## Scripts

`action.script` runs Python in the sandbox (`Sandbox/README.md`), one script at a time per author and
workspace. For each script Tower creates a read token with the rights of the author of the flow
(`api_token.flow`, hidden from the token list), revoked once the script ends and purged each night
if a run died before: the sandbox relays the `tower.call()` of the script to `/mcp` with it, so the
token never enters the jail. A busy sandbox fails the block instead of waiting. The SDK is described
to agents in `Agents/tower_guidelines.md`.

An **async** script does not hold the run: the block pushes it to `ScriptQueue`, which has a loop of its
own, and goes on at once by `then`, with no output. The queue keeps the name of the secret, never its
value, which is read again when the script runs. The events the script emits are still sent; a refusal,
a busy sandbox or a failed script is only logged.

## Tower blocks

`TowerToolFamily` gives one block per **read** tool of the MCP server (`tower.list_tasks`,
`tower.search_workspace`...), in the *Tower* category: each argument of the tool is a pin, left out of
the call while empty, and `result` holds the answer, as JSON when it is. The block calls the tool in
the process, with a token of the author of the flow (the same as a script), and needs the workspace's
*AI agent access (MCP)* to be open, as a script does. A kind built from data comes from an
`IFlowNodeFamily`, and names itself (`Title`, `Description`) since the frontend has no label for it.

Writing tools are not offered yet: a flow listening to `task.*` that creates a task would answer its own
event without end, since the chain of flows (5 at most) only counts the events flows emit.

## Runs

A run keeps its duration, and each of its steps its own (`duration_ms`): the time of an action holds
the functions it read. A flow keeps its 50 latest runs. The editor deletes one of them
(`DELETE /api/flows/{id}/runs/{run}`) or all of them (`DELETE /api/flows/{id}/runs`); the events they
emitted stay in the history.

A node in **debug** (`"debug": true` in the graph, the eye of its card) writes in each run, every time it
runs, the line its kind describes it with (`FlowNodeType.Describe`), shown under the step and on the node:
`"hotfix" == "main" → false` for *Compare*. By default the line lists the pins the node read, then those it
gave (`title="t", message=5 → …`); a kind may write its own, as *Compare*, *Logic*, *Not*, *Math* and *Text*
do. Values are written as JSON, so that `""` and `null`, or `"1"` and `1`, are told apart. A function in
debug that fails writes no line: the action that read it fails with the error.

## Notifications

`action.notify` sends a Web Push notification to the browsers its author enabled in the workspace
(`PushService.NotifyMember`), tagged `flow-{id}-{node}` so that a new one replaces the previous.
A click opens its `url`: an `http(s)` address, or a path of Tower starting with `/`. Any other value
fails the block, so that a payload cannot slip a `javascript:` link in. Left empty, the click opens the
history line of the event that started the run.
*Automations → Notifications* only enables a browser.

## Private flows

A private flow is listed and readable by its author alone. It writes no `flow.*` or
`flow_secret.*` line in the shared history, and the events it emits do not carry its name. Only its
author makes it private or public.

## Copies and exports

*Duplicate* copies a flow in its workspace. *Export* gives a code to *import* it in another
workspace or another Tower: the base64 of `{"tower_flow": 1, "name": …, "graph": {…}}`. A copy and an
import arrive paused: their webhook triggers get URLs of their own, since an export leaves the keys
out, and the secrets of the source stay behind, to be created again under the names the graph uses. The
variables travel with the graph.
An import is public; a copy keeps the visibility of its source.

## Agents

The MCP server gives agents `list_flows`, `get_flow`, `get_flow_catalog`, `list_flow_runs`,
`list_flow_secrets`, `list_workspace_flow_secrets`, `export_flow`, and the write tools `create_flow`,
`update_flow`, `duplicate_flow`, `import_flow` and `run_flow`. Deleting a flow or its runs and managing secrets stay with the user. A token only reaches the
secrets of its own workspace.

## Adding a kind of node

Extend `FlowFunction`, `FlowAction` or `FlowTrigger` in `App/Domain/Flows/Nodes/`. The catalog is
discovered, and `GET /api/flows/catalog` describes the pins to the editor, which draws every node
from that description. The only work on the frontend side is the labels, `flows.nodes.<type>` and
`flows.pins.<pin>` in `i18n`. `FlowGraphCheck` refuses at save time any graph a run could not
trust, and `ProblemOf()` adds the checks of one kind.

## Known limits of the POC

- The frontend calls these routes through `Frontend/src/utils/flows.ts`, not through `sdk.gen.ts`:
  regenerating the client from the C# OpenAPI document changes unrelated types.
- The flow webhook has no rate limit or call log.
- There is no version history for flows.
