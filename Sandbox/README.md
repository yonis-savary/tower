# Sandbox

The service that runs the live handlers (`ARCHITECTURE.md` § Live handlers): each run is a script or
a HandlerJSON, run once in an nsjail jail, inside a single Docker container, without the host's
Docker socket.

## Isolation suite

On its own, with a fake Tower in place of the real one:

```sh
docker compose -f Sandbox/compose.yaml up -d --build sandbox fake-tower tower-db
docker compose -f Sandbox/compose.yaml run --rm tester
docker compose -f Sandbox/compose.yaml down -v
```

## API

Unix socket `/run/sandbox/sandbox.sock`, in a volume shared with php-fpm and the queue worker,
`Authorization: Bearer <SANDBOX_TOKEN>`.

`POST /runs`

```json
{
  "pair": "u3-w12",
  "language": "python",
  "source": "from tower import tower\nprint(tower.message['event'])",
  "event": {"event": "deploy.start", "payload": {}},
  "timeout": 60,
  "env": {"NAME": "value"},
  "tower_token": "tower_…"
}
```

- `pair` names the `/data` directory of the run: one per member and workspace.
- `language`: `python` runs `source` as a script; `json` runs it as a HandlerJSON with the engine of
  the connector (`Connector/src/tower_connector/core.py`, copied into the image).
- `event` reaches the run as JSON on its standard input.
- `tower_token`, optional: the run gets a socket `/run/tower.sock` relaying `POST /mcp` to
  `SANDBOX_TOWER_URL` with this token added. The token itself never enters the jail.

Answer: `status` (`succeeded`, `failed`, `timeout`, `killed`), `exit_code`, `stdout`, `stderr` (64 KiB
each at most), `truncated`, `duration_ms`, `next` (the next events of a run that succeeded, 10 at
most). `429` when the pair already runs something, `503` when every slot is taken
(`SANDBOX_MAX_RUNS`).

## What a run sees

| | |
|---|---|
| processes | its own only (PID 1, a new PID namespace) |
| files | `/usr` and a few files of `/etc` read only, `/tmp` in tmpfs, `/data` of its pair, `/out` for its next events |
| identity | uid 1000 in the jail, `nobody` outside |
| resources | 256 MiB, 32 PIDs, 0.5 CPU, files of 16 MiB, 64 descriptors, its timeout |
| network | the public internet; neither the private ranges (database, other containers, host) nor Tower itself, except through the relay |
| sandbox | neither its socket, nor its token, nor the data of the other pairs |
| tools | `python3` (standard library and the `tower` module), `curl`, `jq`, the usual Unix tools |

## Rights of the container, and why

| Option | Reason |
|---|---|
| `SYS_ADMIN`, `seccomp=unconfined`, `apparmor=unconfined` | nsjail creates namespaces and mounts |
| `systempaths=unconfined` | Docker masks paths of `/proc`, and the kernel then refuses a fresh `/proc` in a user namespace |
| `NET_ADMIN` | the outbound firewall set at startup: only root, the server, reaches the private ranges |
| `cgroup: private` | the limits of each run, in the cgroup of the container |
| `read_only` | nothing is written outside `/srv/pairs`, `/srv/jobs` and `/tmp` |

The container holds neither the `.env` of Tower nor any access to its database: escaping a jail only
reaches it.

## Not handled yet

- A disk quota on `/data`.
- A seccomp filter inside the jail (nsjail supports one, in Kafel).
- One uid outside the jail per pair, rather than `nobody` for all of them.
- Outbound rate limits.
- Python dependencies beyond the standard library.
