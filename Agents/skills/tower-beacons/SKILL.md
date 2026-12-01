---
name: tower-beacons
description: Opens a Tower beacon to react, on this computer, to an outside application calling Tower — for instance a probe placed in a Laravel app during a debugging session. Use when the user wants to be told, or wants you to act, when something happens in another application (a route is hit, a job fails, a value changes), through Tower. Covers opening the beacon, wiring the probe, listening once or continuously, reading its history and expiring it.
---

# Tower beacons

A beacon is a temporary listening space in a Tower workspace:

- its own **webhooks**, which the outside application calls;
- its own **connector configuration**, which receives the events of the beacon only, unless you
  open it to the workspace (below);
- its own **history**, grouped under one line;
- a lifetime of **1 to 168 hours**. Once expired, its webhooks answer `410` and its connectors are
  disconnected. It cannot be extended: open a new one.

Read `tower_guidelines.md` first for events, connectors and handlers. This skill needs the Tower
MCP tools with a **write** token, Python 3.10 or later, and `tower-connector.pyz` (in the agent kit
downloaded from Tower's Help, or from the *Devices* page).

## 1. Open the beacon

Confirm with the user, then call `create_beacon`:

```json
{ "name": "Invoice export probe", "hours": 4, "webhooks": [{ "name": "Probe", "events": ["probe.hit"] }] }
```

- Pick event types that say what happened (`probe.hit`, `export.failed`); a webhook triggers
  every type it lists, with the body of the call as payload.
- Pick the shortest lifetime that covers the work. A workspace has 5 active beacons at most.
- **Closed by default.** Open it to the workspace only as far as the task needs, each way on its own:
  - `"receive_workspace": ["test.b"]`: the configuration of the beacon also receives the workspace
    events matching these patterns, for instance what a live handler or an integration sends. Use it
    to listen locally to something happening in Tower.
  - `"emit_to_workspace": true`: the events of the beacon (its webhook calls, the next events of its
    connector) also reach the whole workspace: the devices, the notifications and the live handlers.
    Ask the user before: it lets an outside application trigger events for everyone.

**The answer is the only one holding the secrets.** Store them right away, outside any repository:

- `config` → `~/.tower/beacons/<slug>.json`, then `chmod 600` it. It is the connector
  configuration, ready to use.
- each webhook: the address of Tower followed by its `path`, and its `secret`.
- `beacon.id` and `beacon.history`: to expire it and to read its history.

Never write a secret in code that gets committed, in a log, or in your answer to the user.

## 2. Wire the probe

The application calls the webhook with `POST`, a JSON object as body (32 KiB at most, `{}` if
empty) and the secret in the `X-Tower-Secret` header.

| Answer | Meaning |
|---|---|
| `204` | accepted: the events are triggered |
| `401` | wrong or missing secret |
| `410` | the beacon has expired |
| `422` | the body is not a JSON object, or too big |
| `429` | more than 60 calls a minute on this webhook |

A probe must **never slow down or break the application**: call after the response, with a short
timeout, and ignore every failure. Send only what is needed to react, never personal data or
credentials. In Laravel:

```php
// .env, never committed:
// TOWER_PROBE_URL=https://tower.example.com/api/hooks/<uuid>
// TOWER_PROBE_SECRET=whsec_…

// config/services.php: env() reads nothing once the configuration is cached
'tower_probe' => ['url' => env('TOWER_PROBE_URL'), 'secret' => env('TOWER_PROBE_SECRET')],

// where it happens
dispatch(function () use ($invoice) {
    rescue(fn () => Http::timeout(2)
        ->withHeaders(['X-Tower-Secret' => config('services.tower_probe.secret')])
        ->post(config('services.tower_probe.url'), ['invoice' => $invoice->id, 'status' => $invoice->status]), report: false);
})->afterResponse();
```

Tell the user where you placed the probe, the entry and the variables: they all have to be removed at the end.

## 3. Listen

**One event at a time** — the usual way. Run in the background:

```sh
python3 tower-connector.pyz ~/.tower/beacons/<slug>.json --once --event "probe.*" --timeout 1800
```

When it ends, its standard output holds the whole event as one JSON line (`event`, `payload`,
`id`, `delivery`…), exit code `0`. Exit code `124` means nothing came before the timeout; `1`
means Tower refused the configuration, usually because the beacon expired. Act on the event, then
start it again for the next one.

Events sent while no connector runs are lost for the connector, not for Tower: before waiting
again, read what you may have missed with `list_history` and `parent` set to `beacon.history`.

**A stream of events** — for a long session where every hit matters: run the connector without
handler in the background and watch its output line by line (Claude Code: the `Monitor` tool).
Each event shows as `-> <type> #<delivery> <payload>`.

**Without you** — if the user wants something to happen even when no session is open, write a
handler script for them (see the guidelines) and add it with `--handler` or a `handlers` section
in the configuration file. Its `next` events stay inside the beacon.

## 4. Read what happened

- `list_beacons`: every beacon of the workspace, its webhooks, expiry and number of events.
- `list_history` with `parent` = `beacon.history`: the events of the beacon, newest first, by
  pages of 50 (`before` for the next page).
- `list_event_deliveries` with a line id: what your connector answered to it.

## 5. Close

When the work is done, or the user says so:

1. `expire_beacon` with `beacon.id` (confirm first): its webhooks stop and its connectors are
   disconnected.
2. Remove the probe from the application, its `services.php` entry and its two environment variables.
3. Delete `~/.tower/beacons/<slug>.json`.

A forgotten beacon expires on its own, but the probe would keep calling Tower for nothing.
