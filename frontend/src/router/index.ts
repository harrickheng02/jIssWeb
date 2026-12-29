import { createRouter, createWebHistory } from 'vue-router'
import { useAuthStore } from '@/stores/auth'

const router = createRouter({
  history: createWebHistory(import.meta.env.BASE_URL),
  routes: [
    {
      path: '/',
      name: 'home',
      component: () => import('../views/HomeView.vue'),
    },
    {
      path: '/posts/:id',
      name: 'post-detail',
      component: () => import('../views/PostDetailView.vue'),
    },
    {
      path: '/moderation',
      component: () => import('../views/moderation/ModerationLayout.vue'),
      meta: { requiresAuth: true, requiresModerate: true },
      redirect: { name: 'moderation-audit' },
      children: [
        {
          path: 'audit',
          name: 'moderation-audit',
          meta: { requiresAuth: true, requiresModerate: true },
          component: () => import('../views/ModerationAuditFeedView.vue'),
        },
        {
          path: 'reports',
          name: 'moderation-reports',
          meta: { requiresAuth: true, requiresModerate: true },
          component: () => import('../views/ModerationReportsQueueView.vue'),
        },
        {
          path: 'review-queue',
          name: 'moderation-review-queue',
          meta: { requiresAuth: true, requiresModerate: true },
          component: () => import('../views/ModerationReviewQueueView.vue'),
        },
        {
          path: 'reminders',
          name: 'moderation-reminders',
          meta: { requiresAuth: true, requiresModerate: true },
          component: () => import('../views/ModerationRemindersView.vue'),
        },
        {
          path: 'tags',
          name: 'moderation-tags',
          meta: { requiresAuth: true, requiresModerate: true },
          component: () => import('../views/AdminTagsView.vue'),
        },
        {
          path: 'blocked-words',
          name: 'moderation-blocked-words',
          meta: { requiresAuth: true, requiresModerate: true },
          component: () => import('../views/AdminBlockedWordsView.vue'),
        },
        {
          path: 'access',
          name: 'moderation-access',
          meta: { requiresAuth: true, requiresAdmin: true },
          component: () => import('../views/ModerationAccessView.vue'),
        },
        {
          path: 'agents',
          name: 'moderation-agents',
          meta: { requiresAuth: true, requiresModerate: true },
          component: () => import('../views/ModerationAgentsView.vue'),
        },
      ],
    },
    {
      path: '/auth',
      name: 'auth',
      meta: { hideAppShell: true },
      component: () => import('../views/AuthView.vue'),
    },
    {
      path: '/auth/forgot',
      name: 'auth-forgot',
      meta: { hideAppShell: true },
      component: () => import('../views/ForgotPasswordView.vue'),
    },
    {
      path: '/auth/reset',
      name: 'auth-reset',
      meta: { hideAppShell: true },
      component: () => import('../views/ResetPasswordView.vue'),
    },
    {
      path: '/customers',
      name: 'customers',
      component: () => import('../views/CustomersView.vue'),
      meta: { requiresAuth: true },
    },
    {
      path: '/profile',
      name: 'profile',
      redirect: '/me/profile',
      meta: { requiresAuth: true },
    },
    {
      path: '/me',
      component: () => import('../views/me/PersonalCenterLayout.vue'),
      meta: { requiresAuth: true },
      redirect: '/me/posts',
      children: [
        {
          path: 'profile',
          name: 'me-profile',
          meta: { requiresAuth: true },
          component: () => import('../views/ProfileView.vue'),
        },
        {
          path: 'inquiries',
          name: 'me-inquiries',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeInquiriesView.vue'),
        },
        {
          path: 'points',
          name: 'me-points',
          meta: { requiresAuth: true },
          component: () => import('../components/forum/PointsPanel.vue'),
        },
        {
          path: 'seasons',
          name: 'me-seasons',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeSeasonsView.vue'),
        },
        {
          path: 'hunter-badge',
          name: 'me-hunter-badge',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeHunterBadgeView.vue'),
        },
        {
          path: 'posts',
          name: 'me-posts',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MePostsView.vue'),
        },
        {
          path: 'replies',
          name: 'me-replies',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeRepliesView.vue'),
        },
        {
          path: 'reports',
          name: 'me-reports',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeReportsView.vue'),
        },
        {
          path: 'favorites',
          name: 'me-favorites',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeFavoritesView.vue'),
        },
        {
          path: 'drafts',
          name: 'me-drafts',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeDraftsView.vue'),
        },
        {
          path: 'research',
          name: 'me-research',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeResearchView.vue'),
        },
        {
          path: 'settings',
          name: 'me-settings',
          meta: { requiresAuth: true },
          component: () => import('../views/me/MeSettingsView.vue'),
        },
      ],
    },
    {
      path: '/notifications',
      name: 'notifications',
      component: () => import('../views/NotificationsView.vue'),
      meta: { requiresAuth: true },
    },
    {
      path: '/skills',
      name: 'skills',
      component: () => import('../views/SkillShopView.vue'),
      meta: { requiresAuth: true },
    },
    {
      path: '/register/pending',
      name: 'register-pending',
      component: () => import('../views/RegisterPendingView.vue'),
    },
    {
      path: '/register/verified',
      name: 'register-verified',
      component: () => import('../views/RegisterVerifiedView.vue'),
    },
    {
      path: '/admin/tags',
      redirect: { name: 'moderation-tags' },
    },
    {
      path: '/admin/blocked-words',
      redirect: { name: 'moderation-blocked-words' },
    },
    {
      path: '/admin/arena-dashboard',
      name: 'admin-arena-dashboard',
      component: () => import('../views/AdminArenaDashboardView.vue'),
      meta: { requiresAuth: true, requiresModerate: true },
    },
    {
      path: '/arena/weekly',
      name: 'arena-weekly',
      component: () => import('../views/ArenaWeeklyView.vue'),
    },
    {
      // 图灵名人堂（#37）：公开匿名页，不加 requiresAuth / requiresModerate
      path: '/arena/hall-of-turing',
      name: 'arena-hall-of-turing',
      component: () => import('../views/ArenaHallOfTuringView.vue'),
    },
    {
      path: '/arena/profile/:personaId',
      name: 'arena-profile',
      component: () => import('../views/ArenaProfileView.vue'),
      props: true,
    },
  ],
})

router.beforeEach(async (to) => {
  const auth = useAuthStore()
  if (to.meta.requiresAuth || to.meta.requiresModerate || to.meta.requiresAdmin) {
    await auth.initializeSession()
  }
  if (to.meta.requiresModerate && !auth.canModerate) return { name: 'home' }
  if (to.meta.requiresAdmin && !auth.canAdmin) return { name: 'home' }
  if (!to.meta.requiresAuth) return true
  if (auth.token) return true
  return { name: 'auth' }
})

export default router
