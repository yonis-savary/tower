import { client } from '../client/client.gen'

export type GitHubIntegration = {
  owner: string
  account: string
  last_synced_at: string | null
  last_error: string | null
}

type GitHubInput = { owner: string; token?: string }

// TODO(github-integration): the generated client comes from the PHP document and the C# one cannot be generated yet
// (duplicate operationId of /api/flow-hooks); these routes move to sdk.gen.ts once it is
type Refusals = { default: { error?: string } }

export const getGitHubIntegration = () => client.get<{ 200: GitHubIntegration }, Refusals>({ url: '/api/integrations/github' })
export const saveGitHubIntegration = (body: GitHubInput) =>
  client.put<{ 200: GitHubIntegration }, Refusals>({ url: '/api/integrations/github', body, headers: { 'Content-Type': 'application/json' } })
export const syncGitHubIntegration = () => client.post<{ 200: GitHubIntegration }, Refusals>({ url: '/api/integrations/github/sync' })
export const deleteGitHubIntegration = () => client.delete<{ 204: void }, Refusals>({ url: '/api/integrations/github' })
