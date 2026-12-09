import hmac
import json
import os
import re
import socketserver
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
from dataclasses import dataclass
from http.server import BaseHTTPRequestHandler

SOCKET_PATH = '/run/sandbox/sandbox.sock'
PAIRS_ROOT = '/srv/pairs'
JOBS_ROOT = '/srv/jobs'
TOKEN = os.environ['SANDBOX_TOKEN']
MAX_RUNS = int(os.environ.get('SANDBOX_MAX_RUNS', '8'))
TOWER_URL = os.environ.get('SANDBOX_TOWER_URL', '').rstrip('/')

JAIL_ID = 65534
LANGUAGES = {
    'python': ('handler.py', ['/usr/local/bin/python3', '/job/handler.py']),
    'json': ('handlers.json', ['/usr/local/bin/python3', '/usr/local/lib/tower/run_handlers.py', '/job/handlers.json']),
}
PAIR_PATTERN = re.compile(r'[a-z0-9][a-z0-9-]{0,62}')
ENV_NAME_PATTERN = re.compile(r'[A-Z_][A-Z0-9_]{0,63}')
REQUEST_LIMIT = 256 * 1024
# A run receives the payload of its event, up to 1 MiB for a flow webhook, then the input of its block
RUN_REQUEST_LIMIT = 4 * 1024 * 1024
SOURCE_LIMIT = 64 * 1024
OUTPUT_LIMIT = 64 * 1024
MAX_NEXT_EVENTS = 10
MAX_TOWER_CALLS = 100
DEFAULT_TIMEOUT = 60
MAX_TIMEOUT = 300


@dataclass(frozen=True)
class Limits:
    memory_bytes: int = 256 * 1024 * 1024
    pids: int = 32
    cpu_ms_per_sec: int = 500
    file_size_mb: int = 16
    open_files: int = 64


@dataclass(frozen=True)
class RunRequest:
    pair: str
    language: str
    source: str
    event: dict
    timeout: int
    env: dict
    tower_token: str | None


@dataclass(frozen=True)
class RunResult:
    status: str
    exit_code: int
    stdout: str
    stderr: str
    truncated: bool
    duration_ms: int
    next: list


class InvalidRequest(Exception):
    pass


class SlotUnavailable(Exception):
    def __init__(self, status_code: int, message: str):
        super().__init__(message)
        self.status_code = status_code


class Slots:
    def __init__(self, maximum: int):
        self.global_slots = threading.BoundedSemaphore(maximum)
        self.busy_pairs: set[str] = set()
        self.guard = threading.Lock()

    def acquire(self, pair: str) -> None:
        with self.guard:
            if pair in self.busy_pairs:
                raise SlotUnavailable(429, f'pair "{pair}" already has a run in progress')
            if not self.global_slots.acquire(blocking=False):
                raise SlotUnavailable(503, f'all {MAX_RUNS} run slots are busy')
            self.busy_pairs.add(pair)

    def release(self, pair: str) -> None:
        with self.guard:
            self.busy_pairs.discard(pair)
            self.global_slots.release()


def parse_run_request(body: dict) -> RunRequest:
    pair = body.get('pair')
    if not isinstance(pair, str) or not PAIR_PATTERN.fullmatch(pair):
        raise InvalidRequest(f'pair must match {PAIR_PATTERN.pattern}, got {pair!r}')

    language = body.get('language', 'python')
    if language not in LANGUAGES:
        raise InvalidRequest(f'language must be one of {sorted(LANGUAGES)}, got {language!r}')

    source = body.get('source')
    if not isinstance(source, str) or not source or len(source.encode()) > SOURCE_LIMIT:
        raise InvalidRequest(f'source must be a non-empty string of at most {SOURCE_LIMIT} bytes')

    event = body.get('event', {})
    if not isinstance(event, dict):
        raise InvalidRequest(f'event must be an object, got {type(event).__name__}')

    timeout = body.get('timeout', DEFAULT_TIMEOUT)
    if not isinstance(timeout, int) or isinstance(timeout, bool) or not 1 <= timeout <= MAX_TIMEOUT:
        raise InvalidRequest(f'timeout must be an integer between 1 and {MAX_TIMEOUT}, got {timeout!r}')

    env = body.get('env', {})
    if not isinstance(env, dict):
        raise InvalidRequest(f'env must be an object, got {type(env).__name__}')
    for name, value in env.items():
        if not ENV_NAME_PATTERN.fullmatch(name) or name.startswith('TOWER_') or not isinstance(value, str):
            raise InvalidRequest(f'env entry {name!r} must be an uppercase name outside TOWER_ with a string value')

    tower_token = body.get('tower_token')
    if tower_token is not None and (not isinstance(tower_token, str) or not tower_token):
        raise InvalidRequest('tower_token must be a non-empty string when given')
    if tower_token is not None and not TOWER_URL:
        raise InvalidRequest('tower_token is given but SANDBOX_TOWER_URL is not set on the sandbox')

    return RunRequest(pair, language, source, event, timeout, env, tower_token)


def ensure_pair_directory(pair: str) -> str:
    directory = os.path.join(PAIRS_ROOT, pair)
    os.makedirs(directory, mode=0o700, exist_ok=True)
    os.chown(directory, JAIL_ID, JAIL_ID)
    return directory


class TowerRelayHandler(BaseHTTPRequestHandler):
    def do_POST(self):
        relay: TowerRelay = self.server.relay
        if self.path != '/mcp':
            return self.answer(404, b'{"error": "only POST /mcp is relayed to Tower"}')
        if not relay.take_call():
            return self.answer(429, f'{{"error": "a run makes {MAX_TOWER_CALLS} calls to Tower at most"}}'.encode())

        length = int(self.headers.get('Content-Length') or 0)
        if length > REQUEST_LIMIT:
            return self.answer(413, b'{"error": "request too large"}')

        forwarded = urllib.request.Request(f'{TOWER_URL}/mcp', data=self.rfile.read(length), method='POST', headers={
            'Content-Type': 'application/json',
            'Accept': 'application/json, text/event-stream',
            'Mcp-Protocol-Version': self.headers.get('Mcp-Protocol-Version', '2025-11-25'),
            'Authorization': f'Bearer {relay.token}',
        })
        try:
            with urllib.request.urlopen(forwarded, timeout=30) as response:
                self.answer(response.status, response.read(OUTPUT_LIMIT * 16))
        except urllib.error.HTTPError as error:
            self.answer(error.code, error.read(OUTPUT_LIMIT))
        except OSError as error:
            self.answer(502, json.dumps({'error': f'Tower is unreachable: {error}'}).encode())

    def answer(self, status_code: int, body: bytes) -> None:
        self.send_response(status_code)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def address_string(self) -> str:
        return 'jail'

    def log_message(self, format: str, *args) -> None:
        pass


class TowerRelay(socketserver.ThreadingMixIn, socketserver.UnixStreamServer):
    daemon_threads = True

    def __init__(self, path: str, token: str):
        super().__init__(path, TowerRelayHandler)
        self.relay = self
        self.token = token
        self.calls = 0
        self.guard = threading.Lock()
        os.chmod(path, 0o666)
        threading.Thread(target=self.serve_forever, daemon=True).start()

    def take_call(self) -> bool:
        with self.guard:
            self.calls += 1
            return self.calls <= MAX_TOWER_CALLS


def jail_command(request: RunRequest, pair_directory: str, job_directory: str, log_path: str, relayed: bool, limits: Limits) -> list[str]:
    environment = {
        'PATH': '/usr/local/bin:/usr/bin:/bin',
        'HOME': '/data',
        'PYTHONPATH': '/usr/local/lib/tower',
        'PYTHONDONTWRITEBYTECODE': '1',
        'TOWER_NEXT_FILE': '/out/next.json',
        'TOWER_TIMEOUT': str(request.timeout),
        **({'TOWER_SOCKET': '/run/tower.sock'} if relayed else {}),
        **request.env,
    }
    source_file, entry = LANGUAGES[request.language]

    return [
        'nsjail', '--mode', 'o',
        '--log', log_path,
        '--hostname', 'sandbox',
        '--user', f'1000:{JAIL_ID}',
        '--group', f'1000:{JAIL_ID}',
        '--time_limit', str(request.timeout),
        '--rlimit_as', 'hard',
        '--rlimit_fsize', str(limits.file_size_mb),
        '--rlimit_nofile', str(limits.open_files),
        '--use_cgroupv2', '--cgroupv2_mount', '/sys/fs/cgroup',
        '--cgroup_mem_max', str(limits.memory_bytes),
        '--cgroup_mem_swap_max', '0',
        '--cgroup_pids_max', str(limits.pids),
        '--cgroup_cpu_ms_per_sec', str(limits.cpu_ms_per_sec),
        # Runs share the container's network namespace: the firewall of entrypoint.sh decides what they reach.
        '--disable_clone_newnet',
        '--cwd', '/data',
        '--bindmount_ro', '/usr',
        '--symlink', '/usr/bin:/bin',
        '--symlink', '/usr/lib:/lib',
        '--symlink', '/usr/lib64:/lib64',
        '--bindmount_ro', '/etc/ssl',
        '--bindmount_ro', '/etc/resolv.conf',
        '--bindmount_ro', '/etc/hosts',
        '--bindmount_ro', '/etc/nsswitch.conf',
        '--bindmount', '/dev/null',
        '--bindmount_ro', '/dev/urandom',
        '--bindmount_ro', '/dev/zero',
        '--tmpfsmount', '/tmp',
        '--bindmount', f'{pair_directory}:/data',
        '--bindmount_ro', f'{job_directory}/{source_file}:/job/{source_file}',
        '--bindmount', f'{job_directory}/out:/out',
        *(['--bindmount', f'{job_directory}/tower.sock:/run/tower.sock'] if relayed else []),
        *[argument for name, value in environment.items() for argument in ('--env', f'{name}={value}')],
        '--', *entry,
    ]


def read_bounded(path: str) -> tuple[str, bool]:
    if not os.path.exists(path):
        return '', False
    with open(path, 'rb') as file:
        content = file.read(OUTPUT_LIMIT + 1)
    return content[:OUTPUT_LIMIT].decode(errors='replace'), len(content) > OUTPUT_LIMIT


def read_next_events(path: str) -> tuple[list, str]:
    content, truncated = read_bounded(path)
    if not content:
        return [], ''
    try:
        events = json.loads(content) if not truncated else None
    except json.JSONDecodeError:
        events = None
    if not isinstance(events, list) or not all(isinstance(event, dict) and isinstance(event.get('type'), str) and isinstance(event.get('payload', {}), dict) for event in events):
        return [], 'next events ignored: expected a JSON list of {"type": str, "payload": object}'
    if len(events) > MAX_NEXT_EVENTS:
        return events[:MAX_NEXT_EVENTS], f'next events beyond {MAX_NEXT_EVENTS} ignored'
    return events, ''


def run_status(exit_code: int, jail_log: str) -> str:
    if exit_code == 0:
        return 'succeeded'
    if 'time limit' in jail_log:
        return 'timeout'
    if exit_code > 128:
        return 'killed'
    return 'failed'


def write_job_file(path: str, content: str, mode: int) -> None:
    with open(path, 'w') as file:
        file.write(content)
    os.chmod(path, mode)


def run(request: RunRequest, limits: Limits = Limits()) -> RunResult:
    pair_directory = ensure_pair_directory(request.pair)

    with tempfile.TemporaryDirectory(dir=JOBS_ROOT) as job_directory:
        os.chmod(job_directory, 0o755)
        source_file, _ = LANGUAGES[request.language]
        write_job_file(os.path.join(job_directory, source_file), request.source, 0o444)
        out_directory = os.path.join(job_directory, 'out')
        os.mkdir(out_directory, 0o700)
        os.chown(out_directory, JAIL_ID, JAIL_ID)

        relay = TowerRelay(os.path.join(job_directory, 'tower.sock'), request.tower_token) if request.tower_token else None
        stdout_path = os.path.join(job_directory, 'stdout')
        stderr_path = os.path.join(job_directory, 'stderr')
        log_path = os.path.join(job_directory, 'nsjail.log')
        command = jail_command(request, pair_directory, job_directory, log_path, relay is not None, limits)

        started = time.monotonic()
        try:
            # Outputs go to files, so that a run printing gigabytes is bounded by its RLIMIT_FSIZE, not by our memory.
            with open(stdout_path, 'wb') as stdout, open(stderr_path, 'wb') as stderr:
                completed = subprocess.run(command, input=json.dumps(request.event).encode(), stdout=stdout, stderr=stderr, timeout=request.timeout + 10)
        finally:
            if relay:
                relay.shutdown()
                relay.server_close()
        duration_ms = int((time.monotonic() - started) * 1000)

        stdout_text, stdout_truncated = read_bounded(stdout_path)
        stderr_text, stderr_truncated = read_bounded(stderr_path)
        next_events, next_warning = read_next_events(os.path.join(out_directory, 'next.json'))
        with open(log_path, errors='replace') as log:
            jail_log = log.read()

    status = run_status(completed.returncode, jail_log)
    if status != 'succeeded':
        log_event('run ended', pair=request.pair, status=status, exit_code=completed.returncode, jail_log=jail_log[-2000:])
    if next_warning:
        stderr_text = f'{stderr_text}\n{next_warning}'.lstrip('\n')

    return RunResult(
        status,
        completed.returncode,
        stdout_text,
        stderr_text,
        stdout_truncated or stderr_truncated,
        duration_ms,
        next_events if status == 'succeeded' else [],
    )


def log_event(message: str, **context) -> None:
    print(json.dumps({'message': message, **context}), file=sys.stderr, flush=True)


slots = Slots(MAX_RUNS)


class SandboxHandler(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path != '/health':
            return self.answer(404, {'error': f'no route GET {self.path}'})
        self.answer(200, {'status': 'ok'})

    def do_POST(self):
        if self.path != '/runs':
            return self.answer(404, {'error': f'no route POST {self.path}'})
        if not self.is_authorized():
            return self.answer(401, {'error': 'missing or invalid bearer token'})

        length = int(self.headers.get('Content-Length') or 0)
        if length > RUN_REQUEST_LIMIT:
            return self.answer(413, {'error': f'body of {length} bytes exceeds {RUN_REQUEST_LIMIT}'})

        try:
            request = parse_run_request(json.loads(self.rfile.read(length) or b'{}'))
            slots.acquire(request.pair)
        except (InvalidRequest, json.JSONDecodeError, AttributeError) as error:
            return self.answer(422, {'error': str(error)})
        except SlotUnavailable as error:
            return self.answer(error.status_code, {'error': str(error)})

        try:
            result = run(request)
        finally:
            slots.release(request.pair)
        self.answer(200, result.__dict__)

    def is_authorized(self) -> bool:
        expected = f'Bearer {TOKEN}'.encode()
        given = self.headers.get('Authorization', '').encode()
        return hmac.compare_digest(given, expected)

    def answer(self, status_code: int, payload: dict) -> None:
        body = json.dumps(payload).encode()
        self.send_response(status_code)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def address_string(self) -> str:
        return 'unix'

    def log_message(self, format: str, *args) -> None:
        log_event('request', line=format % args)


class SandboxServer(socketserver.ThreadingMixIn, socketserver.UnixStreamServer):
    daemon_threads = True


if __name__ == '__main__':
    if os.path.exists(SOCKET_PATH):
        os.unlink(SOCKET_PATH)
    server = SandboxServer(SOCKET_PATH, SandboxHandler)
    # Only php-fpm and the queue worker mount this volume, as www-data : the bearer token still guards every call.
    os.chmod(SOCKET_PATH, 0o666)
    log_event('listening', socket=SOCKET_PATH, max_runs=MAX_RUNS, tower=TOWER_URL or None)
    server.serve_forever()
