# Tower — guidelines for agents

Tower is a self-hosted hub for one person or a small team: tasks and sprints, Jira boards,
Bitbucket merge requests, documentation, an agenda, a history of everything, and **events sent to
devices**. Everything belongs to a **workspace**.

## Reaching Tower

- You act through Tower's **MCP server** (`https://<tower>/mcp`), with a personal token bound to one
  workspace. A read token only sees read tools; a write token also sees the tools whose
  description starts with `[write]`, if the workspace is open to writing.
- **Confirm with the user before calling a `[write]` tool**: they change data or send events to
  real devices.
- Everything you do is written in the history under the name of your token.
- Lists that can grow take filters or pages: narrow them rather than reading everything.
- Secrets, access management and deletions are never exposed, with one exception: `create_beacon`
  answers the secrets of the beacon it creates (see below).

## Events

An event has a **type** (`deploy.start`, `task.status_changed`, `probe.hit`…: lowercase words
separated by dots) and a **payload**, a JSON object. It is written in the history, then sent to the
connected devices whose configuration listens to it. Events come from the user, quick actions,
webhooks, schedules, integrations (`pr.*`, `jira.issue.*`), task and sprint changes, and devices
answering an event (`next`, below).

**A device that is not connected when an event is sent never receives it**: Tower keeps no queue
per device. The history keeps everything: read it to catch up (`list_history`).

## Connectors

A device joins a workspace with the **connector**, `tower-connector.pyz`: a single Python file
(3.10 or later, nothing to install). Tower never calls a device; the connector opens the
connection itself, so no port has to be opened and it works behind any NAT.

### Configuration

A configuration (created by the user under *Devices*, or by `create_beacon`) is a JSON file:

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

- from Tower: `{"type": "connection", "uuid": …}` when connected;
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

## Beacons

A beacon is a temporary listening space you open to react to an outside application: its own
webhooks, its own connector configuration, its own history, for 1 hour to 7 days. Closed by default,
it can receive workspace events (`receive_workspace`, patterns) or send its own to the workspace
(`emit_to_workspace`). Use the `tower-beacons` skill.

## Live handlers

A live handler is a handler that **Tower runs itself**, in a sandbox on its server, for each event
of the workspace matching its `listen` patterns: no device, no connector to keep running. Each
member has their own, in an order they choose; for an event, the handlers of a member run one after
the other, in that order. Write one when the user wants something to happen on an event without a
machine of theirs being on.

Tools: `list_live_handlers`, `get_live_handler`, `create_live_handler`, `update_live_handler`,
`reorder_live_handlers`, `run_live_handler`, `list_live_handler_runs`, `get_live_handler_run`,
`list_live_handler_versions`, `get_live_handler_version`, `restore_live_handler_version`.

- **Every change is a new version**, applied to the next event: `update_live_handler` takes only the
  fields to change, `restore_live_handler_version` brings a former version back. Nothing is lost.
- **Try before you leave it on**: `run_live_handler` runs a handler once with an event of your
  choice, even paused, and answers the run (`output`, `errors`, `next`). It sends nothing to the
  devices, and its next events are only reported. Then read the real runs with
  `list_live_handler_runs` (`status=failed` for the failures) and `get_live_handler_run`.
- A run lasts 60 seconds at most, with 256 MiB, 32 processes, and the public internet only. One run
  at a time per member: `run_live_handler` answers 409 while another one is in progress.

### HandlerJSON

`language: "json"`: `source` is the `handlers` section of a connector (see *Handlers* above): event
patterns mapped to a command, a list of commands, or `{run, response, next}`, with the same
placeholders. The commands run in the sandbox, without shell: `python3`, `curl`, `jq` and the usual
Unix tools, with the message as JSON on their standard input. Tower refuses a source the connector
would refuse, and says why.

### Python and the `tower` SDK

`language: "python"`: `source` is a script, `config` a JSON object of settings for it. The script
receives the event as JSON on its standard input, and the `tower` module reads it for it:

```python
from tower import tower

tower.message       # {"id", "event", "payload", "workspace", "config", "handler": {"id", "name", "version"}, "manual"}
tower.config        # the config of the handler
tower.tools()       # the tools the script may call, with their description
tower.call("list_tasks")                     # any read tool of the MCP server, its JSON answer decoded
tower.call("list_jira_issues", mine=True)    # with the arguments of the tool
tower.call("search_workspace", q="login")
tower.emit("report.ready", {"todo": 3})      # a next event, sent if the run succeeds
```

- **`tower.call()` is how a script reads the workspace**: tasks, sprints, merge requests, Jira
  issues, agenda, documentation, history. It calls the same read tools as you, with a token made
  for the run, read only, with the rights of the member, that dies with the run. It raises
  `TowerError` (`from tower import TowerError`) on a refused call, and needs the workspace's *AI agent access (MCP)* to allow
  reading. A script never writes through Tower: it answers with its output and its next events.
- What it prints is the output of the run, its error output the errors; an exit code other than 0
  marks the run failed.
- `/data` is kept between runs and shared by the member's handlers in this workspace; `/tmp`
  starts empty. Standard library only.

### Next events

A run that succeeds may send next events (`next` in HandlerJSON, `tower.emit()` in Python): 10 at
most, never with the type of the event it answers, and a chain of live handlers answering each other
stops after 5. They are written in the history with the origin `live_handler`, and reach the devices
and the other handlers like any event.
