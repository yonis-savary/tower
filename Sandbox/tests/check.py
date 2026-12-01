import http.client
import json
import os
import socket
import sys
import textwrap
import time
from concurrent.futures import ThreadPoolExecutor

SOCKET_PATH = '/run/sandbox/sandbox.sock'
TOKEN = os.environ['SANDBOX_TOKEN']


class UnixConnection(http.client.HTTPConnection):
    def __init__(self):
        super().__init__('sandbox', timeout=120)

    def connect(self):
        self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        self.sock.connect(SOCKET_PATH)


def call(method: str, path: str, body: dict | None = None, token: str | None = TOKEN) -> tuple[int, dict]:
    connection = UnixConnection()
    headers = {'Content-Type': 'application/json'}
    if token is not None:
        headers['Authorization'] = f'Bearer {token}'
    connection.request(method, path, body=json.dumps(body) if body is not None else None, headers=headers)
    response = connection.getresponse()
    return response.status, json.loads(response.read())


def run(pair: str, source: str, event: dict | None = None, language: str = 'python', **options) -> tuple[int, dict]:
    return call('POST', '/runs', {'pair': pair, 'language': language, 'source': textwrap.dedent(source), 'event': event or {}, **options})


RUN_TOKEN = 'tower_run-token'


results: list[tuple[bool, str, str]] = []


def check(name: str, passed: bool, detail: object) -> None:
    results.append((passed, name, str(detail)))
    print(f"{'PASS' if passed else 'FAIL'}  {name}  ->  {detail}")


def wait_for_sandbox() -> None:
    for _ in range(50):
        try:
            if call('GET', '/health')[0] == 200:
                return
        except OSError:
            time.sleep(0.2)
    sys.exit('sandbox did not answer on its socket')


def test_event_round_trip():
    status, body = run('alice-ws1', '''
        import json, sys
        message = json.load(sys.stdin)
        print(message["event"], message["payload"]["branch"])
    ''', {'event': 'deploy.start', 'payload': {'branch': 'main'}})
    check('event in on stdin, stdout out', body.get('status') == 'succeeded' and body.get('stdout') == 'deploy.start main\n', body)


def test_pid_isolation():
    status, body = run('alice-ws1', '''
        import os
        pids = sorted(int(entry) for entry in os.listdir("/proc") if entry.isdigit())
        print(os.getpid(), pids)
    ''')
    check('ps sees only its own run', body.get('stdout') == '1 [1]\n', body.get('stdout'))


def test_filesystem():
    status, body = run('alice-ws1', '''
        import os
        try:
            open("/usr/owned", "w")
            print("usr writable")
        except OSError as error:
            print("usr read-only:", error.strerror)
        print("root:", sorted(os.listdir("/")))
        print("srv visible:", os.path.exists("/srv"), "socket visible:", os.path.exists("/run/sandbox"))
        print("token in env:", "SANDBOX_TOKEN" in os.environ)
    ''')
    stdout = body.get('stdout', '')
    check('system is read-only', 'usr read-only' in stdout, stdout.splitlines()[:1])
    check('no sandbox internals (pairs, socket, token)', 'srv visible: False socket visible: False' in stdout and 'token in env: False' in stdout, stdout.splitlines()[1:])


def test_pair_storage():
    counter = '''
        import pathlib
        counter = pathlib.Path("/data/counter")
        value = int(counter.read_text()) + 1 if counter.exists() else 1
        counter.write_text(str(value))
        print(value)
    '''
    session = int(time.time())
    first = run(f'bob-ws2-{session}', counter)[1].get('stdout')
    second = run(f'bob-ws2-{session}', counter)[1].get('stdout')
    other = run(f'carol-ws2-{session}', counter)[1].get('stdout')
    check('/data persists across runs of a pair', (first, second) == ('1\n', '2\n'), (first, second))
    check("a pair never sees another pair's /data", other == '1\n', other)


def test_secrets_injection():
    status, body = run('alice-ws1', 'import os; print(os.environ["GITHUB_TOKEN"])', env={'GITHUB_TOKEN': 'ghp_example'})
    check('pair secrets arrive as env', body.get('stdout') == 'ghp_example\n', body.get('stdout'))


def test_fork_bomb():
    status, body = run('mallory-ws1', '''
        import os, time
        forks = 0
        for _ in range(500):
            try:
                if os.fork() == 0:
                    time.sleep(3)
                    os._exit(0)
                forks += 1
            except OSError:
                break
        print(forks)
    ''', timeout=10)
    forks = int(body.get('stdout') or -1)
    health = call('GET', '/health')[0]
    check('fork bomb capped by pids limit', 0 < forks < 32 and health == 200, f'{forks} forks, health {health}')


def test_memory():
    status, body = run('mallory-ws1', '''
        chunks = []
        for _ in range(64):
            chunks.append(bytearray(16 * 1024 * 1024))
        print("allocated 1 GiB")
    ''', timeout=20)
    check('memory capped at 256 MiB', body.get('status') in ('killed', 'failed') and 'allocated' not in body.get('stdout', ''), {key: body.get(key) for key in ('status', 'exit_code')})


def test_timeout():
    status, body = run('mallory-ws1', 'import time; time.sleep(60)', timeout=2)
    check('run killed at its timeout', body.get('status') == 'timeout' and body.get('duration_ms', 99999) < 5000, {key: body.get(key) for key in ('status', 'duration_ms')})


def test_output_flood():
    status, body = run('mallory-ws1', '''
        import sys
        line = "x" * 1023 + "\\n"
        for _ in range(100 * 1024):
            sys.stdout.write(line)
    ''', timeout=20)
    check('output flood truncated to 64 KiB', body.get('truncated') is True and len(body.get('stdout', '')) == 64 * 1024, {key: body.get(key) for key in ('status', 'truncated')})


def test_network():
    status, body = run('mallory-ws1', '''
        import socket
        for host, port in (("tower-db", 80), ("1.1.1.1", 443)):
            try:
                socket.create_connection((host, port), timeout=3).close()
                print(host, "reachable")
            except OSError as error:
                print(host, "unreachable:", error)
    ''', timeout=15)
    stdout = body.get('stdout', '')
    check("Tower's internal network unreachable", 'tower-db unreachable' in stdout, stdout.splitlines()[:1])
    print(f'INFO  outbound internet  ->  {stdout.splitlines()[1:]}')


def test_host_unreachable():
    status, body = run('mallory-ws1', '''
        import socket, struct
        with open("/proc/net/route") as routes:
            gateway = next(socket.inet_ntoa(struct.pack("<L", int(fields[2], 16))) for fields in (line.split() for line in routes) if fields[1] == "00000000")
        try:
            socket.create_connection((gateway, 80), timeout=3).close()
            print(gateway, "reachable")
        except OSError as error:
            print(gateway, "unreachable:", error)
    ''', timeout=15)
    check('Docker host unreachable through the gateway', 'unreachable' in body.get('stdout', ''), body.get('stdout', '').strip())


def test_api_guards():
    unauthorized = call('POST', '/runs', {'pair': 'alice-ws1', 'script': 'print(1)'}, token='wrong')[0]
    invalid_pair = run('../alice', 'print(1)')
    reserved_env = run('alice-ws1', 'print(1)', env={'TOWER_SOCKET': '/elsewhere'})
    check('wrong token refused', unauthorized == 401, unauthorized)
    check('invalid pair refused with a diagnostic', invalid_pair[0] == 422, invalid_pair[1])
    check('TOWER_ variables are reserved', reserved_env[0] == 422, reserved_env[1])


def test_handler_json():
    rules = json.dumps({
        'deploy.*': {
            'run': ['echo {payload.branch}', 'jq -r .payload.branch'],
            'response': {'branch': '{stdout}'},
            'next': {'type': 'deploy.announced', 'payload': {'branch': '{payload.branch}'}},
        },
        'task.*': 'echo never',
    })
    status, body = run('alice-ws1', rules, {'event': 'deploy.start', 'payload': {'branch': 'main'}}, language='json')
    check('HandlerJSON runs the matching pattern with the connector engine', body.get('status') == 'succeeded' and json.loads(body.get('stdout') or '{}') == {'branch': 'main\nmain'}, body.get('stdout'))
    check('HandlerJSON next events come back', body.get('next') == [{'type': 'deploy.announced', 'payload': {'branch': 'main'}}], body.get('next'))

    status, body = run('alice-ws1', json.dumps({'deploy.*': 'false'}), {'event': 'deploy.start'}, language='json')
    check('HandlerJSON failure is reported', body.get('status') == 'failed' and body.get('exit_code') == 1, {key: body.get(key) for key in ('status', 'exit_code')})

    status, body = run('alice-ws1', json.dumps({'deploy.*': 'echo {payload.option}'}), {'event': 'deploy.start', 'payload': {'option': '--help'}}, language='json')
    check('HandlerJSON refuses an option injected by the payload', body.get('status') == 'failed' and 'option' in body.get('stderr', ''), body.get('stderr', '').strip())


def test_python_next_events():
    status, body = run('alice-ws1', '''
        from tower import tower
        tower.emit("report.ready", {"count": len(tower.message["payload"])})
    ''', {'event': 'report.asked', 'payload': {'a': 1, 'b': 2}})
    check('Python emits next events through the SDK', body.get('next') == [{'type': 'report.ready', 'payload': {'count': 2}}], body.get('next'))

    status, body = run('alice-ws1', '''
        from tower import tower
        tower.emit("report.ready")
        raise SystemExit(3)
    ''')
    check('a failed run sends no next event', body.get('status') == 'failed' and body.get('next') == [], {key: body.get(key) for key in ('status', 'next')})


def test_sdk_reaches_tower_through_the_relay():
    status, body = run('alice-ws1', '''
        import os
        from tower import tower
        print(tower.call("list_tasks", status="doing")[0]["status"])
        print([tool["name"] for tool in tower.tools()])
        print("token in env:", any("run-token" in value for value in os.environ.values()))
        try:
            tower.call("delete_everything")
        except Exception as error:
            print("refused:", error)
    ''', tower_token=RUN_TOKEN)
    lines = body.get('stdout', '').splitlines()
    check('SDK calls a Tower tool', lines[:2] == ['doing', "['list_tasks']"], lines[:2])
    check('the run token never enters the jail', 'token in env: False' in lines, lines[2:3])
    check('a tool error surfaces as an exception', any(line.startswith('refused: delete_everything') for line in lines), lines[3:])


def test_tower_only_through_the_relay():
    status, body = run('mallory-ws1', '''
        import socket
        try:
            socket.create_connection(("fake-tower", 8000), timeout=3).close()
            print("fake-tower reachable")
        except OSError as error:
            print("fake-tower unreachable:", error)
        from tower import tower
        try:
            tower.call("list_tasks")
        except Exception as error:
            print("sdk:", error)
    ''', timeout=15)
    stdout = body.get('stdout', '')
    check('a run cannot reach Tower directly', 'fake-tower unreachable' in stdout, stdout.splitlines()[:1])
    check('without a run token, the SDK has no access', 'sdk: this run has no access to Tower' in stdout, stdout.splitlines()[1:])


def test_busy_pair():
    with ThreadPoolExecutor(2) as pool:
        first = pool.submit(run, 'dave-ws3', 'import time; time.sleep(2)')
        time.sleep(0.5)
        second = pool.submit(run, 'dave-ws3', 'print(1)')
        statuses = (first.result()[0], second.result()[0])
    check('one run at a time per pair', statuses == (200, 429), statuses)


def test_nine_pairs_in_parallel():
    pairs = [f'user{user}-ws{workspace}' for user in range(1, 4) for workspace in range(1, 4)]
    started = time.monotonic()
    with ThreadPoolExecutor(len(pairs)) as pool:
        answers = list(pool.map(lambda pair: run(pair, 'import time; time.sleep(1); print("done")'), pairs))
    elapsed = time.monotonic() - started
    succeeded = sum(1 for status, body in answers if body.get('status') == 'succeeded')
    check('3 users x 3 workspaces run in parallel', succeeded == 9 and elapsed < 4, f'{succeeded}/9 in {elapsed:.1f}s')


if __name__ == '__main__':
    wait_for_sandbox()
    for test in [value for name, value in list(globals().items()) if name.startswith('test_')]:
        test()
    failed = [name for passed, name, _ in results if not passed]
    print(f'\n{len(results) - len(failed)}/{len(results)} passed')
    sys.exit(1 if failed else 0)
