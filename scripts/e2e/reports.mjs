import { expect as assertion } from 'playwright/test'

const expect = assertion.configure({ timeout: 15_000 })
const button = (root, name) => root.getByRole('button', { name, exact: true })
const link = (root, name) => root.getByRole('link', { name, exact: true })
const model = "const model = db.getSiblingDB('jissweb_model')"
const reason = '隔离测试工单'
const submitted = page => page.waitForResponse(r =>
  new URL(r.url()).pathname === '/api/forum/reports' && r.request().method() === 'POST')
const detailUrl = (base, id) => base + '/me/reports?report=' + id
const reportPage = page => page.getByRole('region', { name: '举报进度', exact: true })
const listPage = page => page.getByRole('region', { name: '我的举报', exact: true })

async function fitsViewport(page) {
  await expect.poll(() => page.evaluate(() =>
    document.documentElement.scrollWidth <= document.documentElement.clientWidth)).toBe(true)
}

export async function report(page, { base }, postId) {
  await page.locator('.post-title').click()
  const original = page.viewportSize()
  await page.setViewportSize({ width: 320, height: 760 })
  await button(page, '举报帖子').click()
  const dialog = page.getByRole('dialog', { name: '举报', exact: true })
  await dialog.locator('textarea').fill(reason)
  const [created] = await Promise.all([submitted(page), button(dialog, '提交').click()])
  expect(created.status()).toBe(200)
  const { data: { id } } = await created.json()
  expect(id).toMatch(/^[0-9a-f]{24}$/)
  await expect(page.getByText('已提交举报，感谢你的反馈')).toBeVisible()
  await expect(dialog).toBeHidden()
  const progress = link(page.locator('.report-bar'), '查看举报进度')
  await expect(progress).toHaveAttribute('href', '/me/reports?report=' + id)
  await button(page, '举报帖子').click()
  await dialog.locator('textarea').fill('保留这段举报原因')
  const [duplicate] = await Promise.all([submitted(page), button(dialog, '提交').click()])
  expect(duplicate.status()).toBe(409)
  expect(await duplicate.json()).toMatchObject({ code: 'DUPLICATE_PENDING_REPORT', data: { id } })
  await expect(page.getByText('待处理举报已存在', { exact: true })).toBeVisible()
  await expect(dialog.locator('textarea')).toHaveValue('保留这段举报原因')
  await expect(link(dialog, '查看原举报')).toHaveAttribute('href', '/me/reports?report=' + id)
  const bounds = await dialog.boundingBox()
  expect(bounds.x).toBeGreaterThanOrEqual(0)
  expect(bounds.x + bounds.width).toBeLessThanOrEqual(320)
  await button(dialog, '取消').click()
  await expect(dialog).toBeHidden()
  console.log('PASS second member reported the post, duplicate rejected and reason retained')

  const [response] = await Promise.all([
    page.waitForResponse(base + '/api/forum/me/reports/' + id), progress.click(),
  ])
  expect(response.headers()['cache-control']).toContain('no-store')
  await expect(page).toHaveURL(detailUrl(base, id))
  const detail = reportPage(page)
  await expect(detail.locator('.status')).toHaveText('待受理')
  await expect(detail.locator('.reason')).toHaveText(reason)
  await expect(detail.locator('ol time')).toHaveCount(1)
  await expect(detail).not.toContainText('保留这段举报原因')
  await fitsViewport(page)
  await link(detail, '查看原帖').click()
  await expect(page).toHaveURL(base + '/posts/' + postId)
  await page.setViewportSize(original)
  console.log('PASS reporter follows the original receipt at 320px without overwriting the first submission')
  return id
}

// Use two genuine queue pages. The older one must re-read the record instead of replaying the rejection.
export async function checkConcurrentModeration(page, base, row, id, errors) {
  const other = await page.context().newPage()
  try {
    await other.goto(base + '/moderation/reports')
    const stale = other.getByLabel('举报条目，点击展开或收起')
    await stale.locator('.mod-reports__row-summary').click()
    await expect(button(stale, '标记已受理')).toBeEnabled()
    const endpoint = '/api/mod/reports/' + id
    const rejectStale = async () => {
      const [response] = await Promise.all([
        other.waitForResponse(r => r.request().method() === 'PATCH' && new URL(r.url()).pathname === endpoint),
        button(stale, '已驳回').click(),
      ])
      expect(new URL(response.url()).searchParams.get('expectedUpdatedAtUtc')).toBeTruthy()
      expect(response.status()).toBe(409)
      expect(errors.shift()).toBe('409 ' + endpoint)
      expect((await response.json()).code).toBe('REPORT_CHANGED')
      await expect(other.getByText('举报状态已变更，正在刷新列表，请核对后再操作').last()).toBeVisible()
    }
    await button(row, '标记已受理').click()
    await expect(button(row, '已受理')).toBeDisabled()
    await rejectStale()
    await expect(button(stale, '已受理')).toBeDisabled()
    await button(row, '已处置').click()
    await expect(page.getByText('暂无举报', { exact: true })).toBeVisible()
    await rejectStale()
    await expect(other.getByText('暂无举报', { exact: true })).toBeVisible()
  } finally {
    await other.close()
  }
  console.log('PASS stale decisions in two queue tabs are rejected after acknowledgement and closure without replay')
}

export async function checkReportIsolation(page, { base }, id, errors) {
  const admin = await page.context().newPage()
  try {
    const [response] = await Promise.all([
      admin.waitForResponse(base + '/api/forum/me/reports/' + id),
      admin.goto(detailUrl(base, id)),
    ])
    expect(response.status()).toBe(404)
    expect(errors.shift()).toBe('404 /api/forum/me/reports/' + id)
    expect((await response.json()).code).toBe('REPORT_NOT_FOUND')
    await expect(reportPage(admin)).toContainText('举报记录不可用')
    await expect(reportPage(admin)).not.toContainText(reason)
    await link(reportPage(admin), '返回举报列表').click()
    await expect(listPage(admin)).toContainText('还没有举报记录')
  } finally {
    await admin.close()
  }
  console.log('PASS admin access to the moderation queue never expands personal report history')
}

export async function checkReportNotification(page, { base, query }, id, postId) {
  const original = page.viewportSize()
  await page.setViewportSize({ width: 320, height: 760 })
  await page.goto(base + '/notifications?category=system')
  const notices = page.locator('.notification-card')
  const resolved = notices.filter({ hasText: '的举报已处理' })
  await expect(notices.filter({ hasText: '的举报已受理' })).toHaveClass(/is-unread/)
  await expect(resolved).toHaveClass(/is-unread/)
  await expect(resolved.locator('a.notification-main')).toHaveAttribute('href', '/posts/' + postId)
  await expect(link(notices, '查看举报进度')).toHaveCount(2)
  await fitsViewport(page)
  const [read] = await Promise.all([
    page.waitForResponse('**/api/forum/notifications/*/read'),
    link(resolved, '查看举报进度').click(),
  ])
  expect(read.status()).toBe(200)
  await expect(page).toHaveURL(detailUrl(base, id))
  const detail = reportPage(page)
  await expect(detail.locator('.status')).toHaveText('已处理')
  await expect(detail.locator('.reason')).toHaveText(reason)
  await expect(detail.locator('ol strong')).toHaveText(['已提交', '已受理', '已处理'])
  await expect(detail.locator('ol time')).toHaveCount(3)
  await fitsViewport(page)
  expect(query(`
    ${model}
    model.forum_in_app_notifications.countDocuments({ReportId:${JSON.stringify(id)},
      Type:'ReportAcknowledged', ReadAtUtc:null})
  `)).toBe('1')
  await page.setViewportSize(original)
  console.log('PASS progress from system notifications reads only the selected notice and displays the full timeline')
}

export async function checkReportHistory(page, { base, query }, id, postId) {
  await page.setViewportSize({ width: 320, height: 760 })
  await page.goto(base + '/posts/' + postId)
  const reply = page.locator('.reply-row').filter({ hasText: '读者提交的第一条回复' })
  await button(reply, '举报').click()
  const dialog = page.getByRole('dialog', { name: '举报', exact: true })
  const longReason = 'x'.repeat(500)
  await dialog.locator('textarea').fill(longReason)
  const [response] = await Promise.all([submitted(page), button(dialog, '提交').click()])
  expect(response.ok()).toBe(true)
  await link(reply, '查看举报进度').click()
  await expect(reportPage(page).locator('.reason')).toHaveText(longReason)
  await fitsViewport(page)
  await link(reportPage(page), '查看原回复').click()
  await expect(page.locator('.reply-row--highlight')).toContainText('读者提交的第一条回复')
  console.log('PASS reply receipt, 500-character explanation and original floor navigation at 320px')

  // Add older-format and removed targets to this reporter only, all in the disposable test DB.
  expect(query(`
    ${model}
    const reports = model.forum_reports
    const original = reports.findOne({_id:${JSON.stringify(id)}})
    const hidden = model.forum_posts.findOne({State:'arena_pending'})
    const ticket = (i, target, status) => ({
      ...original, _id:'journey-history-' + i, TargetId:target, PostId:target, Status:status,
      Reason:'仅本人可见的旧说明', CreatedAtUtc:new Date(Date.now()+i), AcknowledgedAtUtc:null,
    })
    const closed = Array.from({length:20}, (_,i) => ticket(i, 'gone-' + i, 'dismissed'))
    const active = ticket(20, 'gone-20', 'pending')
    const privateReport = ticket(21, hidden._id, 'resolved')
    reports.insertMany([...closed, {...active, AcknowledgedAtUtc:new Date(), HandledAtUtc:null}, privateReport])
    reports.countDocuments({ReporterSub:original.ReporterSub})
  `)).toBe('24')
  await page.goto(base + '/me/posts')
  const [res] = await Promise.all([
    page.waitForResponse(r => r.url().startsWith(base + '/api/forum/me/reports?')),
    page.getByRole('menuitem', { name: '我的举报', exact: true }).click(),
  ])
  expect(res.headers()['cache-control']).toContain('no-store')
  const { data } = await res.json()
  expect(data.counts).toEqual({ all: 23, pending: 1, processing: 1, closed: 21 })
  expect(data.items.some(item => 'reason' in item || 'reporterSub' in item || 'handledBySub' in item)).toBe(false)
  const list = listPage(page)
  const cards = list.locator('.entry')
  await expect(cards).toHaveCount(20)
  await expect(list).not.toContainText('仅本人可见的旧说明')
  await link(list, '处理中').click()
  await expect(cards).toHaveCount(1)
  await expect(cards).toContainText('举报的帖子暂不可查看')
  await cards.click()
  await expect(reportPage(page).locator('.reason')).toHaveText('仅本人可见的旧说明')
  await expect(reportPage(page).locator('a[href*="/posts/"]')).toHaveCount(0)
  await link(reportPage(page), '返回举报列表').click()
  await link(list, '已结案').click()
  await expect(cards).toHaveCount(20)
  await expect(cards.first()).toContainText('已驳回')
  await fitsViewport(page)
  await link(list, '下一页').click()
  await expect(cards).toHaveCount(1)
  const second = base + '/me/reports?status=closed&page=2'
  await expect(page).toHaveURL(second)
  await cards.click()
  await expect(reportPage(page).locator('.reason')).toHaveText(reason)
  await page.goBack()
  await expect(page).toHaveURL(second)
  await expect(cards).toHaveCount(1)
  expect(query(`${model}; model.forum_reports.deleteOne({_id:'journey-history-1'}).deletedCount`)).toBe('1')
  await button(list, '刷新').click()
  await expect(page).toHaveURL(base + '/me/reports?status=closed')
  await expect(cards).toHaveCount(20)
  await expect(list).not.toContainText('第 2')
  await fitsViewport(page)
  console.log('PASS private reports filtered before pagination, hidden targets, browser Back and last page after retention')
}

// Let the server persist the report and discard only the browser's response.
export async function checkLostReportReceipt(page, { base, query }, postId, errors) {
  await page.goto(base + '/posts/' + postId)
  const endpoint = '/api/forum/reports'
  const explanation = '断线后的原始说明'
  const dialog = page.getByRole('dialog', { name: '举报', exact: true })
  await button(page, '举报帖子').click()
  await dialog.locator('textarea').fill(explanation)
  let saved
  let sent = 0
  const count = req => { if (req.method() === 'POST' && req.url() === base + endpoint) sent++ }
  page.on('request', count)
  await page.route('**' + endpoint, async route => {
    saved = await route.fetch()
    await route.abort('failed')
  }, { times: 1 })
  await button(dialog, '提交').click()
  const verify = link(dialog, '去我的举报核对')
  await expect(verify).toBeVisible()
  expect(errors.shift()).toBe('failed ' + endpoint)
  expect(saved.status()).toBe(200)
  const { data: { id } } = await saved.json()
  await expect(dialog.locator('textarea')).toHaveValue(explanation)
  const [inbox] = await Promise.all([page.context().waitForEvent('page'), verify.click()])
  try {
    await expect(inbox).toHaveURL(base + '/me/reports')
    const list = listPage(inbox)
    await link(list, '待受理').click()
    const card = list.locator('.entry[href*="report=' + id + '"]')
    await expect(card).toHaveCount(1)
    await card.click()
    await expect(reportPage(inbox).locator('.reason')).toHaveText(explanation)
    await expect(reportPage(inbox).locator('.status')).toHaveText('待受理')
  } finally {
    await inbox.close()
    page.off('request', count)
  }
  await expect(dialog.locator('textarea')).toHaveValue(explanation)
  expect(sent).toBe(1)
  expect(query(`${model}; model.forum_reports.countDocuments({Reason:${JSON.stringify(explanation)}})`)).toBe('1')
  await button(dialog, '取消').click()
  console.log('PASS lost POST receipt can be reconciled in a separate tab without losing input or resubmitting')
}
