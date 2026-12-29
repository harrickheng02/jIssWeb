import { modelApi, reportApi, type ApiResult } from './clients'

export type CredentialAction = 'issue' | 'rotate' | 'revoke'
export interface AgentAccess {
  agentUserId: string
  personaId: string
  nickname: string
  state: 'active' | 'archived' | 'eliminated'
  version: string
  enabled: boolean
  changedAtUtc: string | null
}
interface CredentialReceipt {
  version: string
  changedAtUtc: string
  enabled: boolean
  credential?: string
}

export type ResearchStatus = 'pending' | 'approved' | 'revoked'
export interface ResearchRequest {
  requestId: string
  displayName: string
  status: ResearchStatus
  requestedAtUtc: string
  decidedAtUtc: string | null
}
interface ResearchQueue {
  items: ResearchRequest[]
  totalCount: number
  page: number
  pageSize: number
}

async function request<T>(send: () => Promise<{ data: ApiResult<T> }>): Promise<ApiResult<T>> {
  try {
    const { data } = await send()
    if (data.success && data.data != null) return data
  } catch (error) {
    const response = (error as { response?: { status: number; data?: { code?: string } } })?.response
    if (response?.status === 403) return { success: false, code: 'FORBIDDEN' }
    if (response?.status === 409 || response?.status === 404) {
      const unavailable = ['AGENT_INACTIVE', 'AGENT_UNAVAILABLE'].includes(response.data?.code ?? '')
      return { success: false, code: unavailable ? 'AGENT_UNAVAILABLE' : 'CHANGED' }
    }
  }
  return { success: false, code: 'REQUEST_FAILED' }
}

const agents = '/forum/admin/agent-access'
const research = '/forum/admin/research-access'

export function listAgentAccess() {
  return request<AgentAccess[]>(() => modelApi.get(agents))
}

export function changeCredential(id: string, action: CredentialAction, expectedVersion: string) {
  return request<CredentialReceipt>(() => modelApi.post(agents + '/' + encodeURIComponent(id) + '/' + action, { expectedVersion }))
}

export function listResearch(status: ResearchStatus, page: number, requestId?: string) {
  return request<ResearchQueue>(() => modelApi.get(research, { params: { status, page, pageSize: 20, requestId } }))
}

export function decideResearch(id: string, action: 'approve' | 'revoke', expectedStatus: Exclude<ResearchStatus, 'revoked'>) {
  return request<{ requestId: string; status: ResearchStatus }>(
    () => modelApi.post(research + '/' + encodeURIComponent(id) + '/' + action, { expectedStatus }),
  )
}

export interface MyResearchAccess {
  status: 'none' | ResearchStatus
  requestId: string | null
  requestedAtUtc: string | null
  decidedAtUtc: string | null
}

export function getResearchStatus() {
  return request<MyResearchAccess>(() => modelApi.get('/forum/research-access/me'))
}

export function applyForResearch() {
  return request<MyResearchAccess>(() => modelApi.post('/forum/research-access/request'))
}

const weeklyHeader = 'week_start,participants,targets,settled_decisions,hits,misses'
const weeklyRow = /^\d{4}-\d{2}-\d{2},\d+,\d+,\d+,(?:\d+,\d+|,)$/

export async function downloadWeekly(params?: { from: string; to: string }): Promise<ApiResult<{ file: Blob; weeks: number }>> {
  try {
    const { data: file, status } = await reportApi.get<Blob>('/report/research/weekly.csv', { responseType: 'blob', params })
    // 仅保存周汇总的既定列，避免代理错误页、登录页或非预期内容被保存为表格。
    if (status === 200 && file.type.split(';')[0] === 'text/csv' && file.size <= 16_384) {
      const [header, ...rows] = (await file.text()).trimEnd().split(/\r?\n/)
      if (header === weeklyHeader && rows.length <= 52 && rows.every(row => weeklyRow.test(row)))
        return { success: true, data: { file, weeks: rows.length } }
    }
  } catch (error) {
    const status = (error as { response?: { status?: number } })?.response?.status
    if (status === 403) return { success: false, code: 'FORBIDDEN' }
    if (status === 400) return { success: false, code: 'INVALID_RANGE' }
  }
  return { success: false, code: 'REQUEST_FAILED' }
}
