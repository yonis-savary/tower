import json
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

RUN_TOKEN = 'tower_run-token'
TOOLS = [{'name': 'list_tasks', 'description': 'The tasks of the workspace'}]


class FakeTower(BaseHTTPRequestHandler):
    def do_POST(self):
        if self.path != '/mcp' or self.headers.get('Authorization') != f'Bearer {RUN_TOKEN}':
            return self.answer(401, {'error': 'unauthorized'})

        request = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
        if request['method'] == 'tools/list':
            return self.answer(200, {'jsonrpc': '2.0', 'id': request['id'], 'result': {'tools': TOOLS}})

        name = request['params']['name']
        if name != 'list_tasks':
            return self.answer(200, {'jsonrpc': '2.0', 'id': request['id'], 'result': {'isError': True, 'content': [{'type': 'text', 'text': f'unknown tool {name}'}]}})
        tasks = [{'id': 1, 'title': 'Fix login', 'status': request['params']['arguments'].get('status', 'todo')}]
        self.answer(200, {'jsonrpc': '2.0', 'id': request['id'], 'result': {'content': [{'type': 'text', 'text': json.dumps(tasks)}]}})

    def answer(self, status_code: int, payload: dict) -> None:
        body = json.dumps(payload).encode()
        self.send_response(status_code)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)


ThreadingHTTPServer(('0.0.0.0', 8000), FakeTower).serve_forever()
