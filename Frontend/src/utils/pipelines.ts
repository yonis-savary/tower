export type PipelineDisplay = { tone: 'success' | 'failed' | 'running'; icon: string | null }

const NONE: PipelineDisplay = { tone: 'running', icon: null }

const PIPELINES: Record<string, PipelineDisplay> = {
  success: { tone: 'success', icon: 'pi pi-check' },
  failed: { tone: 'failed', icon: 'pi pi-times' },
  running: { tone: 'running', icon: 'pi pi-sync' },
  pending: { tone: 'running', icon: 'pi pi-clock' },
  none: NONE,
}

export function pipelineDisplay(status: string): PipelineDisplay {
  return PIPELINES[status] ?? NONE
}
