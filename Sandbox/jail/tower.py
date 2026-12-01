import functools
import http.client
import json
import os
import socket
import sys

PROTOCOL_VERSION = '2025-11-25'


class TowerError(Exception):
    pass


class _RelayConnection(http.client.HTTPConnection):
    def __init__(self, path: str, timeout: float):
        super().__init__('tower', timeout=timeout)
        self.path = path

    def connect(self):
        self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
        self.sock.settimeout(self.timeout)
        self.sock.connect(self.path)


class Tower:
    def __init__(self, socket_path: str | None, next_file: str | None):
        self.socket_path = socket_path
        self.next_file = next_file
        self.request_id = 0

    @functools.cached_property
    def message(self) -> dict:
        return json.load(sys.stdin)

    @property
    def config(self) -> dict:
        return self.message.get('config') or {}

    def call(self, tool: str, **arguments):
        result = self._rpc('tools/call', {'name': tool, 'arguments': arguments})
        texts = [part.get('text', '') for part in result.get('content', []) if part.get('type') == 'text']
        if result.get('isError'):
            raise TowerError(f'{tool}: {" ".join(texts) or "failed"}')
        if len(texts) != 1:
            return result.get('content', [])
        try:
            return json.loads(texts[0])
        except json.JSONDecodeError:
            return texts[0]

    def tools(self) -> list[dict]:
        return [{'name': tool['name'], 'description': tool.get('description', '')} for tool in self._rpc('tools/list', {})['tools']]

    def emit(self, type: str, payload: dict | None = None) -> None:
        if not self.next_file:
            raise TowerError('this run cannot emit next events')
        events = []
        if os.path.exists(self.next_file):
            with open(self.next_file) as file:
                events = json.load(file)
        events.append({'type': type, 'payload': payload or {}})
        with open(self.next_file, 'w') as file:
            json.dump(events, file)

    def _rpc(self, method: str, params: dict) -> dict:
        if not self.socket_path:
            raise TowerError('this run has no access to Tower')

        self.request_id += 1
        body = json.dumps({'jsonrpc': '2.0', 'id': self.request_id, 'method': method, 'params': params})
        connection = _RelayConnection(self.socket_path, timeout=30)
        try:
            connection.request('POST', '/mcp', body=body, headers={'Content-Type': 'application/json', 'Mcp-Protocol-Version': PROTOCOL_VERSION})
            response = connection.getresponse()
            content = response.read()
        finally:
            connection.close()

        try:
            answer = json.loads(content)
        except json.JSONDecodeError:
            raise TowerError(f'{method}: Tower answered {response.status} {content[:200]!r}') from None
        if response.status != 200 or 'error' in answer:
            error = answer.get('error')
            raise TowerError(f'{method}: {error.get("message") if isinstance(error, dict) else error or response.status}')
        return answer['result']


tower = Tower(os.environ.get('TOWER_SOCKET'), os.environ.get('TOWER_NEXT_FILE'))
