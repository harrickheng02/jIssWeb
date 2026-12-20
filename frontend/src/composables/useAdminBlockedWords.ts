import { ref } from 'vue'
import {
  adminListBlockedWords,
  adminCreateBlockedWord,
  adminUpdateBlockedWord,
  adminDeleteBlockedWord,
  type BlockedWordDto,
  type PagedBlockedWords,
} from '@/api/clients'

export interface AdminBlockedWordsListParams {
  page?: number
  pageSize?: number
  q?: string
  isEnabled?: boolean
}

/**
 * 屏蔽词运营注册表（#29）的列表与写入 composable；AdminBlockedWordsView 不直接调用 api/clients。
 */
export function useAdminBlockedWords() {
  const loading = ref(false)
  const words = ref<BlockedWordDto[]>([])
  const totalCount = ref(0)

  async function loadWords(params: AdminBlockedWordsListParams) {
    loading.value = true
    try {
      const res = await adminListBlockedWords(params)
      if (res.success && res.data) {
        words.value = (res.data as PagedBlockedWords).items
        totalCount.value = (res.data as PagedBlockedWords).totalCount
        return { success: true as const }
      }
      return { success: false as const, message: res.message ?? '加载失败' }
    } catch (e) {
      return { success: false as const, message: e instanceof Error ? e.message : '网络异常' }
    } finally {
      loading.value = false
    }
  }

  async function createWord(word: string) {
    return adminCreateBlockedWord({ word })
  }

  async function updateWord(id: string, body: { word?: string; isEnabled?: boolean }) {
    return adminUpdateBlockedWord(id, body)
  }

  async function deleteWord(id: string) {
    return adminDeleteBlockedWord(id)
  }

  return { loading, words, totalCount, loadWords, createWord, updateWord, deleteWord }
}
