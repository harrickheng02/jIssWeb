import { computed, onMounted, onScopeDispose, ref, watch, type Ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import type { ApiResult, PersonalContentState } from '@/api/clients'
import { useAuthStore } from '@/stores/auth'

const pageSize = 20

export interface PersonalListStatus {
  page: number
  totalPages: number
  state?: PersonalContentState
  loading: boolean
  error: string
  invalid: boolean
  empty: boolean
}

export function personalListQuery(page: number, state?: PersonalContentState) {
  return {
    ...(state && state !== 'all' ? { state } : {}),
    ...(page > 1 ? { page: String(page) } : {}),
  }
}

type Content = { authorId: string; state?: string; pendingReview?: boolean }
type ContentPage<T> = { items: T[]; totalCount: number; page: number; pageSize: number }

export function usePersonalContentPage<T extends Content>(
  request: (page: number, size: number, state: PersonalContentState) => Promise<ApiResult<ContentPage<T>>>,
  mergeOwnLocal?: (owner: string, items: T[]) => T[],
) {
  const route = useRoute()
  const router = useRouter()
  const auth = useAuthStore()
  const owner = auth.sub
  const path = route.path
  const items = ref<T[]>([]) as Ref<T[]>
  const totalPages = ref(1)
  const loading = ref(false)
  const error = ref('')
  const page = computed(() => {
    const raw = route.query.page
    if (raw === undefined) return 1
    if (typeof raw !== 'string' || !/^[1-9]\d*$/.test(raw)) return 0
    const number = Number(raw)
    return (number - 1) * pageSize <= 2_147_483_647 ? number : 0
  })
  const state = computed((): PersonalContentState | undefined => {
    const raw = route.query.state
    if (!mergeOwnLocal || raw === undefined) return 'all'
    if (raw === 'all' || raw === 'published' || raw === 'pending_review') return raw
    return undefined
  })
  const status = computed<PersonalListStatus>(() => ({
    page: page.value,
    totalPages: totalPages.value,
    state: mergeOwnLocal ? state.value : undefined,
    loading: loading.value,
    error: error.value,
    invalid: !page.value || !state.value,
    empty: !items.value.length,
  }))

  let sequence = 0
  let disposed = false
  async function load() {
    const ticket = ++sequence
    const version = auth.sessionVersion
    const target = page.value
    const filter = state.value
    const current = () => !disposed && ticket === sequence && route.path === path &&
      target === page.value && filter === state.value && owner === auth.sub && auth.isCurrentSession(version)
    if (!owner || !target || !filter || !current()) return
    loading.value = true
    error.value = ''
    try {
      const result = await request(target, pageSize, filter)
      if (!current()) return
      const data = result.data
      if (!result.success || !data || data.page !== target || data.pageSize !== pageSize ||
          !Number.isSafeInteger(data.totalCount) || data.totalCount < 0 || !Array.isArray(data.items) ||
          data.items.some(row => mergeOwnLocal
            ? row.authorId !== owner || (row.state !== 'published' && row.state !== 'pending_review') ||
              (filter !== 'all' && row.state !== filter)
            : row.state !== 'published' || row.pendingReview)) {
        throw new Error('Invalid personal content page')
      }
      totalPages.value = Math.max(1, Math.ceil(data.totalCount / pageSize))
      if (target > totalPages.value) {
        await router.replace({ path, query: personalListQuery(totalPages.value, filter) })
        return
      }
      items.value = mergeOwnLocal && target === 1 && filter === 'all'
        ? mergeOwnLocal(owner, data.items)
        : data.items
    } catch {
      if (!current()) return
      error.value = '暂时无法加载，请稍后重试'
      items.value = []
    } finally {
      if (current()) loading.value = false
    }
  }

  watch([page, state, () => auth.sessionVersion], () => {
    items.value = []
    totalPages.value = 1
    loading.value = false
    error.value = ''
    void load()
  }, { immediate: true })

  function refreshVisible() {
    if (document.visibilityState === 'visible') void load()
  }
  onMounted(() => document.addEventListener('visibilitychange', refreshVisible))
  onScopeDispose(() => {
    disposed = true
    document.removeEventListener('visibilitychange', refreshVisible)
  })
  return { items, status, load }
}
