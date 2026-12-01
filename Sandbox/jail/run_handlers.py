import asyncio
import json
import os
import sys

from tower_connector import Handler, HandlerFile, InjectedOption

NO_COMMAND_EXIT = 127


def main() -> int:
    with open(sys.argv[1]) as file:
        source = HandlerFile(None, mapping=json.load(file))
    message = json.load(sys.stdin)
    handler = Handler(source, timeout=float(os.environ['TOWER_TIMEOUT']), max_jobs=1, outbox=None, console=None)

    try:
        chains = source.chains_for(message)
    except InjectedOption as refusal:
        print(refusal, file=sys.stderr)
        return 1
    if not chains:
        print(f'no pattern matches {message.get("event")!r}', file=sys.stderr)
        return 0

    status, exit_code, output, following = asyncio.run(handler.execute_all(chains, message))
    if output:
        print(output)
    if following:
        with open(os.environ['TOWER_NEXT_FILE'], 'w') as file:
            json.dump(following, file)

    if status == 'succeeded':
        return 0
    return exit_code or NO_COMMAND_EXIT


if __name__ == '__main__':
    sys.exit(main())
