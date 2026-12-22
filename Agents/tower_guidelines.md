# Tower — guidelines for agents

Tower is a self-hosted hub for one person or a small team: tasks and sprints, Jira boards,
Bitbucket and GitHub merge requests, documentation, an agenda, a history of everything, and
**events sent to devices**. Everything belongs to a **workspace**.

## Reaching Tower

- You act through Tower's **MCP server** (`https://<tower>/mcp`), with a personal token bound to one
  workspace. A read token only sees read tools; a write token also sees the tools whose
  description starts with `[write]`, if the workspace is open to writing.
- **Confirm with the user before calling a `[write]` tool**: they change data or send events to
  real devices. `set_ticket_status` is the exception, see below.
- **While you work on a ticket, keep its status up to date with `set_ticket_status`**, without asking:
  the user follows it in a small window (*Watch*). Give the Jira key, one short line in their
  language ("Review en cours"), and a `state`: `working`, `waiting` (you need the user), `blocked` or
  `done`. Call it when the work moves to another step, not at every action. A Jira issue without a
  task in Tower is refused: carry on without a status.
- Everything you do is written in the history under the name of your token.
- Lists that can grow take filters or pages: narrow them rather than reading everything.
- Secrets, access management and deletions are never exposed.

## Events

An event has a **type** (`deploy.start`, `task.status_changed`, `probe.hit`…: lowercase words
separated by dots) and a **payload**, a JSON object. It is written in the history, then sent to the
connected devices whose configuration listens to it. Events come from the user, quick actions,
flows, integrations (`pr.*`, `jira.issue.*`), task and sprint changes, and devices answering an
event (`next`, below).

**A device that is not connected when an event is sent never receives it**: Tower keeps no queue
per device. The history keeps everything: read it to catch up (`list_history`).

## Connectors

A device joins a workspace with the **connector**, `tower-connector.pyz`: a single Python file
(3.10 or later, nothing to install). Tower never calls a device; the connector opens the
connection itself, so no port has to be opened and it works behind any NAT.

### Configuration

A configuration (created by the user under *Devices*) is a JSON file:

```json
{
  "tower_url": "wss://tower.example.com/devices",
  "client_id": "twr_…",
  "secret": "…",
  "handlers": { "deploy.*": "make -C ~/projects/api deploy" }
}
```

- `client_id` and `secret` identify the configuration. **The secret gives access to the workspace
  events: never commit it, never print it in logs, keep the file readable by its owner only
  (`chmod 600`).**
- What a configuration **listens to** is set in Tower, not in this file: patterns such as
  `task.*` or `*`, matched with `fnmatch` (`*` crosses dots).
- `handlers` is optional; it can also be given with `--handler` or `--handler-file`.

### Connection

The connector opens one WebSocket on `tower_url`, with these headers:

| Header | Value |
|---|---|
| `X-Tower-Client-Id`, `X-Tower-Secret` | the configuration |
| `X-Tower-Hostname` | the machine name |
| `X-Tower-Device-Type` | `desktop`, `laptop`, `mobile` or `unknown` |

Messages are JSON objects:

- from Tower: `{"type": "connection", "uuid": …, "workspace": <id>, "workspace_name": "…"}` when connected;
  `{"type": "event", "id": <history line>, "delivery": <id>, "workspace": <id>, "event": "<type>", "payload": {…}}`;
  `{"type": "disconnect", "reason": …}`, after which the connector stops for good;
- to Tower: `{"type": "response", "delivery": <id>, "status": "running" | "received" | "succeeded" | "failed", "exit_code": …, "output": "…", "next": [{"type": "…", "payload": {…}}]}`.

The connector reconnects on its own (exponential backoff up to 60 s), and stops with exit code 1
when Tower refuses its configuration (revoked) or disconnects it.

### Handlers

```sh
python3 tower-connector.pyz config.json [--handler "<command>" | --handler-file handlers.json]
```

`handlers` maps event patterns to a command, a list of commands, or an object:

```json
{
  "task.status_changed": "notify-send Tower \"{payload.title}: {payload.to}\"",
  "deploy.*": ["git -C ~/projects/api pull", "make -C ~/projects/api deploy"],
  "backup.run": {"run": "backup.sh", "response": {"log": "{stdout}"}, "next": {"type": "backup.done"}}
}
```

- Every matching pattern runs, in file order. A list stops at its first failure, like `&&`.
- Commands run **without a shell**: split like a shell would, `~` expanded. A command starting
  with a `.py` or `.pyz` file runs with the connector's Python.
- The whole message arrives as JSON on the command's standard input; `TOWER_EVENT`,
  `TOWER_EVENT_ID`, `TOWER_DELIVERY` and `TOWER_WORKSPACE` are in its environment.
- `{event}`, `{id}`, `{delivery}`, `{workspace}` and `{payload.field.subfield}` are replaced
  **inside one argument**: a value can never add an argument or a command. A value starting
  with `-` where the command had none is refused.
- `response` replaces the output sent back (it may use `{stdout}`, `{stderr}`, `{exit_code}`,
  `{status}`); `next` lists events Tower triggers when the command succeeded (10 at most, never
  the type being answered).
- `--handler-timeout` (60 s) kills a command running longer; `--max-jobs` (4) bounds the events
  handled at once. A handler file is reloaded when it changes.

Tower ships no ready-made handler: write the one the user needs, as a small script next to the
connector, and keep it free of secrets.

### Waiting for one event

```sh
python3 tower-connector.pyz config.json --once [--event "probe.*"] [--timeout 600]
```

The connector waits for the first event matching `--event` (any event without it), writes **the
whole message as one JSON line on its standard output**, acknowledges it and exits with code `0`.
With nothing before `--timeout` seconds, it exits with code `124`. No handler runs, and everything
else goes to the error output.

Run it **in the background**: its end wakes you with the event. Then act, and start it again to
wait for the next one. Events sent while it is not running are lost: read `list_history` to catch
up between two waits.

To follow a stream of events instead, run the connector **without handler** in the background and
watch its output line by line (Claude Code: the `Monitor` tool): each event shows as
`-> <type> #<delivery> <payload>`.

## Flows

A flow is a graph of blocks that **Tower runs itself**, on its server, edited under *Automation →
Flows*: a trigger (an event matching patterns, a webhook, a schedule) starts it, then the blocks run
along the white links and read values along the coloured ones. No device and no connector have to be
running.

### Writing a flow

- `get_flow_catalog` describes every kind of block and its pins. `exec` pins carry the run, data pins
  carry values, and a pin that is not `connectable` is a setting, given inline only.
- `create_flow` and `update_flow` take `graph` as a **JSON string**:
  `{"nodes": [{"id", "type", "position": {"x", "y"}, "inputs": {"<pin>": <inline value>}, "comment"}], "edges": [{"source", "source_pin", "target", "target_pin"}]}`.
  `comment` is optional text the editor shows under the block: use it to say what a block is for.
  A pin whose `inline` is false in the catalog only takes a value from an edge.
  `update_flow` replaces the name and the graph: read the flow with `get_flow` first. Tower refuses a graph a run could not trust and says why.
- `"variables": [{"name", "type", "value"}]` in the graph configure the flow: `type` is `text`, `number`,
  `boolean` or `json`, and `value` is fixed, a run never changes it. A `value.variable` block gives it
  as a value, `{var.name}` writes it in an inline value. Put what a user would change from one copy
  to another (an id, an address, a threshold) in a variable rather than inside the blocks.
- A `variable` setting takes the name of a variable of the flow.
- A `secret` setting takes the name of a secret: `list_flow_secrets` and `list_workspace_flow_secrets`
  give the names, never the values. Only the user creates a secret.
- `run_flow` runs the saved graph once as a test: actions only report what they would do, but a
  Script block really runs. Read the result with `list_flow_runs`.
- `duplicate_flow` copies a flow in its workspace; `export_flow` gives a code that `import_flow` turns
  into a flow in another workspace. Both arrive paused with the variables of the source, without its
  secrets: say which secrets to create, and which variables to set, before the user activates them.
- Deleting a flow stays with the user, in the editor.

### The Script block and the `tower` SDK

The *Script* block runs a Python script in a sandbox: 60 seconds at most, 256 MiB, 32 processes, the
public internet only, standard library only. The script receives its message as JSON on its standard
input, and the `tower` module reads it for it:

```python
from tower import tower

tower.message       # {"id", "event", "payload", "input", "secret", "workspace", "flow": {"id", "name", "node"}, "manual"}
tower.tools()       # the tools the script may call, with their description
tower.call("list_tasks")                     # any read tool of the MCP server, its JSON answer decoded
tower.call("list_jira_issues", mine=True)    # with the arguments of the tool
tower.call("search_workspace", q="login")
tower.emit("report.ready", {"todo": 3})      # an event emitted once the script succeeds
```

- `input` is the value wired to the block, `secret` the value of the secret chosen on the block (a
  secret of the flow, or of the workspace, by name); a secret value is masked (`••••`) in the run.
- **`tower.call()` is how a script reads the workspace**: tasks, sprints, merge requests, Jira
  issues, agenda, documentation, history. It calls the same read tools as you, with a token made
  for the script, read only, with the rights of the author of the flow, that dies with it. It raises
  `TowerError` (`from tower import TowerError`) on a refused call, and needs the workspace's *AI
  agent access (MCP)* to allow reading. A script never writes through Tower: it answers with its
  output and the events it emits.
- What it prints is the `output` of the block, read as JSON in `result`; its error output is
  `errors`. An exit code other than 0 follows the `failed` link.
- `/data` is kept between scripts and shared by the flows of the author in this workspace; `/tmp`
  starts empty.
- With **Async** ticked, the run goes on at once without waiting for the script, and the block gives
  no output: only the events it emits count.
- Without a script, the *Tower* blocks read the workspace too: one block per read tool, its arguments
  as fields, its answer in `result`.
- Emitted events: 10 at most, never with the type of the event that started the run, and flows
  answering each other stop after 5. They are written in the history with the origin `flow`.
