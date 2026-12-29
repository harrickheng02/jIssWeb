import { computed, nextTick, onScopeDispose, ref, useTemplateRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { myWeeklyResults, weeklyRecap, type MyWeeklyResults, type WeeklyRecap } from '@/api/weeklyRecap'
import { useAuthStore } from '@/stores/auth'
import { mondayOf, readWeeklyQuery, weeklyLocation } from '@/utils/weeklyLinks'

export function useWeeklyRecap() {
  const auth = useAuthStore()
  const route = useRoute()
  const router = useRouter()
  const report = ref<WeeklyRecap>()
  const signedIn = computed(() => !!auth.sub && !!auth.token)
  const mine = ref<MyWeeklyResults>()
  const busy = ref(false)
  const personalBusy = ref(false)
  const invalidAddress = computed(() => readWeeklyQuery(route.query) === null)
  const error = ref('')
  const personalError = ref('')
  const selectedDate = ref('')
  const selectedWeek = computed(() => mondayOf(selectedDate.value))
  const pages = computed(() => report.value ? Math.max(1, Math.ceil(report.value.total / report.value.pageSize)) : 1)
  const heading = useTemplateRef<HTMLElement>('heading')
  let visit = 0
  let resultsRequest = 0

  function forgetResults() {
    resultsRequest++
    mine.value = undefined
    personalBusy.value = false
    personalError.value = ''
  }

  async function refreshMine() {
    forgetResults()
    const week = report.value?.week
    if (!week || !signedIn.value) return
    const session = auth.sessionVersion
    const request = resultsRequest
    personalBusy.value = true
    const result = await myWeeklyResults(week)
    if (request !== resultsRequest || !auth.isCurrentSession(session) || week !== report.value?.week) return
    personalBusy.value = false
    if (result.success && result.data?.week === week) mine.value = result.data
    else personalError.value = result.code === 'FORBIDDEN' ? '请使用本人的人类账号登录。' : '暂时无法读取个人战绩。'
  }

  async function refresh() {
    const current = ++visit
    forgetResults()
    report.value = undefined
    error.value = ''
    busy.value = false
    const request = readWeeklyQuery(route.query)
    if (!request) {
      error.value = '周报地址无效，请重新选择日期。'
      return
    }
    selectedDate.value = request.week ?? ''
    busy.value = true
    const response = await weeklyRecap(request)
    if (current !== visit) return
    busy.value = false
    if (!response.success || !response.data) {
      error.value = response.code === 'UNAVAILABLE' ? '该期周报暂不可用。'
        : response.code === 'INVALID' ? '周报地址无效，请重新选择日期。' : '暂时无法加载周报。'
      return
    }
    const value = response.data
    // 原页全部被撤下时，替换失效地址，返回键不再落入空末页。
    const last = Math.max(1, Math.ceil(value.total / value.pageSize))
    if (value.week && request.page > last) {
      await router.replace(weeklyLocation(value.week, last))
      return
    }
    selectedDate.value = value.week ?? ''
    report.value = value
    void refreshMine()
  }

  function jump() {
    const week = selectedWeek.value
    if (!week) return
    const destination = weeklyLocation(week)
    if (route.fullPath === router.resolve(destination).fullPath) void refresh()
    else void router.push(destination)
  }

  watch(() => route.fullPath, async (_, previous) => {
    if (route.name !== 'arena-weekly') return
    const loading = refresh()
    if (previous) {
      await nextTick()
      heading.value?.focus({ preventScroll: true })
      heading.value?.scrollIntoView?.({ block: 'start' })
    }
    await loading
  }, { immediate: true })
  watch([() => auth.sessionVersion, () => auth.sub], () => { void refreshMine() })

  // 浏览器前进后退缓存不保留个人结果，恢复时也重新核对帖子的可见状态。
  function onHide() {
    visit++
    forgetResults()
  }
  function onShow(event: PageTransitionEvent) {
    if (event.persisted) void refresh()
  }
  window.addEventListener('pagehide', onHide)
  window.addEventListener('pageshow', onShow)
  onScopeDispose(() => {
    onHide()
    window.removeEventListener('pagehide', onHide)
    window.removeEventListener('pageshow', onShow)
  })

  return {
    report, busy, error, invalidAddress, signedIn, mine, personalBusy, personalError, pages, selectedDate, selectedWeek,
    refresh, refreshMine, jump,
  }
}
