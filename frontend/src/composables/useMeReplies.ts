import { listMyForumReplies } from '@/api/clients'
import { usePersonalContentPage } from '@/composables/usePersonalContentPage'
import { mergeLocalRepliesIntoMeList } from '@/utils/forumLocalContent'

export function useMeReplies() {
  return usePersonalContentPage(listMyForumReplies, mergeLocalRepliesIntoMeList)
}
