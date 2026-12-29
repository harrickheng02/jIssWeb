import { listMyForumFavorites } from '@/api/clients'
import { useMeForumPostList } from '@/composables/useMeForumPostList'

export function useMeForumFavorites() {
  return useMeForumPostList((page, size) => listMyForumFavorites(page, size))
}
