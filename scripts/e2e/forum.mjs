import { setTimeout as delay } from 'node:timers/promises'
import { readFile } from 'node:fs/promises'
import { randomBytes } from 'node:crypto'
import { chromium, expect as assertion } from 'playwright/test'
import {
  report, checkConcurrentModeration, checkReportIsolation, checkReportNotification, checkReportHistory,
  checkLostReportReceipt,
} from './reports.mjs'
import { checkPendingReply, checkPersonalFavorites, checkPersonalIsolation } from './personal.mjs'
import { checkReviewedNotification, checkNotificationCategories } from './notifications.mjs'
import { checkInboxHistory } from './inquiries.mjs'
import { answerInquiry, checkPostAuthor, seedPoints, useSkills } from './skills.mjs'
import { checkReaderSeason, queueLateResult, seedSeasonHistory } from './seasons.mjs'
import { checkExternalAccess } from './access.mjs'
import { checkReminders } from './reminders.mjs'
import { checkSeasonRecovery } from './settlement.mjs'
import { withStack } from './stack.mjs'
import { prepareReview, reviewReplies } from './review.mjs'

const expect = assertion.configure({ timeout: 15_000 })
const email = 'journey@example.test'
const password = 'Te5t-' + randomBytes(20).toString('hex')
const title = '社区回归测试帖'
const button = (root, name) => root.getByRole('button', { name, exact: true })
const sessionCookie = async page => (await page.context().cookies()).find(c => c.name === 'bff_refresh')

async function checkHeader(page, signedIn) {
  const original = page.viewportSize()
  const header = page.locator('header.topbar')
  const identity = header.getByTitle(signedIn ? '账号菜单' : '登录 / 注册')
  const search = header.getByPlaceholder('搜索帖子')
  const controls = [identity, header.getByText('JIssWeb'), search,
    ...['首页', '板块', '热门', '发帖'].map(name => button(header, name))]
  if (signedIn) controls.push(button(header, '通知'))
  try {
    await expect(button(header, '通知')).toHaveCount(signedIn ? 1 : 0)
    for (const width of [320, 390, 768, 1360]) {
      await page.setViewportSize({ width, height: 860 })
      for (const control of controls) await expect(control).toBeInViewport({ ratio: 0.99 })
      const { height, overflow } = await header.evaluate(el => ({
        height: el.getBoundingClientRect().height,
        overflow: el.scrollWidth - el.clientWidth,
      }))
      expect(height).toBeLessThanOrEqual(width < 768 ? 110 : 76)
      expect(overflow).toBe(0)
    }
    console.log('PASS responsive header, ' + (signedIn ? 'signed in' : 'guest'))
  } finally {
    await page.setViewportSize(original)
  }
}

async function exerciseHeader(page, base) {
  const original = page.viewportSize()
  const header = page.locator('header.topbar')
  const avatar = button(header, '账号菜单')
  const profile = header.getByRole('link', { name: '个人中心' })
  try {
    await page.setViewportSize({ width: 390, height: 850 })
    await avatar.press('Enter')
    await expect(profile).toBeVisible()
    await page.keyboard.press('Tab')
    await expect(profile).toBeFocused()
    await page.keyboard.press('Escape')
    await expect(avatar).toBeFocused()
    await expect(profile).toBeHidden()
    await avatar.tap()
    await expect(profile).toBeVisible()
    await header.tap({ position: { x: 4, y: 4 } })
    await expect(profile).toBeHidden()
    // The header on a detail page should open the existing home editor directly.
    await button(header, '发帖').tap()
    const dialog = page.getByRole('dialog', { name: '发帖' })
    await expect(dialog).toBeVisible()
    await expect(page).toHaveURL(base + '/')
    const box = await dialog.boundingBox()
    expect(box.x).toBeGreaterThanOrEqual(0)
    expect(box.x + box.width).toBeLessThanOrEqual(390)
    await button(dialog, '取消').click()
    await expect(dialog).toBeHidden()
    await button(header, '板块').tap()
    const boards = page.getByLabel('板块分类')
    await expect(boards).toBeVisible()
    const [filtered] = await Promise.all([
      page.waitForResponse(res => {
        const url = new URL(res.url())
        return url.pathname === '/api/forum/posts' && url.searchParams.get('pageSize') === '20' &&
          url.searchParams.has('boardId') && !url.searchParams.has('sort')
      }),
      boards.getByRole('button').nth(1).tap(),
    ])
    expect(filtered.ok()).toBe(true)
    const board = new URL(filtered.url()).searchParams.get('boardId')
    await expect(boards).toBeHidden()
    const [hot] = await Promise.all([
      page.waitForResponse(res => {
        const url = new URL(res.url())
        return url.pathname === '/api/forum/posts' && url.searchParams.get('pageSize') === '20' &&
          url.searchParams.get('sort') === 'hot'
      }),
      button(header, '热门').tap(),
    ])
    expect(hot.ok()).toBe(true)
    expect(new URL(hot.url()).searchParams.get('boardId')).toBe(board)
    await expect(button(page.locator('.filter-list'), '热门')).toHaveAttribute('aria-pressed', 'true')
    const search = header.getByPlaceholder('搜索帖子')
    await search.fill('社区')
    await search.press('Enter')
    await expect.poll(() => new URL(page.url()).searchParams.get('q')).toBe('社区')
    await button(header, '首页').tap()
    await expect(search).toHaveValue('')
    console.log('PASS account keyboard and touch, editor, boards, hot and search')
  } finally {
    await page.setViewportSize(original)
  }
}

async function register(page, { base, verification }, address = email) {
  await page.goto(base + '/auth')
  await page.getByRole('tab', { name: '注册' }).click()
  const form = page.getByRole('tabpanel', { name: '注册' })
  await form.getByPlaceholder('请输入邮箱').fill(address)
  await form.getByPlaceholder('至少8位').fill(password)
  await form.getByPlaceholder('请再次输入密码').fill(password)
  await form.getByPlaceholder('留空则自动生成').fill(address === email ? '测试作者' : '测试读者')
  await form.locator('.el-checkbox').click()
  await button(form, '注册').click()
  await expect(page).toHaveURL(base + '/register/pending')
  await expect.poll(() => verification.has(address)).toBe(true)
  const url = new URL(verification.get(address))
  expect(url.origin).toBe(base)
  expect(url.pathname).toBe('/api/auth/verify-email')
  await page.goto(url.href)
  await expect(page.getByTitle('账号菜单')).toBeVisible()
  await expect(page).toHaveURL(base + '/')
  expect((await sessionCookie(page))?.httpOnly).toBe(true)
  console.log('PASS registration, console email verification and BFF session')
}

async function login(page, base, address = email) {
  await page.goto(base + '/auth')
  await submitLogin(page, address)
}

async function submitLogin(page, address) {
  const form = page.getByRole('tabpanel', { name: '登录' })
  await form.getByPlaceholder('请输入邮箱').fill(address)
  await form.getByPlaceholder('请输入密码').fill(password)
  await button(form, '登录').click()
  await expect(page.getByTitle('账号菜单')).toBeVisible()
  const cookie = await sessionCookie(page)
  expect(cookie?.httpOnly).toBe(true)
  expect(cookie?.sameSite).toBe('Strict')
  expect(cookie?.path).toBe('/api/bff/auth')
  console.log('PASS password login and BFF cookie attributes')
}

async function publish(page) {
  await button(page, '立即发帖').click()
  const dialog = page.getByRole('dialog', { name: '发帖' })
  await dialog.locator('input[maxlength="200"]').fill(title)
  await dialog.locator('textarea').fill('一篇由测试用户实际发布的帖子，用于验证热榜、治理和报表。')
  await button(dialog, '发布').click()
  await expect(page).toHaveURL(/\/posts\/[^/]+$/)
  const postId = new URL(page.url()).pathname.split('/').at(-1)
  await expect(page.locator('h1.post-title')).toHaveText(title)
  await page.goBack()
  const trending = button(page.locator('.filter-list'), '趋势')
  const [feed] = await Promise.all([
    page.waitForResponse(res => {
      const url = new URL(res.url())
      return url.pathname === '/api/forum/posts' && url.searchParams.get('sort') === 'trending'
    }),
    trending.click(),
  ])
  expect(feed.status()).toBe(200)
  expect((await feed.json()).data.items.map(post => post.id)).toEqual([postId])
  await expect(trending).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('.post-title')).toHaveText(title)
  await page.locator('.post-title').click()
  await expect(page).toHaveURL(/\/posts\/[^/]+$/)
  await expect(page.locator('h1.post-title')).toHaveText(title)
  await expect(button(page, '置顶')).toHaveCount(0)
  console.log('PASS member post, trend feed and detail')
  return postId
}

const draftTitle = '仅作者可见的草稿'

async function prepareDraft(page, base) {
  const editor = await page.context().newPage()
  await editor.setViewportSize({ width: 390, height: 844 })
  await editor.goto(base + '/')
  await expect(editor.getByTitle('账号菜单')).toBeVisible()
  await button(editor.locator('header.topbar'), '发帖').tap()
  const dialog = editor.getByRole('dialog', { name: '发帖' })
  await dialog.locator('input[maxlength="200"]').fill(draftTitle)
  await dialog.locator('textarea').fill('第一位作者的未发布内容')
  await button(dialog, '保存草稿').click()
  await expect(editor.getByText('草稿已保存', { exact: true })).toBeVisible()
  await editor.goto(base + '/me/drafts')
  await editor.getByRole('link', { name: draftTitle }).click()
  const edit = editor.getByRole('dialog', { name: '编辑草稿' })
  await expect(edit.locator('textarea')).toHaveValue('第一位作者的未发布内容')
  const bounds = await edit.boundingBox()
  expect(bounds.x).toBeGreaterThanOrEqual(0)
  expect(bounds.x + bounds.width).toBeLessThanOrEqual(390)
  await edit.locator('textarea').fill('更新后的作者草稿')
  await button(edit, '保存草稿').click()
  await expect(editor.getByText('草稿已更新', { exact: true })).toBeVisible()
  await editor.goto(base + '/')
  await expect(editor.getByTitle('账号菜单')).toBeVisible()
  await button(editor.locator('header.topbar'), '发帖').tap()
  await dialog.locator('input[maxlength="200"]').fill('换号时应清空')
  await dialog.locator('textarea').fill('未提交的编辑内容')
  await expect(editor.getByText(draftTitle, { exact: true })).toHaveCount(0)
  console.log('PASS author saved and edited a private draft on mobile')
  return editor
}

async function verifyDraftIsolation(page, editor, base) {
  await expect(editor.getByTitle('账号菜单')).toBeVisible()
  await button(editor.locator('header.topbar'), '发帖').tap()
  const dialog = editor.getByRole('dialog', { name: '发帖' })
  await expect(dialog.locator('input[maxlength="200"]')).toHaveValue('')
  await expect(dialog.locator('textarea')).toHaveValue('')
  await editor.close()
  const [response] = await Promise.all([
    page.waitForResponse(res => {
      const url = new URL(res.url())
      return url.pathname === '/api/forum/me/drafts' && url.searchParams.get('pageSize') === '10'
    }),
    page.goto(base + '/me/drafts'),
  ])
  expect(response.status()).toBe(200)
  expect((await response.json()).data.totalCount).toBe(0)
  await expect(page.getByText('暂无草稿', { exact: true })).toBeVisible()
  await expect(page.getByText(draftTitle, { exact: true })).toHaveCount(0)
  await page.goto(base + '/')
  await expect(page.locator('.post-title')).toHaveText(title)
  console.log('PASS cross-tab editor reset and reader has no author drafts')
}

async function moderate(page, base, postId, reportId, errors) {
  const [restore] = await Promise.all([
    page.waitForResponse('**/api/bff/auth/token'),
    page.goto(base + '/moderation/reports'),
  ])
  expect(restore.ok()).toBe(true)
  await expect(page).toHaveURL(base + '/moderation/reports')
  console.log('PASS protected deep link after closing all tabs')
  const row = page.getByLabel('举报条目，点击展开或收起')
  const summary = row.locator('.mod-reports__row-summary')
  await summary.click()
  await button(row, '置顶').click()
  await expect(button(row, '取消置顶')).toBeVisible()
  await summary.click()
  await expect(row).toHaveAttribute('aria-expanded', 'false')
  await summary.click()
  await expect(button(row, '取消置顶')).toBeVisible()
  await checkConcurrentModeration(page, base, row, reportId, errors)
  console.log('PASS report queue, sticky after re-expansion, acknowledge and resolve')
  await page.goto(base + '/posts/' + postId)
  await expect(button(page, '取消置顶')).toBeVisible()
  await button(page, '操作记录').click()
  await expect(page.locator('.el-drawer .audit-row').filter({ hasText: '置顶帖子' })).toHaveCount(1)
  await page.goto(base + '/moderation/audit')
  await expect(page.locator('.mod-audit-feed__table')).toContainText('置顶帖子')
  const [download] = await Promise.all([page.waitForEvent('download'), button(page, '导出 CSV').click()])
  const csv = await readFile(await download.path(), 'utf8')
  expect(csv).toContain('occurredAtUtc,actionLabel')
  expect(csv.split('\n').some(line => line.includes('置顶帖子') && line.includes(postId))).toBe(true)
  await page.goto(base + '/admin/arena-dashboard')
  const form = page.locator('.period-report')
  await button(form, '查询').click()
  await expect(form).toContainText('共 1 帖')
  await expect(form).toContainText('人类 1 帖（100%）')
  console.log('PASS admin moderation, per-post and global audit, community report')
}

async function checkLogout(page, { base, query }, settings) {
  const activeSessions = () => query('db.refresh_sessions.countDocuments({RevokedAtUtc:null})')
  if (settings) {
    const [restore] = await Promise.all([
      page.waitForResponse('**/api/bff/auth/token'),
      page.goto(base + '/me/settings'),
    ])
    expect(restore.ok()).toBe(true)
  }
  const other = await page.context().newPage()
  const markRead = []
  other.on('request', request => {
    if (request.method() !== 'GET' && request.url().includes('/notifications/')) markRead.push(request.method())
  })
  await other.goto(base + '/notifications')
  await expect(other.getByRole('heading', { name: '通知' })).toBeVisible()
  expect(activeSessions()).toBe('1')
  if (!settings) await page.getByTitle('账号菜单').hover()
  const [revoke] = await Promise.all([
    page.waitForResponse('**/api/bff/auth/revoke'),
    button(page, '退出登录').click(),
  ])
  expect(revoke.request().method()).toBe('POST')
  expect(revoke.status()).toBe(200)
  expect((await revoke.json()).data).toBe('revoked')
  await expect(page.getByTitle('登录 / 注册')).toBeVisible()
  await expect.poll(async () => (await sessionCookie(page)) === undefined).toBe(true)
  await expect(page).toHaveURL(base + '/')
  await expect(other).toHaveURL(base + '/')
  await expect(other.getByTitle('登录 / 注册')).toBeVisible()
  expect(markRead).toEqual([])
  await other.close()
  expect(activeSessions()).toBe('0')
  await page.reload()
  await expect(page.getByTitle('登录 / 注册')).toBeVisible()
  console.log('PASS ' + (settings ? 'settings' : 'menu') + ' logout and session revocation')
}

await withStack(async stack => {
  const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined })
  const errors = []
  try {
    const context = await browser.newContext({ hasTouch: true, viewport: { width: 1360, height: 900 } })
    context.setDefaultTimeout(15_000)
    context.on('page', page => {
      page.on('pageerror', error => errors.push(error.name))
    })
    context.on('requestfailed', request => {
      const url = new URL(request.url())
      if (url.pathname.startsWith('/api/') && request.failure()?.errorText !== 'net::ERR_ABORTED') {
        errors.push('failed ' + url.pathname)
      }
    })
    context.on('response', response => {
      if (response.status() >= 400) errors.push(response.status() + ' ' + new URL(response.url()).pathname)
    })
    let page = await context.newPage()
    await register(page, stack)
    await checkHeader(page, true)
    const postId = await publish(page)
    seedPoints(stack, postId)
    await exerciseHeader(page, stack.base)
    const editor = await prepareDraft(page, stack.base)
    await checkLogout(page, stack, true)
    await expect(editor.getByTitle('登录 / 注册')).toBeVisible()
    await expect(editor.getByRole('dialog', { name: '发帖' })).toBeHidden()
    await expect(editor.locator('textarea')).toHaveCount(0)
    await checkHeader(page, false)
    await button(page.locator('header.topbar'), '发帖').click()
    await expect(page).toHaveURL(stack.base + '/auth')
    await register(page, stack, 'reader@example.test')
    await verifyDraftIsolation(page, editor, stack.base)
    const reportId = await report(page, stack, postId)
    // Consume only the expected and explicitly asserted duplicate response.
    expect(errors.shift()).toBe('409 /api/forum/reports')
    await checkPostAuthor(page)
    await prepareReview(page, stack)
    await checkPendingReply(page, stack, postId, title)
    await checkLogout(page, stack, true)
    // Assign the fixture role only in the throwaway database. Log in via the normal UI.
    expect(stack.query('db.users.updateOne({Email:"journey@example.test",EmailVerifiedAtUtc:{$ne:null}},{$set:{ForumRole:"admin"}}).matchedCount')).toBe('1')
    await login(page, stack.base)
    // No opener, active sibling or sessionStorage. Delay only the real cookie exchange
    // to ensure a slow service cannot redirect an administrator away from a deep link.
    await page.close()
    page = await context.newPage()
    await page.route('**/api/bff/auth/token', async route => {
      await delay(250)
      await route.continue()
    }, { times: 1 })
    await moderate(page, stack.base, postId, reportId, errors)
    await checkReportIsolation(page, stack, reportId, errors)
    await checkPersonalIsolation(page, stack, title)
    const detail = await reviewReplies(page, stack, postId)
    await checkReviewedNotification(page, stack, postId)
    const inquiry = await useSkills(page, stack, postId, errors)
    await checkLogout(page, stack, false)
    await expect(detail.getByTitle('登录 / 注册')).toBeVisible()
    await expect(detail).toHaveURL(stack.base + '/posts/' + postId)
    await expect(detail.locator('h1.post-title')).toHaveText(title)
    await expect(button(detail, '取消置顶')).toHaveCount(0)
    await expect(detail.locator('.reply-row')).toHaveCount(1)
    await detail.close()
    console.log('PASS public post retained without moderator controls after logout')
    await login(page, stack.base, 'reader@example.test')
    await answerInquiry(page, stack, inquiry)
    queueLateResult(stack, inquiry.post)
    await checkReaderSeason(page, stack)
    await checkReportNotification(page, stack, reportId, postId)
    await checkNotificationCategories(page, stack)
    await checkInboxHistory(page, stack, errors)
    await checkPersonalFavorites(page, stack, postId, title)
    await checkReportHistory(page, stack, reportId, postId)
    await checkLostReportReceipt(page, stack, postId, errors)
    expect(errors).toEqual([])
  } finally {
    await browser.close()
  }
}, { seed: seedSeasonHistory })
  .then(() => checkSeasonRecovery(register))
  .then(() => checkReminders(register, login))
  .then(() => checkExternalAccess(register, login, submitLogin))
  .catch(error => {
    // Do not expose a verification link or a one-time exchange code in CI diagnostics.
    console.error(String(error.stack ?? error).replace(/([?&](?:token|verify_session)=)[^\s"'&]+/g, '$1[redacted]'))
    process.exitCode = 1
  })
