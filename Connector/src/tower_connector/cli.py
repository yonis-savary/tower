"""Tower connector : python3 tower-connector.pyz [config.json] [--handler "<command>" | --handler-file handlers.json] [--server] [--no-color]
                     python3 tower-connector.pyz [config.json] --once [--event "<pattern>"] [--timeout <seconds>]

Each event Tower sends is given to the handler : the message as JSON on its standard input,
TOWER_EVENT, TOWER_EVENT_ID, TOWER_DELIVERY and TOWER_WORKSPACE in its environment. Its exit code
and output are sent back to Tower, in the history of the event.

Handlers map event patterns to one command or a list of commands, or to an object choosing the
answer sent to Tower and the next events to trigger :
    {"task.*": "notify-send Tower {payload.title}", "deploy.*": ["git pull", "make deploy"],
     "backup.run": {"run": "backup.sh", "response": {"log": "{stdout}"}, "next": {"type": "backup.done"}}}
A command starting with a .py or .pyz file runs with the Python of the connector.
They are read, by priority, from --handler (one command for every event), --handler-file, or the
"handlers" section of the configuration.

In a terminal, the connector shows its robot and its log in a window. --server, or an output that is
not a terminal (a service, a pipe), writes the log line by line instead, without color.

--once waits for a single event instead, matching --event if given : it writes the whole message as
JSON on its standard output, acknowledges it, and stops. Without an event before --timeout, it
stops with the exit code 124. Everything else goes to the error output, and no handler runs.
"""

import argparse
import asyncio
import json
import os
import sys

from .core import (
    ONCE_TIMEOUT_EXIT, REQUIRED_KEYS, Connector, Console, Fatal, HandlerFile, SingleCommand, read_config, run, split_command, wait_once,
)


def parse_arguments() -> argparse.Namespace:
    parser = argparse.ArgumentParser(prog="tower-connector", description="Connects this device to Tower and runs a handler for each event.")
    parser.add_argument("config", nargs="?", help="configuration file, unless it is embedded in this connector")
    handlers = parser.add_mutually_exclusive_group()
    handlers.add_argument("--handler", help='command run for each event, e.g. --handler="python3 handler.py"')
    handlers.add_argument("--handler-file", metavar="FILE", help='JSON file mapping event patterns to the commands to run, instead of the "handlers" of the configuration')
    parser.add_argument("--handler-timeout", type=float, default=60, metavar="SECONDS", help="stop a handler running longer (default: 60)")
    parser.add_argument("--max-jobs", type=int, default=4, metavar="COUNT", help="handlers running at the same time (default: 4)")
    parser.add_argument("--server", action="store_true", help="the log line by line, without the interface nor color, for a service (the default when the output is not a terminal)")
    parser.add_argument("--no-color", action="store_true", help="no color (also with NO_COLOR)")
    handlers.add_argument("--once", action="store_true", help="wait for one event, write it as JSON on the standard output and stop, without running any handler")
    parser.add_argument("--event", metavar="PATTERN", help='with --once : the event to wait for, a pattern as in the configuration ("probe.*"), any event otherwise')
    parser.add_argument("--timeout", type=float, metavar="SECONDS", help=f"with --once : stop with the exit code {ONCE_TIMEOUT_EXIT} when no event came in time")
    parser.add_argument("--demo", action="store_true", help="play the interface with a simulated Tower, without connecting : 1-6 tricks, s sleep, e event, o offline, c connected, f fatal")
    arguments = parser.parse_args()

    if arguments.handler_timeout <= 0 or arguments.max_jobs < 1:
        parser.error("--handler-timeout and --max-jobs must be positive")
    if not arguments.once and (arguments.event is not None or arguments.timeout is not None):
        parser.error("--event and --timeout only go with --once")
    if arguments.timeout is not None and arguments.timeout <= 0:
        parser.error("--timeout must be positive")
    if arguments.handler is not None and not split_command(arguments.handler):
        parser.error("--handler is empty")
    if arguments.demo and (arguments.once or arguments.server):
        parser.error("--demo is the interface : not with --once nor --server")

    return arguments


def colored(arguments: argparse.Namespace, stream) -> bool:
    return not arguments.no_color and not arguments.server and stream.isatty() and "NO_COLOR" not in os.environ


def interactive(arguments: argparse.Namespace) -> bool:
    """The interface needs a terminal to draw in and a keyboard to quit it ; anything else gets the log."""
    return not arguments.server and not arguments.once and sys.stdin.isatty() and sys.stdout.isatty() and os.environ.get("TERM") != "dumb"


async def start(arguments: argparse.Namespace, config: dict, handler: SingleCommand | HandlerFile | None) -> int:
    if arguments.once:
        # The standard output only carries the event : a script reads it as is
        console = Console(colored(arguments, sys.stderr), sys.stderr)
        return await wait_once(Connector(None, arguments.handler_timeout, arguments.max_jobs, console, arguments.event or "*"), config, arguments.timeout)

    console = Console(colored(arguments, sys.stdout))
    await run(Connector(handler, arguments.handler_timeout, arguments.max_jobs, console), config)
    return 0


def handler_source(arguments: argparse.Namespace, config: dict) -> SingleCommand | HandlerFile | None:
    """--handler, then --handler-file, then the "handlers" of the configuration. None with --once, which runs none."""
    if arguments.once:
        return None
    if arguments.handler:
        return SingleCommand(split_command(arguments.handler))

    try:
        if arguments.handler_file:
            source = HandlerFile(arguments.handler_file)
            source.load()
            return source
        if "handlers" not in config:
            return None
        if arguments.config:
            source = HandlerFile(arguments.config, section="handlers")
            source.load()
            return source
        return HandlerFile(None, mapping=config["handlers"])
    except ValueError as error:
        raise Fatal(f"handlers: {error}")


def main() -> int:
    arguments = parse_arguments()
    color = not arguments.no_color and "NO_COLOR" not in os.environ

    try:
        if arguments.demo:
            from .interface import app

            return app.demo(color)

        config = read_config(arguments.config)
        missing = [key for key in REQUIRED_KEYS if not config.get(key)]
        if missing:
            raise Fatal(f"missing in configuration: {', '.join(missing)}")

        handler = handler_source(arguments, config)
        if interactive(arguments):
            from .interface import app

            return app.connect(config, handler, arguments.handler_timeout, arguments.max_jobs, color)
        return asyncio.run(start(arguments, config, handler))
    except Fatal as error:
        print(error, file=sys.stderr)
        return 1
    except (OSError, json.JSONDecodeError) as error:
        print(f"cannot read configuration: {error}", file=sys.stderr)
        return 1
    except KeyboardInterrupt:
        return 0
