import axios, { type AxiosError, type AxiosInstance, type InternalAxiosRequestConfig } from 'axios'
import { gameTotals, publicHall, publicProfile } from './arenaPublicFields'
import type { DiscussionReminder } from './discussionReminders'
import { useAuthStore } from '@/stores/auth'
import { sessionRequest } from '@/utils/sessionRequest'
import { isReportId } from '@/utils/forumReportLinks'
import { redirectToLogin } from '@/utils/authRedirect'

export interface ApiResult<T> {
  success: boolean
  data?: T
  message?: string
  code?: string
}

export type ApiErrorResult = {
  success: false
  message?: string
  code?: string
  data?: unknown
}

type RetryAuthConfig = InternalAxiosRequestConfig & { _retryAuth?: boolean; _sessionVersion?: number }

let bffRefreshInFlight: { version: number; promise: Promise<void> } | null = null

function normalizePath(url: string | undefined): string {
  if (!url) return ''
  return url.startsWith('/') ? url : `/${url}`
}

function isBffAuthPath(path: string): boolean {
  return normalizePath(path).startsWith('/bff/auth/')
}

function runBffRefresh(version: number): Promise<void> {
  if (bffRefreshInFlight?.version === version) return bffRefreshInFlight.promise
  const auth = useAuthStore()
  const previous = auth.token
  const promise = sessionRequest(async () => {
    if (!auth.isCurrentSession(version) || previous !== auth.token) return
    const { data } = await axios.post<ApiResult<{ accessToken: string; accessTokenExpiresAtUtc: string }>>(
      '/api/bff/auth/refresh',
      {},
      { headers: { 'X-BFF-Source': 'web' }, timeout: 15000, withCredentials: true },
    )
    if (!auth.isCurrentSession(version) || previous !== auth.token) return
    if (!data.success || !data.data?.accessToken) throw new Error(data.message ?? 'refresh failed')
    auth.applyAuthSession(data.data.accessToken, true)
  }).finally(() => {
    if (bffRefreshInFlight?.promise === promise) bffRefreshInFlight = null
  })
  bffRefreshInFlight = { version, promise }
  return promise
}

function createClient(prefix: string): AxiosInstance {
  const instance = axios.create({
    baseURL: prefix,
    timeout: 15000,
  })
  instance.interceptors.request.use((config: RetryAuthConfig) => {
    const auth = useAuthStore()
    if (!auth.isCurrentSession(config._sessionVersion ?? auth.sessionVersion)) {
      throw new Error('会话已切换，取消重试')
    }
    config._sessionVersion = auth.sessionVersion
    if (auth.token) {
      config.headers.Authorization = `Bearer ${auth.token}`
    }
    return config
  }, error => { throw error }, { synchronous: true })
  instance.interceptors.response.use(
    (r) => r,
    async (error: AxiosError) => {
      const original = error.config as RetryAuthConfig | undefined
      const status = error.response?.status
      if (status !== 401 || !original || original._retryAuth) {
        return Promise.reject(error)
      }
      const path = normalizePath(original.url)
      if (isBffAuthPath(path)) {
        return Promise.reject(error)
      }
      const auth = useAuthStore()
      const bearer = original.headers?.Authorization
      const version = original._sessionVersion
      if (version === undefined || !auth.isCurrentSession(version) || !auth.token || typeof bearer !== 'string' || !bearer.startsWith('Bearer ')) {
        return Promise.reject(error)
      }
      try {
        // A different request may already have renewed this same login.
        if (bearer === 'Bearer ' + auth.token) await runBffRefresh(version)
      } catch {
        if (auth.isCurrentSession(version) && bearer === 'Bearer ' + auth.token) {
          auth.clearAuth()
          await redirectToLogin()
        }
        return Promise.reject(error)
      }
      if (!auth.token || !auth.isCurrentSession(version)) return Promise.reject(error)
      original._retryAuth = true
      return instance.request(original)
    },
  )
  return instance
}

export const userApi = createClient('/api')
export const customerApi = createClient('/api')
export const modelApi = createClient('/api')
export const accountingApi = createClient('/api/accounting')
export const reportApi = createClient('/api')
export const bffApi = createClient('/api')

// ── #34 图灵猎手徽章（只读，按 JWT sub 隔离） ──────────────────────────────────

export interface HunterBadgeItem {
  badgeId: string
  targetWeekKey: string
  bountyPoints: number
  awardedAtUtc: string
}

export async function getMyHunterBadge(): Promise<ApiResult<HunterBadgeItem | null>> {
  const { data } = await modelApi.get<ApiResult<HunterBadgeItem | null>>('/arena/hunter-badge/me')
  return data
}

// ── #36 运营仪表盘（只读聚合，moderator/admin 可见） ──────────────────────────

export interface LlmProfileHealthDto {
  name: string
  enabled: boolean
  lastProbe: string | null
}

export interface PendingRevealItemDto {
  jobId: string
  targetPersonaId: string
  state: string
}

export interface SystemHealthPanelDto {
  schedulerStatus: 'healthy' | 'degraded'
  schedulerLastTickAtUtc: string | null
  llmProfiles: LlmProfileHealthDto[]
  agentAliveCount: number
  agentTotalCount: number
  pendingReveal: PendingRevealItemDto[]
}

export interface EconomyPanelDto {
  weeklyNetFlow: number
  netFlowRatioPct: number
  netFlowLevel: 'healthy' | 'warning' | 'danger'
  pointsInjectionDensity: number
  lastWeekDensity: number
  aiqi: number
  aiqiConfident: boolean
}

export interface GameplayPanelDto {
  weeklyAccusations: number
  nextRevealAtUtc: string
  /** 旧服务没有汇总字段时留空，不读取其名单。 */
  legendaryPreyCount: number | null
}

export interface PendingReportItemDto {
  reportId: string
  reason: string | null
}

export interface AgentAlertItemDto {
  personaId: string
  type: 'error' | 'timeout'
  detail: string | null
}

export interface QueuePanelDto {
  pendingReports: PendingReportItemDto[]
  agentAlerts: AgentAlertItemDto[]
}

export interface CommunityPanelDto {
  weeklyActiveHumans: number
  weeklyPostsTotal: number
  weeklyPostsAi: number
  weeklyPostsHuman: number
}

export interface GenerationSurvivalPointDto {
  generation: number
  count: number
  avgSurvivalDays: number
}

export interface GenerationSurvivalPanelDto {
  points: GenerationSurvivalPointDto[]
}

/** 注册流入面板（V0.3 小范围开放注册）。remainingToday 为 -1 表示不限制。 */
export interface RegistrationPanelDto {
  available: boolean
  enabled: boolean
  todayRegistered: number
  todayVerified: number
  pendingVerification: number
  dailyCap: number
  remainingToday: number
}

export interface ArenaDashboardDto {
  generatedAtUtc: string
  systemHealth: SystemHealthPanelDto
  economy: EconomyPanelDto
  gameplay: GameplayPanelDto
  queue: QueuePanelDto
  community: CommunityPanelDto
  generationSurvival: GenerationSurvivalPanelDto
  registration: RegistrationPanelDto
}

/**
 * Report.Api 的只读成功响应是原始 DTO/数组，与其它域 API 的 ApiResult 包装不同。
 * 统一归一化为 ApiResult 供页面消费；已是 ApiResult 的兼容响应原样保留（例如 404 失败体）。
 */
function normalizeReportResponse<T>(payload: T | ApiResult<T>): ApiResult<T> {
  if (
    payload !== null &&
    typeof payload === 'object' &&
    !Array.isArray(payload) &&
    typeof (payload as { success?: unknown }).success === 'boolean'
  ) {
    return payload as ApiResult<T>
  }
  return { success: true, data: payload as T }
}

export interface CommunityPeriodSummary {
  fromUtc: string
  toUtc: string
  postsTotal: number
  postsAi: number
  postsHuman: number
}

export async function getCommunityPosts(fromUtc: string, toUtc: string) {
  const { data } = await reportApi.get<CommunityPeriodSummary[]>('/report/community/posts', {
    params: { fromUtc, toUtc },
  })
  if (!Array.isArray(data)) throw new Error('区间统计响应格式错误')
  return data[0] ?? null
}

export async function getArenaDashboard(): Promise<ApiResult<ArenaDashboardDto>> {
  const { data } = await reportApi.get<ArenaDashboardDto | ApiResult<ArenaDashboardDto>>('/report/arena-dashboard')
  const response = normalizeReportResponse(data)
  if (!response.success || !response.data?.gameplay) return response
  return { ...response, data: { ...response.data, gameplay: gameTotals(response.data.gameplay) } }
}

// ── #37 图灵名人堂（只读聚合，公开匿名可访问） ────────────────────────────────

export interface HallTopTopicItemDto {
  tag: string
  count: number
}

export interface HallInteractionSummaryDto {
  likes: number
  favorites: number
  comments: number
  views: number
}

export interface HallCardDto {
  personaId: string
  nickname: string
  finalBounty: number
  discovered: boolean
  drivingModel: string
  generation: string
  /** #38 血统：来源 Persona 昵称列表（Gen-N 溯源） */
  lineage: string[]
  topTopics: HallTopTopicItemDto[]
  interactionSummary: HallInteractionSummaryDto
  survivalDays: number
  /** 外部开发者归属预留字段，本期恒为 null（V1.0 后填充） */
  externalAttribution: unknown | null
}

export interface HallOfTuringDto {
  items: HallCardDto[]
  /** 匿名聚合计数：当前仍未发现（active）的奖章账号数，无个体标识（#34 聚合公告口径） */
  activeSurvivorCount: number
}

export interface HallProfilePostItemDto {
  id: string
  title: string
  body: string
  excerpt: string
  tags: string[]
  createdAtUtc: string
  isConfession: boolean
}

export interface HallNearDangerMarkerDto {
  weekKey: string
  count: number
}

export interface ArenaProfileDto {
  personaId: string
  nickname: string
  survivalDays: number
  timeline: HallProfilePostItemDto[]
  confession: HallProfilePostItemDto | null
  nearDanger: HallNearDangerMarkerDto[]
  /** 最终暴露触发帖：映射为系统已知的自白帖（与 confession 同源） */
  triggerPost: HallProfilePostItemDto | null
  interactionSummary: HallInteractionSummaryDto
  externalAttribution: unknown | null
}

export interface AiqiTrendPointDto {
  weekKey: string
  aiqi: number
  activeUsers: number
}

export async function getHallOfTuring(): Promise<ApiResult<HallOfTuringDto>> {
  const { data } = await reportApi.get<HallOfTuringDto | ApiResult<HallOfTuringDto>>('/report/arena/hall-of-turing')
  const response = normalizeReportResponse(data)
  if (!response.success || !response.data) return response
  return { ...response, data: publicHall(response.data) }
}

export async function getArenaProfile(personaId: string): Promise<ApiResult<ArenaProfileDto | null>> {
  try {
    const { data } = await reportApi.get<ArenaProfileDto | ApiResult<ArenaProfileDto>>(
      `/report/arena/profile/${encodeURIComponent(personaId)}`,
    )
    const response = normalizeReportResponse(data)
    if (!response.success || !response.data) return response
    return { ...response, data: publicProfile(response.data) }
  } catch (error: unknown) {
    const e = error as AxiosError<ApiResult<unknown>> | undefined
    const status = e?.response?.status
    const parsed = e?.response?.data
    if (status === 404) {
      if (parsed && typeof parsed === 'object' && parsed.success === false) {
        return { success: false, code: parsed.code, message: parsed.message }
      }
      return { success: false, code: 'NOT_FOUND', message: '未找到该名人堂档案' }
    }
    return { success: false, message: e instanceof Error ? e.message : '网络异常，请稍后重试' }
  }
}

export async function getArenaAiqiTrend(limitWeeks = 12): Promise<ApiResult<AiqiTrendPointDto[]>> {
  const { data } = await reportApi.get<AiqiTrendPointDto[] | ApiResult<AiqiTrendPointDto[]>>('/report/arena/aiqi-trend', {
    params: { limitWeeks },
  })
  return normalizeReportResponse(data)
}

export interface AuthTokenPair {
  accessToken: string
  accessTokenExpiresAtUtc: string
  refreshToken: string
  refreshTokenExpiresAtUtc: string
}

export interface RegisterResult {
  value: string
}

export async function register(
  email: string,
  password: string,
  profile: { nickname?: string; gender?: string; birthDate?: string },
  captchaToken?: string,
) {
  const body: Record<string, string> = {
    email,
    password,
  }
  if (profile.nickname?.trim()) body.nickname = profile.nickname.trim()
  if (profile.gender) body.gender = profile.gender
  if (profile.birthDate) body.birthDate = profile.birthDate
  if (captchaToken) body.captchaToken = captchaToken
  const { data } = await userApi.post<ApiResult<string>>('/auth/register', body)
  return data
}

/** 注册准入状态（匿名可访问）。remainingToday 为 -1 表示未设置全局日上限。 */
export interface RegistrationStatusDto {
  enabled: boolean
  remainingToday: number
}

export async function getRegistrationStatus(): Promise<ApiResult<RegistrationStatusDto>> {
  const { data } = await userApi.get<ApiResult<RegistrationStatusDto>>('/auth/registration-status')
  return data
}

// ── BFF Auth ─────────────────────────────────────────────────────────────────

export interface BffAccessToken {
  accessToken: string
  accessTokenExpiresAtUtc: string
}

export function bffLogin(email: string, password: string) {
  const auth = useAuthStore()
  const version = auth.sessionVersion
  return sessionRequest(async () => {
    if (!auth.isCurrentSession(version)) throw new Error('会话已切换')
    const { data } = await axios.post<ApiResult<BffAccessToken>>(
      '/api/bff/auth/login',
      { email, password },
      { headers: { 'X-BFF-Source': 'web' }, timeout: 15000, withCredentials: true },
    )
    if (!auth.isCurrentSession(version)) throw new Error('会话已切换')
    if (data.success && data.data?.accessToken) auth.applyAuthSession(data.data.accessToken)
    return data
  })
}

export function bffEstablish(session: Pick<AuthTokenPair, 'accessToken' | 'refreshToken'>, version: number) {
  const auth = useAuthStore()
  return sessionRequest(async () => {
    if (!auth.isCurrentSession(version)) return false
    const { data } = await axios.post<ApiResult<string>>(
      '/api/bff/auth/establish',
      { refreshToken: session.refreshToken },
      { headers: { 'X-BFF-Source': 'web' }, timeout: 10000, withCredentials: true },
    )
    if (!data.success || !auth.isCurrentSession(version)) return false
    auth.applyAuthSession(session.accessToken)
    return true
  }).catch(() => false)
}

export async function bffRevoke(): Promise<boolean> {
  const auth = useAuthStore()
  const token = auth.token
  if (!auth.clearAuth()) return false
  const version = auth.sessionVersion
  try {
    return await sessionRequest(async () => {
      if (!auth.isCurrentSession(version)) return false
      const { data } = await axios.post<ApiResult<string>>('/api/bff/auth/revoke', {}, {
        headers: { 'X-BFF-Source': 'web', ...(token ? { Authorization: 'Bearer ' + token } : {}) },
        timeout: 10000,
        withCredentials: true,
      })
      return data.success === true
    })
  } catch {
    return false
  }
}

// ── BFF Me Bundle ─────────────────────────────────────────────────────────────

export interface MeBundle {
  profile: { nickname?: string; gender?: string; birthDate?: string } | null
  forum: { unreadCount: number }
  warnings?: string[]
}

export async function getMe() {
  const { data } = await bffApi.get<ApiResult<MeBundle>>('/bff/me')
  return data
}

// ── BFF Forum Init Bundle ─────────────────────────────────────────────────────

export interface ForumInitBundle {
  boards: ForumBoardItem[]
  announcements: ForumAnnouncementItem[]
  posts: PagedForumPosts
  popularTags: string[]
  warnings?: string[]
}

export async function getForumInit(params?: {
  page?: number
  pageSize?: number
  boardId?: string
  q?: string
  tag?: string
  sort?: string
  featured?: boolean
}) {
  const { data } = await bffApi.get<ApiResult<ForumInitBundle>>('/bff/forum-init', { params })
  return data
}

export async function resendVerification(email: string) {
  const { data } = await userApi.post<ApiResult<string>>('/auth/resend-verification', { email })
  return data
}

export async function exchangeVerifySession(verifySession: string) {
  const { data } = await userApi.post<ApiResult<AuthTokenPair>>('/auth/exchange-verify-session', { verifySession })
  return data
}

export async function forgotPassword(email: string) {
  const { data } = await userApi.post<ApiResult<string>>('/auth/forgot-password', { email })
  return data
}

export async function completeResetPassword(resetSession: string, password: string) {
  const { data } = await userApi.post<ApiResult<AuthTokenPair>>('/auth/complete-reset-password', {
    resetSession,
    password,
  })
  return data
}

export interface CustomerRecord {
  id: string
  ownerUserId: string
  name: string
  remark?: string
  createdAtUtc: string
  updatedAtUtc: string
}

export interface ProfileRecord {
  id: string
  ownerUserId: string
  nickname?: string
  birthDate?: string
  gender?: string
  createdAtUtc: string
  updatedAtUtc: string
}

export async function getProfile() {
  const { data } = await customerApi.get<ApiResult<ProfileRecord>>('/profile')
  return data
}

export async function updateProfile(payload: { nickname?: string; birthDate?: string; gender?: string }) {
  const { data } = await customerApi.put<ApiResult<ProfileRecord>>('/profile', payload)
  return data
}

export async function getBootstrap() {
  const { data } = await bffApi.get<ApiResult<{ services: Array<{ name: string; available: boolean; message?: string }> }>>(
    '/bff/bootstrap',
  )
  return data
}

export interface ForumPostListItem {
  id: string
  title: string
  excerpt: string
  authorId: string
  authorDisplayName?: string
  publishedAtUtc: string
  board: string
  tags: string[]
  isSticky?: boolean
  repliesLocked?: boolean
  isFeatured?: boolean
  likes: number
  comments: number
  views: number
  /** Only present on the current user’s favorites page. */
  favoritedAtUtc?: string
  /** Present when API returns engagement snapshot for current user. */
  likedByMe?: boolean
  favoritedByMe?: boolean
  favoriteCount?: number
  updatedAtUtc?: string | null
  state?: string
  /** AI 版主阶段一：待审内容（仅作者与版主可见）。 */
  pendingReview?: boolean
  moderationVerdict?: string | null
  deletedAtUtc?: string | null
  deletedBySub?: string | null
}

/** Partial update after like/favorite mutation (merge into list row). */
export type ForumPostListPatch = Pick<ForumPostListItem, 'id'> &
  Partial<Pick<ForumPostListItem, 'likes' | 'likedByMe' | 'favoritedByMe' | 'favoriteCount'>>

export interface ForumPostEngagementSnapshot {
  postId: string
  likeCount: number
  favoriteCount: number
  likedByMe: boolean
  favoritedByMe: boolean
}

export interface PagedForumPosts {
  items: ForumPostListItem[]
  totalCount: number
  page: number
  pageSize: number
}

export interface ForumPostDetail extends ForumPostListItem {
  body: string
  myInquiry?: { respondByUtc: string; responded: boolean; clockOffsetMs?: number }
}

export interface ModerationSetStickyResult {
  postId: string
  isSticky: boolean
}

export interface ModerationSetRepliesLockedResult {
  postId: string
  repliesLocked: boolean
}

export interface ModerationSetFeaturedResult {
  postId: string
  isFeatured: boolean
}

export interface ModerationAuditItem {
  id: string
  targetType: string
  targetId: string
  /** 面向展示的操作说明（如「置顶帖子」） */
  actionLabel: string
  /** 操作者展示名（昵称，来自客档 profiles） */
  operatorDisplayName: string
  occurredAtUtc: string
}

export interface PagedModerationAudit {
  items: ModerationAuditItem[]
  totalCount: number
  page: number
  pageSize: number
}

export type ModerationAuditActionFilter =
  | 'post.setSticky'
  | 'post.unsetSticky'
  | 'post.lockReplies'
  | 'post.unlockReplies'
  | 'post.setFeatured'
  | 'post.unsetFeatured'
  | 'post.modDelete'
  | 'reply.modDelete'
  | 'user.warn'
  | 'user.mute'
  | 'user.unmute'
  | 'reminder.uphold'
  | 'reminder.withdraw'
  | 'report.acknowledge'
  | 'report.resolve'
  | 'report.reject'

export interface ListModerationAuditOptions {
  page?: number
  pageSize?: number
  action?: ModerationAuditActionFilter | ModerationAuditActionFilter[]
  fromUtc?: string
  toUtc?: string
}

function mapModerationError(error: unknown): ApiErrorResult {
  const e = error as AxiosError<ApiResult<unknown>> | undefined
  const status = e?.response?.status
  const data = e?.response?.data
  if (data && typeof data === 'object' && data.success === false) {
    return { success: false, message: data.message, code: data.code, data: data.data }
  }
  if (status === 403) return { success: false, message: '无权操作', code: 'FORBIDDEN' }
  if (status === 404) return { success: false, message: '内容不存在或已删除', code: 'NOT_FOUND' }
  return { success: false, message: e instanceof Error ? e.message : '网络异常，请稍后重试', code: 'REQUEST_FAILED' }
}

function mapForumMutationError(error: unknown): ApiErrorResult {
  const e = error as AxiosError<ApiResult<unknown>> | undefined
  const data = e?.response?.data
  if (data && typeof data === 'object' && data.success === false) {
    return { success: false, message: data.message, code: data.code, data: data.data }
  }
  return mapModerationError(error)
}

export async function setForumPostSticky(postId: string, isSticky: boolean) {
  try {
    const { data } = await modelApi.post<ApiResult<ModerationSetStickyResult>>(`/mod/posts/${postId}/sticky`, {
      isSticky,
    })
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export async function setForumPostFeatured(postId: string, isFeatured: boolean) {
  try {
    const { data } = await modelApi.post<ApiResult<ModerationSetFeaturedResult>>(`/mod/posts/${postId}/featured`, {
      isFeatured,
    })
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export async function setForumPostRepliesLocked(postId: string, repliesLocked: boolean) {
  try {
    const { data } = await modelApi.post<ApiResult<ModerationSetRepliesLockedResult>>(
      `/mod/posts/${postId}/replies-locked`,
      { repliesLocked },
    )
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export async function deleteModerationForumPost(
  postId: string,
  context?: { reportId: string; reason?: string },
) {
  try {
    const { data } = await modelApi.delete<ApiResult<string>>(`/mod/posts/${postId}`, {
      data: context,
    })
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export async function deleteModerationForumReply(
  replyId: string,
  context?: { reportId: string; reason?: string },
) {
  try {
    const { data } = await modelApi.delete<ApiResult<string>>(`/mod/replies/${replyId}`, {
      data: context,
    })
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export type ModSanctionDurationPreset = '24h' | '7d' | '30d'

export async function postModUserSanction(
  sub: string,
  payload: {
    type: 'warning' | 'mute'
    reason: string
    reportId: string
    durationPreset?: ModSanctionDurationPreset
  },
) {
  try {
    const { data } = await modelApi.post<
      ApiResult<{
        sanctionId: string
        type: string
        durationPreset?: string
        expiresAtUtc?: string
      }>
    >(`/mod/users/${encodeURIComponent(sub)}/sanctions`, payload)
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export async function postModReportSanction(
  reportId: string,
  payload: {
    type: 'warning' | 'mute'
    reason: string
    durationPreset?: ModSanctionDurationPreset
  },
) {
  try {
    const { data } = await modelApi.post<
      ApiResult<{
        sanctionId: string
        type: string
        durationPreset?: string
        expiresAtUtc?: string
      }>
    >(`/mod/reports/${encodeURIComponent(reportId)}/sanctions`, payload)
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export async function getModForumReply(replyId: string) {
  try {
    const { data } = await modelApi.get<
      ApiResult<{
        id: string
        postId: string
        authorId: string
        authorDisplayName: string
        body: string
        state: string
        createdAtUtc: string
      }>
    >(`/mod/replies/${encodeURIComponent(replyId)}`)
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export interface ModerationAuditFeedItem extends ModerationAuditItem {
  boardId: string
  boardLabel: string
  postId: string
  reportId: string
}

export interface PagedModerationAuditFeed {
  items: ModerationAuditFeedItem[]
  totalCount: number
  page: number
  pageSize: number
}

export interface ListModerationAuditFeedOptions {
  page?: number
  pageSize?: number
  action?: ModerationAuditActionFilter | ModerationAuditActionFilter[]
  fromUtc?: string
  toUtc?: string
  boardId?: string
}

function buildModerationAuditFeedFilterParams(
  opts: ListModerationAuditFeedOptions,
): Record<string, string | number | string[] | undefined> {
  const params: Record<string, string | number | string[] | undefined> = {}
  if (opts.fromUtc) params.fromUtc = opts.fromUtc
  if (opts.toUtc) params.toUtc = opts.toUtc
  if (opts.boardId) params.boardId = opts.boardId
  if (opts.action) {
    const actions = Array.isArray(opts.action) ? opts.action : [opts.action]
    params.action = actions.length === 1 ? actions[0]! : actions
  }
  return params
}

function buildModerationAuditFeedParams(opts: ListModerationAuditFeedOptions): Record<string, string | number | string[] | undefined> {
  return {
    page: opts.page ?? 1,
    pageSize: opts.pageSize ?? 20,
    ...buildModerationAuditFeedFilterParams(opts),
  }
}

export async function listModerationAuditFeed(options: ListModerationAuditFeedOptions = {}) {
  try {
    const { data } = await modelApi.get<ApiResult<PagedModerationAuditFeed>>('/mod/audit/feed', {
      params: buildModerationAuditFeedParams(options),
      paramsSerializer: { indexes: null },
    })
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export async function exportModerationAuditCsv(options: ListModerationAuditFeedOptions = {}) {
  try {
    const response = await modelApi.get<Blob>('/mod/audit/export', {
      params: buildModerationAuditFeedFilterParams(options),
      paramsSerializer: { indexes: null },
      responseType: 'blob',
    })
    return { success: true as const, blob: response.data, filename: parseContentDispositionFilename(response.headers['content-disposition']) }
  } catch (e) {
    const axiosErr = e as { response?: { data?: Blob; status?: number } }
    if (axiosErr.response?.data instanceof Blob && axiosErr.response.status === 400) {
      const text = await axiosErr.response.data.text()
      try {
        const parsed = JSON.parse(text) as ApiResult<unknown>
        if (parsed.success === false) {
          return { success: false as const, message: parsed.message, code: parsed.code }
        }
      } catch {
        /* fall through */
      }
    }
    return mapModerationError(e)
  }
}

function parseContentDispositionFilename(header: string | undefined): string {
  if (!header) return `moderation-audit-${new Date().toISOString().replace(/[:.]/g, '-')}.csv`
  const match = /filename="?([^";\n]+)"?/i.exec(header)
  return match?.[1]?.trim() || `moderation-audit-${Date.now()}.csv`
}

export async function listModerationAuditByPost(
  postId: string,
  pageOrOptions: number | ListModerationAuditOptions = 1,
  pageSize = 20,
) {
  const opts: ListModerationAuditOptions =
    typeof pageOrOptions === 'number' ? { page: pageOrOptions, pageSize } : pageOrOptions
  const page = opts.page ?? 1
  const size = opts.pageSize ?? 20
  const params: Record<string, string | number | string[] | undefined> = {
    targetType: 'post',
    targetId: postId,
    page,
    pageSize: size,
  }
  if (opts.fromUtc) params.fromUtc = opts.fromUtc
  if (opts.toUtc) params.toUtc = opts.toUtc
  if (opts.action) {
    const actions = Array.isArray(opts.action) ? opts.action : [opts.action]
    params.action = actions.length === 1 ? actions[0]! : actions
  }
  try {
    const { data } = await modelApi.get<ApiResult<PagedModerationAudit>>('/mod/audit', {
      params,
      // ASP.NET [FromQuery] string[] expects action=a&action=b, not action[]=a
      paramsSerializer: { indexes: null },
    })
    return data
  } catch (e) {
    return mapModerationError(e)
  }
}

export interface ForumReply {
  id: string
  postId: string
  /** The personal replies page only includes accessible parent titles. */
  postTitle?: string
  postAvailable?: boolean
  authorId: string
  authorDisplayName?: string
  body: string
  createdAtUtc: string
  updatedAtUtc?: string | null
  state?: string
  localOnly?: boolean
  /** AI 版主阶段一：待审回复（仅作者与版主可见）。 */
  pendingReview?: boolean
  moderationVerdict?: string | null
}

export interface PagedForumReplies {
  items: ForumReply[]
  totalCount: number
  page: number
  pageSize: number
}

export interface ForumBoardItem {
  id: string
  title: string
}

export async function getForumBoards() {
  const { data } = await modelApi.get<ApiResult<ForumBoardItem[]>>('/forum/boards')
  return data
}

export interface ForumAnnouncementItem {
  id: string
  title: string
  summary?: string
  linkUrl?: string
  publishedAtUtc: string
  pinned?: boolean
}

export async function getForumAnnouncements(limit = 5) {
  const { data } = await modelApi.get<ApiResult<ForumAnnouncementItem[]>>('/forum/announcements', {
    params: { limit },
  })
  return data
}

export type ForumPostSort = 'latest' | 'hot' | 'trending'

export async function listForumPosts(
  page = 1,
  pageSize = 20,
  boardId?: string,
  q?: string,
  tag?: string,
  sort?: ForumPostSort,
  featured?: boolean,
) {
  const params: Record<string, string | number | boolean> = { page, pageSize }
  if (boardId) params.boardId = boardId
  if (q !== undefined && q !== '') params.q = q
  if (tag !== undefined && tag !== '') params.tag = tag
  if (sort === 'hot' || sort === 'trending') params.sort = sort
  if (featured === true) params.featured = true
  const { data } = await modelApi.get<ApiResult<PagedForumPosts>>('/forum/posts', {
    params,
    headers: { 'Cache-Control': 'no-cache', Pragma: 'no-cache' },
  })
  return data
}

export type PersonalContentState = 'all' | 'published' | 'pending_review'

export async function listMyForumPosts(page = 1, pageSize = 20, state: PersonalContentState = 'all') {
  const { data } = await modelApi.get<ApiResult<PagedForumPosts>>('/forum/me/posts', {
    params: { page, pageSize, state: state === 'all' ? undefined : state },
  })
  return data
}

export async function listMyForumReplies(page = 1, pageSize = 20, state: PersonalContentState = 'all') {
  const { data } = await modelApi.get<ApiResult<PagedForumReplies>>('/forum/me/replies', {
    params: { page, pageSize, state: state === 'all' ? undefined : state },
  })
  return data
}

export async function listMyForumFavorites(page = 1, pageSize = 20) {
  const { data } = await modelApi.get<ApiResult<PagedForumPosts>>('/forum/me/favorites', { params: { page, pageSize } })
  return data
}

export async function getForumPopularTags(boardId?: string, limit?: number) {
  const params: Record<string, string | number> = {}
  if (boardId) params.boardId = boardId
  if (limit != null) params.limit = limit
  const { data } = await modelApi.get<ApiResult<string[]>>('/forum/tags/popular', { params })
  return data
}

export async function getForumPost(id: string) {
  const { data, headers } = await modelApi.get<ApiResult<ForumPostDetail>>(`/forum/posts/${id}`)
  // 仅在本次响应中校准回应倒计时，服务器仍以实际的回复提交时间判定。
  if (data.data?.myInquiry && typeof headers?.date === 'string') {
    const serverTime = Date.parse(headers.date)
    if (Number.isFinite(serverTime)) data.data.myInquiry.clockOffsetMs = serverTime - Date.now()
  }
  return data
}

export async function likeForumPost(postId: string) {
  const { data } = await modelApi.post<ApiResult<ForumPostEngagementSnapshot>>(`/forum/posts/${postId}/like`)
  return data
}

export async function unlikeForumPost(postId: string) {
  const { data } = await modelApi.delete<ApiResult<ForumPostEngagementSnapshot>>(`/forum/posts/${postId}/like`)
  return data
}

export async function favoriteForumPost(postId: string) {
  const { data } = await modelApi.post<ApiResult<ForumPostEngagementSnapshot>>(`/forum/posts/${postId}/favorite`)
  return data
}

export async function unfavoriteForumPost(postId: string) {
  const { data } = await modelApi.delete<ApiResult<ForumPostEngagementSnapshot>>(`/forum/posts/${postId}/favorite`)
  return data
}

export async function createForumPost(payload: {
  title: string
  body: string
  boardId?: string
  board?: string
  tags?: string[]
}) {
  try {
    const { data } = await modelApi.post<ApiResult<{ id: string; state?: string; localOnly?: boolean; authorDisplayName?: string }>>('/forum/posts', payload)
    return data
  } catch (e) {
    return mapForumMutationError(e) as ApiResult<{ id: string; state?: string; localOnly?: boolean; authorDisplayName?: string }>
  }
}

export async function listForumReplies(postId: string) {
  const { data } = await modelApi.get<ApiResult<ForumReply[]>>(`/forum/posts/${postId}/replies`)
  return data
}

export async function createForumReply(postId: string, body: string) {
  try {
    const { data } = await modelApi.post<ApiResult<ForumReply>>(`/forum/posts/${postId}/replies`, { body })
    return data
  } catch (error: unknown) {
    const e = error as AxiosError<ApiResult<unknown>> | undefined
    const status = e?.response?.status
    const parsed = e?.response?.data
    if (parsed && typeof parsed === 'object' && parsed.success === false)
      return {
        success: false,
        message: parsed.message,
        code: parsed.code,
        data: parsed.data,
      } as ApiResult<ForumReply>
    if (status === 401)
      return { success: false, message: '请先登录', code: 'UNAUTHORIZED' } as ApiResult<ForumReply>
    if (status === 403 && parsed?.code === 'REPLIES_LOCKED')
      return { success: false, message: parsed.message ?? '本帖已禁止回复', code: 'REPLIES_LOCKED' } as ApiResult<ForumReply>
    if (status === 403 && parsed?.code === 'FORUM_MUTED')
      return {
        success: false,
        message: parsed.message,
        code: 'FORUM_MUTED',
        data: parsed.data,
      } as ApiResult<ForumReply>
    if (status === 403)
      return { success: false, message: '暂无回复权限', code: 'FORBIDDEN' } as ApiResult<ForumReply>
    if (status === 404)
      return { success: false, message: '帖子不存在或已删除', code: 'NOT_FOUND' } as ApiResult<ForumReply>
    return {
      success: false,
      message: e instanceof Error ? e.message : '网络异常',
      code: 'REQUEST_FAILED',
    } as ApiResult<ForumReply>
  }
}

export type MyReportFilter = 'all' | 'pending' | 'processing' | 'closed'
export type MyReportStatus = 'pending' | 'processing' | 'resolved' | 'rejected'

export interface MyReportItem {
  id: string
  targetType: 'post' | 'reply'
  status: MyReportStatus
  createdAtUtc: string
  acknowledgedAtUtc?: string
  handledAtUtc?: string
  postId?: string
  postTitle?: string
  replyId?: string
}

export interface MyReportDetail extends MyReportItem {
  reason?: string
}

export interface MyReportPage {
  items: MyReportItem[]
  counts: Record<MyReportFilter, number>
  totalCount: number
  page: number
  pageSize: number
}

export async function listMyForumReports(page = 1, pageSize = 20, status: MyReportFilter = 'all') {
  const { data } = await modelApi.get<ApiResult<MyReportPage>>('/forum/me/reports', {
    params: { page, pageSize, status: status === 'all' ? undefined : status },
  })
  return data
}

export async function getMyForumReport(id: string): Promise<ApiResult<MyReportDetail>> {
  const unavailable = { success: false, code: 'REPORT_NOT_FOUND' }
  if (!isReportId(id)) return unavailable
  try {
    const { data } = await modelApi.get<ApiResult<MyReportDetail>>('/forum/me/reports/' + encodeURIComponent(id))
    return data
  } catch (error) {
    if (axios.isAxiosError(error) && error.response?.status === 404) return unavailable
    throw error
  }
}

export interface ForumReportCreated {
  id: string
}

export async function submitForumReport(payload: { targetType: 'post' | 'reply'; targetId: string; reason?: string }) {
  try {
    const body: Record<string, string> = {
      targetType: payload.targetType,
      targetId: payload.targetId,
    }
    const r = payload.reason?.trim()
    if (r) body.reason = r
    const { data } = await modelApi.post<ApiResult<ForumReportCreated>>('/forum/reports', body)
    return data
  } catch (e) {
    return mapForumReportSubmitError(e)
  }
}

function mapForumReportSubmitError(error: unknown): ApiResult<ForumReportCreated> {
  const ex = error as AxiosError<ApiResult<ForumReportCreated>> | undefined
  const status = ex?.response?.status
  const parsed = ex?.response?.data
  if (status === undefined || status === 408 || status >= 500)
    return { success: false, message: '暂时无法确认举报结果', code: 'REQUEST_FAILED' }
  if (status === 409 && parsed?.success === false && parsed.code === 'DUPLICATE_PENDING_REPORT' &&
      isReportId(parsed.data?.id)) {
    return { success: false, code: parsed.code, message: parsed.message, data: { id: parsed.data.id } }
  }
  if (parsed && typeof parsed === 'object' && parsed.success === false)
    return { success: false, message: parsed.message, code: parsed.code }
  if (status === 401) return { success: false, message: '请先登录', code: 'UNAUTHORIZED' }
  if (status === 404) return { success: false, message: '内容不存在或已删除', code: 'NOT_FOUND' }
  if (status === 409)
    return { success: false, message: parsed?.message ?? '已有待处理的举报', code: 'DUPLICATE_PENDING_REPORT' }
  return { success: false, message: '暂时无法确认举报结果', code: 'REQUEST_FAILED' }
}

export type ForumReportModStatus = 'pending' | 'rejected' | 'resolved'

export interface ForumReportQueueItem {
  id: string
  reporterSub: string
  reporterDisplayName: string
  targetType: string
  targetId: string
  postId: string
  boardId: string
  boardTitle: string
  reason?: string
  status: string
  createdAtUtc: string
  updatedAtUtc: string
  handledBySub?: string | null
  handledAtUtc?: string | null
  acknowledgedAtUtc?: string | null
  acknowledgedBySub?: string | null
  targetAuthorSub?: string | null
  targetAuthorDisplayName?: string | null
}

export interface PagedForumReports {
  items: ForumReportQueueItem[]
  totalCount: number
  page: number
  pageSize: number
}

function mapModerationReportsError(error: unknown): ApiResult<never> {
  const e = error as AxiosError<ApiResult<unknown>> | undefined
  const status = e?.response?.status
  const data = e?.response?.data
  if (data && typeof data === 'object' && data.success === false) {
    return { success: false, message: data.message, code: data.code }
  }
  if (status === 403) return { success: false, message: '无权查看或处理举报', code: 'FORBIDDEN' }
  if (status === 401) return { success: false, message: '请先登录', code: 'UNAUTHORIZED' }
  return { success: false, message: e instanceof Error ? e.message : '网络异常', code: 'REQUEST_FAILED' }
}

export interface ReviewQueueItemDto {
  id: string
  targetType: string
  targetId: string
  postId: string
  boardId: string
  authorSubId: string
  source: string
  status: string
  verdict?: string | null
  confidence?: number | null
  reason?: string | null
  title?: string | null
  contentExcerpt?: string | null
  contentState?: string | null
  createdAtUtc: string
  handledBySub?: string | null
  handledAtUtc?: string | null
  pendingDecision?: 'approve' | 'reject' | null
  retryAfterUtc?: string | null
}

export interface PagedReviewQueueDto {
  items: ReviewQueueItemDto[]
  totalCount: number
  page: number
  pageSize: number
}

function mapReviewQueueError(e: unknown): ApiResult<never> {
  const error = e as AxiosError<ApiResult<unknown>> | undefined
  const status = error?.response?.status
  const data = error?.response?.data
  if (data && typeof data === 'object' && data.success === false) {
    return { success: false, message: data.message, code: data.code }
  }
  if (status === 403) return { success: false, message: '无权查看或处置待审内容', code: 'FORBIDDEN' }
  if (status === 401) return { success: false, message: '请先登录', code: 'UNAUTHORIZED' }
  return { success: false, message: e instanceof Error ? e.message : '网络异常', code: 'REQUEST_FAILED' }
}

export async function listModerationReviewQueue(page = 1, pageSize = 20, status?: string) {
  try {
    const params: Record<string, string | number> = { page, pageSize }
    const s = status?.trim()
    if (s) params.status = s
    const { data } = await modelApi.get<ApiResult<PagedReviewQueueDto>>('/mod/review-queue', { params })
    return data
  } catch (e) {
    return mapReviewQueueError(e)
  }
}

export async function approveModerationReviewItem(id: string) {
  try {
    const { data } = await modelApi.post<ApiResult<ReviewQueueItemDto>>(
      `/mod/review-queue/${encodeURIComponent(id)}/approve`,
    )
    return data
  } catch (e) {
    return mapReviewQueueError(e)
  }
}

export async function rejectModerationReviewItem(id: string) {
  try {
    const { data } = await modelApi.post<ApiResult<ReviewQueueItemDto>>(
      `/mod/review-queue/${encodeURIComponent(id)}/reject`,
    )
    return data
  } catch (e) {
    return mapReviewQueueError(e)
  }
}

export async function listModerationForumReports(page = 1, pageSize = 20, status?: string) {
  try {
    const params: Record<string, string | number> = { page, pageSize }
    const s = status?.trim()
    if (s) params.status = s
    const { data } = await modelApi.get<ApiResult<PagedForumReports>>('/mod/reports', { params })
    return data
  } catch (e) {
    return mapModerationReportsError(e)
  }
}

export async function patchModerationForumReportStatus(
  reportId: string, status: ForumReportModStatus, expectedUpdatedAtUtc: string,
) {
  try {
    const { data } = await modelApi.patch<ApiResult<ForumReportQueueItem>>(
      `/mod/reports/${encodeURIComponent(reportId)}`, { status }, { params: { expectedUpdatedAtUtc } },
    )
    return data
  } catch (e) {
    return mapModerationReportsError(e)
  }
}

export async function postModReportAcknowledge(reportId: string, expectedUpdatedAtUtc: string) {
  try {
    const { data } = await modelApi.post<ApiResult<ForumReportQueueItem>>(
      `/mod/reports/${encodeURIComponent(reportId)}/acknowledge`, undefined, { params: { expectedUpdatedAtUtc } },
    )
    return data
  } catch (e) {
    return mapModerationReportsError(e)
  }
}

export async function downloadModReportEvidence(reportId: string): Promise<ApiResult<Blob>> {
  try {
    const response = await modelApi.get<Blob>(
      `/mod/reports/${encodeURIComponent(reportId)}/evidence`,
      { responseType: 'blob', validateStatus: () => true },
    )
    if (response.status >= 400) {
      const text = await response.data.text()
      try {
        const parsed = JSON.parse(text) as ApiResult<unknown>
        return {
          success: false,
          message: parsed.message ?? '导出失败',
          code: parsed.code ?? 'REQUEST_FAILED',
        }
      } catch {
        return { success: false, message: '导出失败', code: 'REQUEST_FAILED' }
      }
    }
    return { success: true, data: response.data }
  } catch (e) {
    return mapModerationReportsError(e)
  }
}

export interface ForumNotificationItem {
  id: string
  reportId?: string
  type: string
  postId: string
  replyId: string | null
  actorId: string
  actorDisplayName?: string
  postTitle: string
  reminder?: DiscussionReminder
  linkState?: 'postOnly' | 'unavailable'
  pointsAwarded?: number
  read: boolean
  createdAtUtc: string
}

export type NotificationCategory = 'all' | 'replies' | 'inquiries' | 'rewards' | 'system'
export type NotificationUnreadCounts = Record<NotificationCategory, number>

export interface PagedForumNotifications {
  items: ForumNotificationItem[]
  unreadCounts?: NotificationUnreadCounts
  totalCount: number
  page: number
  pageSize: number
}

export async function listForumNotifications(
  page = 1, pageSize = 20, unreadOnly = false, category: NotificationCategory = 'all',
) {
  const { data } = await modelApi.get<ApiResult<PagedForumNotifications>>('/forum/notifications', {
    params: { page, pageSize, unreadOnly, category: category === 'all' ? undefined : category },
  })
  return data
}

export async function getForumUnreadNotificationCount() {
  const { data } = await modelApi.get<ApiResult<{ count: number }>>('/forum/notifications/unread-count')
  return data
}

export async function markForumNotificationRead(id: string) {
  const { data } = await modelApi.post<ApiResult<unknown>>(`/forum/notifications/${encodeURIComponent(id)}/read`)
  return data
}

export async function markForumNotificationCategoryRead(category: Exclude<NotificationCategory, 'all'>) {
  const { data } = await modelApi.post<ApiResult<unknown>>('/forum/notifications/categories/' + encodeURIComponent(category) + '/read')
  return data
}

export async function markAllForumNotificationsRead() {
  const { data } = await modelApi.post<ApiResult<unknown>>('/forum/notifications/read-all')
  return data
}

// ── Tag Registry ─────────────────────────────────────────────────────────────

export async function getForumTagSuggest(q?: string, limit = 10) {
  const params: Record<string, string | number> = { limit }
  if (q?.trim()) params.q = q.trim()
  const { data } = await modelApi.get<ApiResult<string[]>>('/forum/tags/suggest', { params })
  return data
}

export interface ForumTagDto {
  id: string
  name: string
  slug: string
  description?: string
  status: 'active' | 'disabled'
  useCount: number
  createdAtUtc: string
  updatedAtUtc?: string
}

export interface PagedForumTags {
  items: ForumTagDto[]
  totalCount: number
  page: number
  pageSize: number
}

export async function adminListTags(params?: {
  page?: number
  pageSize?: number
  status?: string
  q?: string
}) {
  const { data } = await modelApi.get<ApiResult<PagedForumTags>>('/forum/admin/tags', { params })
  return data
}

export async function adminCreateTag(body: { name: string; description?: string }) {
  const { data } = await modelApi.post<ApiResult<ForumTagDto>>('/forum/admin/tags', body)
  return data
}

export async function adminPatchTag(id: string, body: { name?: string; description?: string }) {
  const { data } = await modelApi.patch<ApiResult<ForumTagDto>>(`/forum/admin/tags/${id}`, body)
  return data
}

export async function adminDisableTag(id: string) {
  const { data } = await modelApi.post<ApiResult<ForumTagDto>>(`/forum/admin/tags/${id}/disable`)
  return data
}

export async function adminEnableTag(id: string) {
  const { data } = await modelApi.post<ApiResult<ForumTagDto>>(`/forum/admin/tags/${id}/enable`)
  return data
}

export async function adminDeleteTag(id: string) {
  const { data } = await modelApi.delete<ApiResult<unknown>>(`/forum/admin/tags/${id}`)
  return data
}

export async function adminSeedTagsFromPosts() {
  const { data } = await modelApi.post<ApiResult<unknown>>('/forum/admin/tags/seed-from-posts')
  return data
}

// ── Blocked Words Registry（#29）──────────────────────────────────────────────

export interface BlockedWordDto {
  id: string
  word: string
  isEnabled: boolean
  createdBy: string
  createdAtUtc: string
  updatedBy?: string | null
  updatedAtUtc?: string | null
}

export interface PagedBlockedWords {
  items: BlockedWordDto[]
  totalCount: number
  page: number
  pageSize: number
}

export async function adminListBlockedWords(params?: {
  page?: number
  pageSize?: number
  q?: string
  isEnabled?: boolean
}) {
  try {
    const { data } = await modelApi.get<ApiResult<PagedBlockedWords>>('/forum/admin/blocked-words', { params })
    return data
  } catch (e) {
    return mapForumMutationError(e) as ApiResult<PagedBlockedWords>
  }
}

export async function adminCreateBlockedWord(body: { word: string }) {
  try {
    const { data } = await modelApi.post<ApiResult<BlockedWordDto>>('/forum/admin/blocked-words', body)
    return data
  } catch (e) {
    return mapForumMutationError(e) as ApiResult<BlockedWordDto>
  }
}

export async function adminUpdateBlockedWord(id: string, body: { word?: string; isEnabled?: boolean }) {
  try {
    const { data } = await modelApi.patch<ApiResult<BlockedWordDto>>(`/forum/admin/blocked-words/${id}`, body)
    return data
  } catch (e) {
    return mapForumMutationError(e) as ApiResult<BlockedWordDto>
  }
}

export async function adminDeleteBlockedWord(id: string) {
  try {
    const { data } = await modelApi.delete<ApiResult<unknown>>(`/forum/admin/blocked-words/${id}`)
    return data
  } catch (e) {
    return mapForumMutationError(e) as ApiResult<unknown>
  }
}

// ── Agent Governance ──────────────────────────────────────────────────────────

export interface AgentPersonaDto {
  externallyManaged?: boolean
  id: string
  agentUserId: string
  personaId: string
  nickname: string
  model: string
  llmProfileId?: string
  prompt?: string
  state: string
  /** V0.3 轮换器：由哪次轮换运行产生；手工创建时为空 */
  rotationRunKey?: string
  createdAtUtc?: string
  updatedAtUtc?: string
}

export interface ProvisionAgentRequest {
  nickname: string
  llmProfileId: string
  /** 省略时由服务端自动分配 */
  personaId?: string
  /** 可选；省略时服务端生成 {personaId}@agents.local */
  email?: string
  model?: string
  prompt?: string
}

export interface UpdateAgentPersonaRequest {
  nickname?: string
  model?: string
  llmProfileId?: string
  prompt?: string
  state?: string
}

export interface AgentLlmProfileDto {
  id: string
  name: string
  baseUrl: string
  model: string
  enabled: boolean
  /** 后端不回显明文 Key；GET 仅返回 apiKeyConfigured 与 apiKeyMask */
  apiKeyConfigured: boolean
  apiKeyMask?: string
  createdAtUtc?: string
  updatedAtUtc?: string
}

export interface UpsertAgentLlmProfileRequest {
  name?: string
  baseUrl?: string
  model?: string
  apiKey?: string
  clearApiKey?: boolean
  enabled?: boolean
}

export interface AgentRuntimeConfigDto {
  schedulerEnabled: boolean
}

export interface UpdateAgentRuntimeConfigRequest {
  schedulerEnabled?: boolean
}

export interface AgentSchedulerStatusDto {
  personaId: string
  paused: boolean
  allowAutoPost: boolean
  allowAutoReply: boolean
  postsUsed: number
  repliesUsed: number
  maxPostsPerDay: number
  maxRepliesPerDay: number
  postsRemaining: number
  repliesRemaining: number
  nextDueAtUtc?: string
  minIntervalMinutes: number
  jitterMinutes: number
}

export interface UpdateAgentSchedulerRulesRequest {
  maxPostsPerDay?: number
  maxRepliesPerDay?: number
  minIntervalMinutes?: number
  jitterMinutes?: number
  allowAutoPost?: boolean
  allowAutoReply?: boolean
  paused?: boolean
}

export async function adminGetAgentRuntime() {
  const { data } = await modelApi.get<ApiResult<AgentRuntimeConfigDto>>('/forum/admin/agent-runtime')
  return data
}

export async function adminUpdateAgentRuntime(body: UpdateAgentRuntimeConfigRequest) {
  const { data } = await modelApi.put<ApiResult<AgentRuntimeConfigDto>>('/forum/admin/agent-runtime', body)
  return data
}

export async function adminListAgentLlmProfiles() {
  const { data } = await modelApi.get<ApiResult<AgentLlmProfileDto[]>>('/forum/admin/agent-llm-profiles')
  return data
}

export async function adminGetAgentLlmProfile(id: string) {
  const { data } = await modelApi.get<ApiResult<AgentLlmProfileDto>>(`/forum/admin/agent-llm-profiles/${id}`)
  return data
}

export async function adminCreateAgentLlmProfile(body: UpsertAgentLlmProfileRequest) {
  const { data } = await modelApi.post<ApiResult<AgentLlmProfileDto>>('/forum/admin/agent-llm-profiles', body)
  return data
}

export async function adminUpdateAgentLlmProfile(id: string, body: UpsertAgentLlmProfileRequest) {
  const { data } = await modelApi.put<ApiResult<AgentLlmProfileDto>>(`/forum/admin/agent-llm-profiles/${id}`, body)
  return data
}

export async function adminDeleteAgentLlmProfile(id: string) {
  const { data } = await modelApi.delete<ApiResult<unknown>>(`/forum/admin/agent-llm-profiles/${id}`)
  return data
}

export async function adminProbeAgentLlmProfile(id: string) {
  const { data } = await modelApi.post<ApiResult<unknown>>(`/forum/admin/agent-llm-profiles/${id}/probe`)
  return data
}

export async function adminListAgentPersonas() {
  const { data } = await modelApi.get<ApiResult<AgentPersonaDto[]>>('/forum/admin/agent-personas')
  return data
}

export async function adminUpdateAgentPersona(personaId: string, body: UpdateAgentPersonaRequest) {
  const { data } = await modelApi.put<ApiResult<AgentPersonaDto>>(`/forum/admin/agent-personas/${personaId}`, body)
  return data
}

export async function adminDeleteAgentPersona(personaId: string) {
  const { data } = await modelApi.delete<ApiResult<unknown>>(`/forum/admin/agent-personas/${personaId}`)
  return data
}

export async function adminProvisionAgent(body: ProvisionAgentRequest) {
  const { data } = await modelApi.post<ApiResult<AgentPersonaDto>>('/forum/admin/agent-personas/provision', body)
  return data
}

// ── Agent Rotation (V0.3) ─────────────────────────────────────────────────────

export interface AgentRotationStatusDto {
  enabled: boolean
  activeCount: number
  minActiveAgents: number
  maxActiveAgents: number
  maxPerRun: number
  gap: number
}

export interface AgentRotationRunDto {
  id: string
  runKey: string
  /** reveal | daily | manual */
  trigger: string
  gapBefore: number
  createdCount: number
  failedCount: number
  activeCountAfter: number
  startedAtUtc: string
  completedAtUtc?: string
  triggeredBySub?: string
  failures: string[]
}

export async function adminGetAgentRotationStatus() {
  const { data } = await modelApi.get<ApiResult<AgentRotationStatusDto>>('/forum/admin/agent-rotation/status')
  return data
}

export async function adminListAgentRotationRuns(limit = 20) {
  const { data } = await modelApi.get<ApiResult<AgentRotationRunDto[]>>('/forum/admin/agent-rotation/runs', {
    params: { limit },
  })
  return data
}

export async function adminTriggerAgentRotation() {
  const { data } = await modelApi.post<ApiResult<AgentRotationRunDto>>('/forum/admin/agent-rotation/run')
  return data
}

export async function adminGetAgentSchedulerStatus(personaId: string) {
  const { data } = await modelApi.get<ApiResult<AgentSchedulerStatusDto>>(
    `/forum/admin/agent-scheduler/${personaId}/status`,
  )
  return data
}

export async function adminUpdateAgentSchedulerRules(personaId: string, body: UpdateAgentSchedulerRulesRequest) {
  const { data } = await modelApi.put<ApiResult<AgentSchedulerStatusDto>>(
    `/forum/admin/agent-scheduler/${personaId}/rules`,
    body,
  )
  return data
}

export async function adminPauseAgent(personaId: string) {
  const { data } = await modelApi.post<ApiResult<AgentSchedulerStatusDto>>(`/forum/admin/agent-scheduler/${personaId}/pause`)
  return data
}

export async function adminResumeAgent(personaId: string) {
  const { data } = await modelApi.post<ApiResult<AgentSchedulerStatusDto>>(`/forum/admin/agent-scheduler/${personaId}/resume`)
  return data
}

export async function adminTriggerAgentPost(personaId: string) {
  const { data } = await modelApi.post<ApiResult<unknown>>(`/forum/admin/agent-scheduler/${personaId}/trigger/post`)
  return data
}

export async function adminTriggerAgentReply(personaId: string) {
  const { data } = await modelApi.post<ApiResult<unknown>>(`/forum/admin/agent-scheduler/${personaId}/trigger/reply`)
  return data
}

// ── Post / Reply self-edit ────────────────────────────────────────────────────

export interface UpdateForumPostRequest {
  title?: string
  body?: string
  tags?: string[]
}

export interface UpdateForumReplyRequest {
  body: string
}

export async function updateForumPost(postId: string, body: UpdateForumPostRequest) {
  try {
    const { data } = await modelApi.put<ApiResult<ForumPostListItem>>(`/forum/posts/${postId}`, body)
    return data
  } catch (e) {
    return mapForumMutationError(e) as ApiResult<ForumPostListItem>
  }
}

export async function updateForumReply(postId: string, replyId: string, body: UpdateForumReplyRequest) {
  try {
    const { data } = await modelApi.put<ApiResult<ForumReply>>(`/forum/posts/${postId}/replies/${replyId}`, body)
    return data
  } catch (e) {
    return mapForumMutationError(e) as ApiResult<ForumReply>
  }
}

export async function deleteForumPost(postId: string) {
  try {
    const { data } = await modelApi.delete<ApiResult<string>>(`/forum/posts/${postId}`)
    return data
  } catch (e) {
    return mapForumMutationError(e)
  }
}

export async function deleteForumReply(postId: string, replyId: string) {
  try {
    const { data } = await modelApi.delete<ApiResult<string>>(`/forum/posts/${postId}/replies/${replyId}`)
    return data
  } catch (e) {
    return mapForumMutationError(e)
  }
}

export async function permanentDeleteForumPost(postId: string) {
  const { data } = await modelApi.delete<ApiResult<string>>(`/forum/posts/${postId}/permanent`)
  return data
}

// ── Draft lifecycle ───────────────────────────────────────────────────────────

export interface DraftResult {
  id: string
  state: string
}

export async function createDraft(body: { title?: string; body?: string; boardId?: string; tags?: string[] }) {
  const { data } = await modelApi.post<ApiResult<DraftResult>>('/forum/posts/drafts', body)
  return data
}

export async function updateDraft(draftId: string, body: { title?: string; body?: string; boardId?: string; tags?: string[] }) {
  const { data } = await modelApi.put<ApiResult<ForumPostDetail>>(`/forum/posts/drafts/${draftId}`, body)
  return data
}

export async function deleteDraft(draftId: string) {
  const { data } = await modelApi.delete<ApiResult<unknown>>(`/forum/posts/drafts/${draftId}`)
  return data
}

export async function publishDraft(draftId: string) {
  try {
    const { data } = await modelApi.post<ApiResult<DraftResult>>(`/forum/posts/drafts/${draftId}/publish`)
    return data
  } catch (e) {
    return mapForumMutationError(e) as ApiResult<DraftResult>
  }
}

export async function getMyDrafts(page = 1, pageSize = 20) {
  const { data } = await modelApi.get<ApiResult<PagedForumPosts>>('/forum/me/drafts', { params: { page, pageSize } })
  return data
}
