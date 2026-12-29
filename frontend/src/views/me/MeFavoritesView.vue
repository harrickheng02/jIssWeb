<script setup lang="ts">
import { useRouter } from 'vue-router'
import ForumPostListCard from '@/components/forum/ForumPostListCard.vue'
import { useMeForumFavorites } from '@/composables/useMeForumFavorites'
import MeContentList from './MeContentList.vue'

const router = useRouter()
const { items, status, load, applyPostListPatch } = useMeForumFavorites()

function goPost(id: string) {
  void router.push({ name: 'post-detail', params: { id } })
}
</script>

<template>
  <MeContentList noun="收藏" :status="status" @reload="load">
    <ForumPostListCard
      v-for="post in items"
      :key="post.id"
      :post="post"
      @title-click="goPost"
      @comment-stat-click="goPost"
      @patch-post="applyPostListPatch"
      @favorite-removed="load"
    />
  </MeContentList>
</template>
