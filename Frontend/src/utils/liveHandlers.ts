export type LiveHandlerLanguage = 'json' | 'python'

export type LastRun = { id: number; status: string; created_at: string } | null

export const RUN_SEVERITY: Record<string, string> = {
  succeeded: 'success',
  failed: 'danger',
  timeout: 'warn',
  killed: 'danger',
  unavailable: 'secondary',
}

export const RUN_STATUSES = Object.keys(RUN_SEVERITY)

export const STARTERS: Record<LiveHandlerLanguage, string> = {
  json: `{
    "pr.pipeline.failed": {
        "run": ["echo Pipeline failed on {payload.branch}"],
        "response": { "branch": "{payload.branch}", "said": "{stdout}" },
        "next": { "type": "pipeline.reported", "payload": { "branch": "{payload.branch}" } }
    }
}
`,
  python: `from tower import tower

event = tower.message["event"]
payload = tower.message["payload"]

open_tasks = [task for task in tower.call("list_tasks") if task["status"] == "todo"]
print(f"{event}: {len(open_tasks)} tasks to do")

if tower.config.get("announce"):
    tower.emit("report.ready", {"todo": len(open_tasks)})
`,
}

export function parseListen(value: string): string[] {
  return value.split(/[\s,]+/).filter(Boolean)
}

export function exampleTypeOf(listen: string[]): string {
  const pattern = listen[0] ?? '*'
  return pattern === '*' ? 'example' : pattern.replace(/\*/g, 'example').replace(/\?/g, 'x')
}
