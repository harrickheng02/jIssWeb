import axios from 'axios'
import { ref, watch } from 'vue'
import { getCommunityPosts, type CommunityPeriodSummary } from '@/api/clients'

const day = 86_400_000
const shanghaiOffset = 8 * 3_600_000

function shanghaiDate(timestamp: number) {
  return new Date(timestamp + shanghaiOffset).toISOString().slice(0, 10)
}

function midnight(date: string) {
  const timestamp = Date.parse(date + 'T00:00:00+08:00')
  return Number.isFinite(timestamp) && shanghaiDate(timestamp) === date ? timestamp : NaN
}

export function useCommunityPeriod(now = new Date()) {
  const start = ref(shanghaiDate(now.getTime() - 6 * day))
  const end = ref(shanghaiDate(now.getTime()))
  const loading = ref(false)
  const error = ref('')
  // undefined 尚未查询，null 是已确认的空集。
  const result = ref<CommunityPeriodSummary | null>()

  watch([start, end], () => {
    error.value = ''
    result.value = undefined
  }, { flush: 'sync' })

  async function query() {
    if (loading.value) return
    result.value = undefined
    error.value = ''
    const from = midnight(start.value)
    const to = midnight(end.value) + day
    if (!(to > from && to - from <= 31 * day)) {
      error.value = '请选择有效的起止日期，最多 31 天（含首尾）。'
      return
    }

    loading.value = true
    try {
      result.value = await getCommunityPosts(new Date(from).toISOString(), new Date(to).toISOString())
    } catch (e) {
      error.value = axios.isAxiosError(e) && e.response?.status === 403
        ? '没有查看全站统计的权限。'
        : '查询失败，请稍后重试。'
    } finally {
      loading.value = false
    }
  }

  return { start, end, loading, error, result, query }
}
