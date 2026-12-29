export async function redirectToLogin() {
  const { default: router } = await import('@/router')
  const { name } = router.currentRoute.value
  // 公开周报会随清除会话切回访客视图，并提供保留期数和页码的登录入口。
  if (name === 'auth' || name === 'arena-weekly') return
  await router.push({ name: 'auth' })
}
