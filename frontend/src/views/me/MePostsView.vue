<script setup lang="ts">
import { useRouter } from 'vue-router'
import ForumPostListCard from '@/components/forum/ForumPostListCard.vue'
import { useMeForumPosts } from '@/composables/useMeForumPosts'
import MeContentList from './MeContentList.vue'

const router = useRouter()
const { items, status, load, applyPostListPatch } = useMeForumPosts()

function goPost(id: string) {
  void router.push({ name: 'post-detail', params: { id } })
}
</script>

<template>
  <MeContentList noun="帖子" :status="status" @reload="load">
    <ForumPostListCard
      v-for="post in items"
      :key="post.id"
      :post="post"
      @title-click="goPost"
      @comment-stat-click="goPost"
      @patch-post="applyPostListPatch"
    />
  </MeContentList>
</template>
