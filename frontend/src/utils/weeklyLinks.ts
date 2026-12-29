import type { LocationQuery } from 'vue-router'

export interface WeeklyQuery {
  week: string | null
  page: number
}

// 参数是上海日历日期。仅用 UTC 做日期运算，避免浏览器当地夏令时造成偏移。
export function mondayOf(date: string): string | null {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(date) || date.startsWith('0000')) return null
  const instant = new Date(date + 'T00:00:00Z')
  if (!Number.isFinite(instant.getTime()) || instant.toISOString().slice(0, 10) !== date) return null
  instant.setUTCDate(instant.getUTCDate() - (instant.getUTCDay() + 6) % 7)
  return instant.toISOString().slice(0, 10)
}

export function readWeeklyQuery(query: LocationQuery): WeeklyQuery | null {
  const keys = Object.keys(query)
  if (keys.length === 0) return { week: null, page: 1 }
  if (keys.some(k => k !== 'week' && k !== 'page')) return null
  const { week, page = '1' } = query
  if (typeof week !== 'string' || mondayOf(week) !== week) return null
  if (typeof page !== 'string' || !/^[1-9]\d*$/.test(page) || Number(page) > Math.floor(2147483647 / 12)) return null
  return { week, page: Number(page) }
}

export function weeklyLocation(week: string, page = 1) {
  return { path: '/arena/weekly', query: page === 1 ? { week } : { week, page: String(page) } }
}

export function weeklySource(week: string, page: number) {
  return { from: 'arena-weekly', ...weeklyLocation(week, page).query }
}

// 登录和帖子详情只接受站内固定目标与校验过的日期、页码，不使用任意跳转地址。
export function weeklyReturnLocation(query: LocationQuery) {
  const { from, ...rest } = query
  if (from !== 'arena-weekly') return null
  const request = readWeeklyQuery(rest)
  return request?.week ? weeklyLocation(request.week, request.page) : null
}
