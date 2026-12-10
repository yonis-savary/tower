<p align="center">
  <img src="Frontend/public/favicon.svg" alt="Tower logo" width="96" height="96" />
</p>

<h1 align="center">Tower</h1>

<p align="center">
  <strong>A self-hosted device and automation mediator.</strong><br />
  Tasks, Jira tickets and merge requests in one place, and every device you own reacting to them.
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="MIT License" /></a>
  <img src="https://img.shields.io/badge/self--hosted-Docker-2190FF.svg" alt="Self-hosted with Docker" />
  <img src="https://img.shields.io/badge/AI--coded-Claude%20Code-D97757.svg" alt="AI-coded with Claude Code" />
</p>

---

## Why Tower

Your work is scattered: tasks in one tool, tickets in Jira, merge requests in Bitbucket or GitHub, and a laptop, a desktop and a
server that each need to do something when one of those changes.

Tower brings them together. It follows your tools, keeps a timeline of everything that happens, and sends **events** to
the devices you connect, which run whatever you decided they should run: a notification, a deploy script, or a Claude
Code session opened on the ticket you are looking at.

Everything runs on your own server. Your devices open the connection to Tower themselves: no port to open, it works
behind any NAT.

## Features

Everything below is scoped to a **workspace**: separate *work* from *home*, each with its own data, devices and members.

- **Tasks** and **sprints**, on a board and a backlog, written in bulk from free **notes** (one line, one task), and a
  **timeline** of what was worked on over a period
- Your **Jira** boards, as profiles narrowed by an optional JQL filter, with **transitions by drag and drop**
- Your **Bitbucket** and **GitHub** merge requests, as a **tree of stacked branches**
- **Documentation**: Markdown pages with **Mermaid diagrams**, images and their past versions
- A shared **agenda**, with recurring items and participants
- **Events** launched by hand or as **quick actions**, and sent to your **devices**
- **Automation**: graph **flows** triggered by an event, a webhook or a schedule, that launch events, scripts, HTTP
  calls or **push notifications** on your phone or computer, with secrets of their own
- **AI agents** connected through **MCP**: Claude Code, Claude Desktop or any MCP client reads and acts on a workspace
- **Agent Skills**: guidelines to download from the Help, which prepare an agent to work with Tower
- A **history** of everything, with what each device answered, and a **search** across the whole workspace
- Members, sections and a color per workspace
- Light and dark themes, English and French

## Connection

A device joins a workspace with the **connector**: a single Python file (3.10 or later, nothing to install) that opens a
WebSocket to Tower, so no port has to be opened on the device. Its configuration, created in Tower under **Automation →
Configurations**, says which events it listens to and which command to run for each:

```json
"handlers": {
  "pr.pipeline.failed": "notify-send 'Pipeline failed' '{payload.title}'",
  "deploy.*": ["git -C ~/projects/api pull", "make -C ~/projects/api deploy"]
}
```

Commands run without a shell, with the event as JSON on their standard input, and their result comes back to the
history. The handlers can be built in a form in Tower, which writes them into the downloaded configuration, also
available as a single-use `curl` link. Tower only triggers what a device agreed to run: it never sends a command to
execute. To run the connector as a service,
see *Help / API → Linux service* in the app.

## Flows

Some automations need no device at all: a **flow** runs on Tower itself. It is a graph drawn under **Automation →
Flows**: a trigger (an event of the workspace, a call to its webhook, or a schedule) starts it, then its blocks run
along the white links and read values along the coloured ones. They compare and branch, emit events, call an HTTP
API, send a push notification, or run a **Python script** in a sandbox, which reads the workspace through the same
tools as the AI agents.

A block that needs a token or a password takes a **secret**, chosen by name: secrets of the workspace are managed in
its settings, secrets of one flow in its editor, and their value is never shown again. A flow can be tested from the
editor, where its actions only report what they would do, and its runs keep each step it went through. A **private**
flow is seen by its author alone.

## AI agents (MCP)

Tower is also an **MCP server**, at `/mcp`. An agent connects with a **personal token**, created in **Settings → AI
agents** and bound to one workspace: it reads the tasks, sprints, Jira issues, merge requests, documentation and
history, and with a write token creates or moves tasks, changes the status of an issue, writes and tests flows, or
sends events to your devices.

Each workspace chooses what agents may do in it (blocked, read, or read and write), whatever their token, and every
call shows in the history under the name of its token. Secret values, access management and deletions are never
exposed to agents. The setup commands for Claude Code and Claude Desktop are in *Help / API → AI agents (MCP)* in the app.

## Getting started

Tower runs with Docker. You need Docker with Compose, and `make`.

```sh
git clone https://github.com/yonis-savary/tower.git
cd tower
cp .env.example .env
```

Edit `.env`: give a name to `COMPOSE_PROJECT_NAME`, set the database passwords, set `env=prod` on a server, and set
`UID`/`GID` to your own (`id -u`, `id -g`). Then build, generate the application key and start:

```sh
make build
make exec key:generate   # copy the printed key into APP_KEY
make exec "migrate:migrate --skip-generation"   # the models come with the sources
make up
```

`make exec <command>` runs a Tower command in its container, a one-off one while the stack is stopped, and a shell
without a command. Put a command with options in quotes, or `make` reads them as its own:
`make exec "migrate:rollback --steps=2"`. `make exec cube:help` lists them.

Create your account, with its first workspace, and log in at `http://localhost:8081` with the printed password:

```sh
make exec app:create-user you@example.com
```

Registration from the login page is closed unless `REGISTRATION_OPEN=true` in `.env`: on a public instance, anyone
could then create an account. Otherwise every account is created with this command.

The instance works in the timezone `APP_TIMEZONE` of `.env` (`Europe/Paris` by default): crons, agenda times and the
times typed in the frontend are read in it. Dates are stored in UTC.

One process serves the frontend, the API, the flow webhooks and the websockets of the devices and browsers, on the port
`TOWER_HTTP_PORT` of `.env`, and runs the queues and the flow schedules. Port `8088` (`TOWER_WEBSOCKET_PORT`) leads to it
too, for the devices configured when the websockets had a server of their own.

A session ends after `SESSION_LIFETIME` minutes without a request (120 by default); the browser that logged in is then
logged back in for 14 days, until it logs out. These tokens are kept in `Storage/Cache`: a restart keeps them.

The Script block of the flows runs in the `sandbox` service, once `SANDBOX_TOKEN` in `.env` holds a long random string
(`openssl rand -hex 32`, for instance) shared by Tower and the sandbox. Left empty, scripts can be written but never run.

Push notifications are optional: generate their keys once, copy them into `.env` (`VAPID_PUBLIC_KEY`,
`VAPID_PRIVATE_KEY`, plus a `VAPID_SUBJECT` such as `mailto:you@example.com`), then restart with `make down up`:

```sh
make exec app:push-keys
```

In production:

- set `env=prod` in `.env`: in `debug`, an error answers with its stack trace;
- put Tower behind a TLS reverse proxy that forwards the `Host` header and the websocket upgrades (the websocket
  paths are `/devices` and `/workspaces/<id>/devices`), sends `X-Forwarded-Proto: https` (the session cookie is only
  marked `Secure`, and the address of the connector configurations only `wss://`, with it) and `Strict-Transport-Security`. Ports
  `8081` and `8088` are published on `127.0.0.1` only : the proxy must run on the same host;
- list your public address in `WEBSOCKET_ALLOWED_ORIGINS`, and the address of the proxy in `TRUSTED_PROXIES`: Tower
  reads `X-Forwarded-For` from it alone, so without it the login throttling counts the address of the proxy for every
  client. A connector configuration takes the scheme of the page that asked for it (`wss://` from an `https://` page),
  and `X-Forwarded-Proto` only without one. The browser opens its
  websocket on the address of its page whatever this setting.

With nginx, for instance (certificates from certbot):

```nginx
# In the http block, once (for instance /etc/nginx/conf.d/upgrade.conf)
map $http_upgrade $connection_upgrade {
    default upgrade;
    ''      close;
}

server {
    listen 443 ssl;
    server_name tower.example.com;

    ssl_certificate     /etc/letsencrypt/live/tower.example.com/fullchain.pem;
    ssl_certificate_key /etc/letsencrypt/live/tower.example.com/privkey.pem;

    add_header Strict-Transport-Security "max-age=31536000" always;
    client_max_body_size 20m;

    location / {
        proxy_pass http://127.0.0.1:8081;
        proxy_http_version 1.1;
        proxy_set_header Upgrade $http_upgrade;
        proxy_set_header Connection $connection_upgrade;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        # nginx closes a connection silent for 60 s by default, an idle websocket included
        proxy_read_timeout 1h;
    }
}
```

Without the `Upgrade` and `Connection` headers, nginx hands the websocket handshake to Tower as a plain `GET`, which
answers with the frontend page: the browser then reports a failed connection, and the network tab shows a `200`
where a `101 Switching Protocols` was expected. A `403` instead means the origin is missing from
`WEBSOCKET_ALLOWED_ORIGINS`.

Later updates are a single `make deploy`. For 5 minutes after it, `Docker/release.sh` checks `/api/health` in the
background, and after 3 failed checks in a row repairs what it can:

- it empties the cache (`Storage/Cache`) and restarts Tower;
- still failing: it brings the previous release back (the image `deploy` kept as `<project>-app:previous`, without
  rebuilding), writes `Storage/release-degraded.json`, and the application shows a "degraded mode" notice in its
  navigation bar. The database is not rolled back: the previous release runs on the migrated schema. Fix the cause,
  then run `make deploy` again, which removes that file.

Its log is in `Storage/Logs/release.log`.

### Coming from the PHP release

The database, `Storage/` and `.env` stay. Run `git pull` first, so that `make deploy` is the new one, then
`make deploy`: it builds the new image, applies the migrations the PHP release did not have, and removes the former
containers (nginx, php-fpm, websocket, scheduler, push, live-handlers). `WEBSOCKET_SECRET` and `TOWER_WEBSOCKET_URL`
are no longer read. Everyone logs in again: the sessions are now kept in the database.

The flows replace the workspace webhooks, the scheduled events, the notification rules, the beacons and the live
handlers: the migrations **delete them without converting them**. Note the ones you use before deploying, to draw them
again as flows.

The devices keep their configuration: port `8088` still leads to `/devices`. Behind a reverse proxy, point the host the
devices use for the websockets at Tower, as the application. A configuration downloaded again gives the address of
the application.

## Development

The stack, the development commands and the architecture are described in [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md).

## License

[MIT](LICENSE) © Yonis Savary
