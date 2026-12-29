import { reportApi, type ApiResult } from './clients'
import { mondayOf, type WeeklyQuery } from '@/utils/weeklyLinks'

export interface WeeklyConfession {
  postId: string
  nickname: string
  title: string
  excerpt: string
}

export interface WeeklyRecap extends WeeklyQuery {
  publishedAtUtc: string | null
  previousWeek: string | null
  nextWeek: string | null
  total: number
  pageSize: number
  items: WeeklyConfession[]
}

export interface MyWeeklyResults {
  week: string
  hits: number
  misses: number
}

const endpoint = '/report/arena/weekly'
const count = (n: number) => Number.isSafeInteger(n) && n >= 0
const monday = (value: unknown): value is string => typeof value === 'string' && mondayOf(value) === value

function matches(report: WeeklyRecap, request: WeeklyQuery) {
  if (request.week !== null && report.week !== request.week) return false
  if (report.page !== request.page || report.pageSize !== 12 || !count(report.total) || !Array.isArray(report.items)) return false
  if (report.week === null)
    return report.total === 0 && report.items.length === 0 && report.publishedAtUtc === null &&
      report.previousWeek === null && report.nextWeek === null
  if (!monday(report.week) || typeof report.publishedAtUtc !== 'string' || !Number.isFinite(Date.parse(report.publishedAtUtc))) return false
  if (report.previousWeek !== null && (!monday(report.previousWeek) || report.previousWeek >= report.week)) return false
  if (report.nextWeek !== null && (!monday(report.nextWeek) || report.nextWeek <= report.week)) return false
  const remaining = Math.max(0, report.total - (request.page - 1) * report.pageSize)
  return report.items.length === Math.min(remaining, report.pageSize) && report.items.every(item =>
    typeof item.postId === 'string' && /^[A-Za-z0-9_-]+$/.test(item.postId) &&
    typeof item.nickname === 'string' && typeof item.title === 'string' && typeof item.excerpt === 'string')
}

async function read<T>(path: string, params: Record<string, string | number>, valid: (result: T) => boolean): Promise<ApiResult<T>> {
  try {
    const { data } = await reportApi.get<ApiResult<T>>(path, { params })
    if (data.success && data.data && valid(data.data)) return { success: true, data: data.data }
  } catch (error) {
    const status = (error as { response?: { status?: number } })?.response?.status
    if (status === 404) return { success: false, code: 'UNAVAILABLE' }
    if (status === 400) return { success: false, code: 'INVALID' }
    if (status === 401 || status === 403) return { success: false, code: 'FORBIDDEN' }
  }
  return { success: false, code: 'FAILED' }
}

export function weeklyRecap(request: WeeklyQuery) {
  const { week, page } = request
  return read<WeeklyRecap>(endpoint, week === null ? {} : { week, page }, result => matches(result, request))
}

export function myWeeklyResults(week: string) {
  return read<MyWeeklyResults>(endpoint + '/me', { week },
    result => result.week === week && count(result.hits) && count(result.misses))
}
