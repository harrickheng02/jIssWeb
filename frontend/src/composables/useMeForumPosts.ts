import { listMyForumPosts } from '@/api/clients'
import { useMeForumPostList } from '@/composables/useMeForumPostList'
import { mergeLocalPostsIntoMeList } from '@/utils/forumLocalContent'

export function useMeForumPosts() {
  return useMeForumPostList(listMyForumPosts, mergeLocalPostsIntoMeList)
}
