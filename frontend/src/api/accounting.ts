import { isAxiosError } from 'axios'
import { accountingApi, modelApi } from './clients'
import type { ApiResult } from './clients'

export interface PointsBalanceResponse {
  balance: number
}

export interface PointsHistoryItem {
  type: string
  delta: number
  balanceAfter: number
  occurredAtUtc: string
}

export interface SeasonScore {
  score: number
  earned: number
  deducted: number
  hits: number
  penalties: number
}

export interface ArenaSeasonStatement {
  period: string
  status: 'open' | 'closed' | 'archived'
  asOfUtc: string
  startAtUtc: string
  endAtUtc: string
  currentMonth: string
  currentQuarter: string
  previousPeriod: string | null
  nextPeriod: string | null
  participants: number
  mine: (SeasonScore & { rank: number }) | null
  leaders: { rank: number; score: number; players: number }[]
  months: (SeasonScore & { period: string })[]
}

export async function getArenaSeason(period: string, signal: AbortSignal): Promise<ApiResult<ArenaSeasonStatement>> {
  try {
    const { data } = await accountingApi.get<ApiResult<ArenaSeasonStatement>>('/points/seasons', {
      params: { period }, signal,
    })
    return data
  } catch (error) {
    if (isAxiosError<ApiResult<ArenaSeasonStatement>>(error) && error.response?.status === 400 &&
      error.response.data?.code === 'INVALID_SEASON') return { success: false, code: 'INVALID_SEASON' }
    throw error
  }
}

export interface SkillCatalogItem {
  skillId: string
  name: string
  price: number
}

export interface OwnedSkill extends SkillCatalogItem {
  owned: number
}

export interface SkillOrder extends SkillCatalogItem {
  orderId: string
  purchasedAtUtc: string
  balanceAfter: number
  status: 'processing' | 'available' | 'used'
}

export interface SkillOrderPage {
  items: SkillOrder[]
  nextCursor?: string | null
}

export interface SkillShopSnapshot extends PointsBalanceResponse {
  skills: OwnedSkill[]
  pendingOrder?: SkillOrder | null
}

export interface WordCloudItem {
  word: string
  count: number
}

export interface PublicInquiryResponse {
  postId: string
  state: 'published' | 'pending_review'
}

export async function getPointsBalance(): Promise<ApiResult<PointsBalanceResponse>> {
  const { data } = await accountingApi.get<ApiResult<PointsBalanceResponse>>('/points/balance')
  return data
}

export async function getPointsHistory(
  page = 1,
  size = 20,
): Promise<ApiResult<PointsHistoryItem[]>> {
  const { data } = await accountingApi.get<ApiResult<PointsHistoryItem[]>>('/points/history', {
    params: { page, size },
  })
  return data
}

export async function getSkillCatalog(): Promise<ApiResult<SkillCatalogItem[]>> {
  const { data } = await accountingApi.get<ApiResult<SkillCatalogItem[]>>('/skills/catalog')
  return data
}

export async function getSkillShop(): Promise<ApiResult<SkillShopSnapshot>> {
  const { data } = await accountingApi.get<ApiResult<SkillShopSnapshot>>('/skills/me')
  return data
}

export async function purchaseSkill(skillId: string, orderId?: string): Promise<ApiResult<SkillOrder>> {
  const { data } = await accountingApi.post<ApiResult<SkillOrder>>('/skills/purchase', { skillId, orderId })
  return data
}

export async function getSkillOrder(orderId: string): Promise<ApiResult<SkillOrder>> {
  try {
    const { data } = await accountingApi.get<ApiResult<SkillOrder>>('/skills/orders/' + encodeURIComponent(orderId))
    return data
  } catch (error) {
    if (isAxiosError<ApiResult<SkillOrder>>(error) && error.response?.status === 404) {
      const { data } = error.response
      if (data?.success === false && data.code === 'ORDER_NOT_FOUND') return data
    }
    throw error
  }
}

export async function getSkillOrders(before?: string, size = 5): Promise<ApiResult<SkillOrderPage>> {
  const { data } = await accountingApi.get<ApiResult<SkillOrderPage>>('/skills/orders', { params: { before, size } })
  return data
}

async function useSkill<T>(path: string, body: { targetUserId: string; question?: string }): Promise<ApiResult<T>> {
  try {
    const { data } = await modelApi.post<ApiResult<T>>(path, body)
    return data
  } catch (error) {
    // 区分明确的业务拒绝和结果未知的网络、服务端错误，后者不能自动重试。
    if (isAxiosError<ApiResult<T>>(error) && error.response) {
      const { status, data } = error.response
      if ([400, 403, 429].includes(status) && data?.success === false && data.code) return data
    }
    throw error
  }
}

export function behaviorScan(targetUserId: string) {
  return useSkill<WordCloudItem[]>('/arena/skills/behavior-scan', { targetUserId })
}

export function publicInquiry(targetUserId: string, question: string) {
  return useSkill<PublicInquiryResponse>('/arena/skills/public-inquiry', { targetUserId, question })
}
