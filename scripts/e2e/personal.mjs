import { expect as assertion } from 'playwright/test'

const expect = assertion.configure({ timeout: 15_000 })
const button = (root, name) => root.getByRole('button', { name, exact: true })
const model = "const model = db.getSiblingDB('jissweb_model')"

async function fitsViewport(page) {
  await expect.poll(() => page.evaluate(() =>
    document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true)
}

export async function checkPendingReply(page, { base, query }, postId, title) {
  const id = query(`
    ${model}
    model.forum_replies.findOne({PostId:${JSON.stringify(postId)}, State:'pending_review'})._id
  `)
  const viewport = page.viewportSize()
  await page.setViewportSize({ width: 320, height: 760 })
  await page.goto(base + '/me/replies')
  const region = page.getByRole('region', { name: '我的回复' })
  await expect(region.locator('.reply-card')).toHaveCount(2)
  const [filtered] = await Promise.all([
    page.waitForResponse(r => r.url().includes('/api/forum/me/replies?') && r.url().includes('state=pending_review')),
    region.getByRole('link', { name: '审核中' }).click(),
  ])
  expect(filtered.headers()['cache-control']).toContain('no-store')
  const { data } = await filtered.json()
  expect(data.totalCount).toBe(1)
  expect(data.items[0]).toMatchObject({ id, postAvailable: true, postTitle: title })
  await expect(region.locator('.reply-card')).toHaveCount(1)
  await expect(region.locator('.reply-card')).toContainText('审核中')
  await fitsViewport(page)
  await region.getByRole('link', { name: title }).click()
  await expect(page).toHaveURL(base + '/posts/' + postId + '?reply=' + encodeURIComponent(id))
  await expect(page.locator('.reply-row--highlight')).toHaveAttribute('id', 'reply-' + id)
  await page.goBack()
  await expect(region.getByRole('link', { name: '审核中' })).toHaveAttribute('aria-current', 'page')
  await expect(region.locator('.reply-card')).toHaveCount(1)
  await region.getByRole('link', { name: '已发布' }).click()
  await expect(region.locator('.reply-card')).toContainText('读者提交的第二条回复')
  await page.setViewportSize(viewport)
  console.log('PASS personal pending reply, exact anchor and return to filtered results at 320px')
}

// The author has been granted moderator access, but personal pages still belong to that account.
export async function checkPersonalIsolation(page, { base }, title) {
  const author = await page.context().newPage()
  try {
    await author.goto(base + '/me/replies?state=pending_review')
    const mine = author.getByRole('region', { name: '我的回复' })
    await expect(mine).toContainText('暂无审核中的回复')
    await expect(mine.locator('.reply-card')).toHaveCount(0)
    await author.getByRole('menuitem', { name: '我的帖子' }).click()
    const posts = author.getByRole('region', { name: '我的帖子' })
    await expect(posts.locator('.post-title')).toHaveText(title)
    await posts.getByRole('link', { name: '审核中' }).click()
    await expect(posts).toContainText('暂无审核中的帖子')
    await posts.getByRole('link', { name: '已发布' }).click()
    await expect(posts.locator('.post-title')).toHaveText(title)
    await author.getByRole('menuitem', { name: '我的收藏' }).click()
    await expect(author.getByRole('region', { name: '我的收藏' })).toContainText('暂无收藏')
  } finally {
    await author.close()
  }
  console.log('PASS personal content isolated from other authors and hidden content even for moderators')
}

// Run last. Only the stack's two synthetic accounts and throwaway database are used.
export async function checkPersonalFavorites(page, { base, query }, postId, title) {
  expect(query(`
    ${model}
    const original = model.forum_posts.findOne({_id:${JSON.stringify(postId)}})
    const owner = model.arena_inquiry_tasks.findOne({Responded:true}).TargetUserId
    const now = Date.now()
    for (let i = 0; i <= 20; i++) {
      const post = 'personal-' + i
      model.forum_posts.insertOne({_id:post, AuthorSubId:i ? original.AuthorSubId : owner,
        State:i ? 'published' : 'pending_review', Title:i ? '收藏样本 ' + i : '本人待审样本',
        Body:'用于核对收藏排序', Board:original.Board, CreatedAtUtc:new Date(now + i), FavoriteCount:1})
      model.forum_post_favorites.insertOne({_id:ObjectId().toHexString(), PostId:post, UserSubId:owner,
        CreatedAtUtc:new Date(now - 60000 * i)})
    }
    model.forum_post_favorites.countDocuments({UserSubId:owner})
  `)).toBe('21')

  await page.setViewportSize({ width: 320, height: 760 })
  await page.goto(base + '/me/posts?state=pending_review')
  const mine = page.getByRole('region', { name: '我的帖子' })
  await expect(mine.locator('.post-title')).toHaveText('本人待审样本')
  await expect(mine.locator('.post-card')).toContainText('审核中')
  await expect(button(mine, '收藏')).toHaveCount(0)
  await fitsViewport(page)
  await mine.locator('.post-title').click()
  await expect(page.locator('.post-pending-banner')).toBeVisible()
  await expect(page.locator('.post-stats button, .reply-submit')).toHaveCount(0)

  const [detail, replies] = await Promise.all([
    page.waitForResponse(r => new URL(r.url()).pathname === '/api/forum/posts/' + postId),
    page.waitForResponse(r => new URL(r.url()).pathname === '/api/forum/posts/' + postId + '/replies'),
    page.goto(base + '/posts/' + postId),
  ])
  expect(detail.headers()['cache-control']).toContain('no-store')
  expect(replies.headers()['cache-control']).toContain('no-store')
  const stats = page.locator('.post-stats')
  await button(stats, '点赞').click()
  await button(stats, '收藏').click()
  await expect(button(stats, '取消点赞')).toBeEnabled()
  await expect(button(stats, '取消收藏')).toBeEnabled()
  await fitsViewport(page)
  await page.reload()
  await expect(button(stats, '取消收藏')).toHaveAttribute('aria-pressed', 'true')
  await expect(button(stats, '取消点赞')).toHaveAttribute('aria-pressed', 'true')
  await page.goto(base + '/me/favorites')
  const favorites = page.getByRole('region', { name: '我的收藏' })
  const cards = favorites.locator('.post-card')
  await expect(cards).toHaveCount(20)
  await expect(cards.first().locator('.post-title')).toHaveText(title)
  await expect(cards.first().locator('time')).toContainText('收藏于')
  await expect(cards.nth(1).locator('.post-title')).toHaveText('收藏样本 1')
  await expect(favorites).not.toContainText('本人待审样本')
  await expect(button(cards.first(), '取消点赞')).toHaveCount(1)
  await fitsViewport(page)
  await button(favorites, '下一页').click()
  await expect(page).toHaveURL(base + '/me/favorites?page=2')
  await expect(cards).toHaveCount(1)
  await expect(cards.locator('.post-title')).toHaveText('收藏样本 20')
  await button(cards, '取消收藏').click()
  await expect(page).toHaveURL(base + '/me/favorites')
  await expect(cards).toHaveCount(20)
  await expect(button(favorites, '下一页')).toHaveCount(0)
  await button(cards.first(), '取消收藏').click()
  await expect(cards).toHaveCount(19)
  await expect(favorites).not.toContainText(title)
  expect(query(`
    ${model}
    const post = model.forum_posts.findOne({_id:${JSON.stringify(postId)}})
    if (post.FavoriteCount !== 0 || post.LikeCount !== 1) throw new Error('Unexpected engagement counts')
    const hidden = model.forum_post_favorites.countDocuments({PostId:'personal-0'})
    if (hidden !== 1) throw new Error('Lost a hidden favorite')
    model.forum_posts.updateOne({_id:'personal-0'}, {$set:{State:'published'}}).modifiedCount
  `)).toBe('1')
  await button(favorites, '刷新').click()
  await expect(cards).toHaveCount(20)
  await expect(cards.first().locator('.post-title')).toHaveText('本人待审样本')
  await page.goto(base + '/posts/' + postId)
  await expect(button(stats, '收藏')).toHaveAttribute('aria-pressed', 'false')
  await button(stats, '取消点赞').click()
  await expect(button(stats, '点赞')).toBeEnabled()
  await page.reload()
  await expect(button(stats, '点赞')).toHaveAttribute('aria-pressed', 'false')
  console.log('PASS author status, public detail engagement, favorite order, last-page removal and restored visibility at 320px')
}
