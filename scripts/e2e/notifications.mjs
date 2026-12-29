import { expect as assertion } from 'playwright/test'

const expect = assertion.configure({ timeout: 15_000 })
const button = (root, name) => root.getByRole('button', { name, exact: true })
const model = "const model = db.getSiblingDB('jissweb_model')"
const notifications = '/api/forum/notifications'
const category = (page, label) => page.getByRole('navigation', { name: '通知分类' })
  .getByRole('link', { name: new RegExp('^' + label) })

export async function checkReviewedNotification(page, { base, query }, postId) {
  const info = JSON.parse(query(`
    ${model}
    const post = model.forum_posts.findOne({_id:${JSON.stringify(postId)}})
    const reply = model.forum_replies.findOne({PostId:post._id, State:'published'})
    const reminders = model.forum_in_app_notifications.find({
      RecipientSubId:post.AuthorSubId, Type:'ReplyToPost', ReplyId:reply._id, ReadAtUtc:null
    }).toArray()
    if (reminders.length !== 1) throw new Error('Expected one approval reminder')
    JSON.stringify({id:reminders[0]._id, reply:reply._id})
  `))
  const listUrl = base + '/notifications?category=replies&unread=1'
  await page.goto(listUrl)
  const link = page.locator('.notification-card a[href*="reply=' + info.reply + '"]')
  await expect(link).toHaveCount(1)
  await expect(category(page, '回复')).toHaveAttribute('aria-current', 'page')
  // 先保留原请求，再让用户进入原帖并返回，复现列表比已读回执更早到达的情况。
  const url = base + notifications + '/' + info.id + '/read'
  const held = Promise.withResolvers()
  let response
  await page.route(url, async route => {
    await held.promise
    await route.continue()
  }, { times: 1 })
  try {
    await Promise.all([page.waitForRequest(url), link.press('Enter')])
    await expect(page).toHaveURL(base + '/posts/' + postId + '?reply=' + info.reply)
    await expect(page.locator('.reply-row--highlight')).toContainText('读者提交的第一条回复')
    await page.goBack()
    await expect(page).toHaveURL(listUrl)
    await expect(category(page, '回复')).toHaveAttribute('aria-current', 'page')
    await expect(page.getByRole('switch', { name: '只看未读' })).toBeChecked()
    await expect(page.locator('.notification-card')).toHaveCount(2)
    await expect(link).toHaveCount(1)
    response = page.waitForResponse(url)
  } finally {
    held.resolve()
  }
  const read = await response
  expect(read.status()).toBe(200)
  expect(read.request().method()).toBe('POST')
  await expect(page.locator('.notification-card')).toHaveCount(1)
  await expect(link).toHaveCount(0)
  // 另一条曾公开的回复已被驳回。通知仍可回看原帖，不再指向已消失的楼层。
  await expect(page.locator('.notification-card')).toContainText('原回复已不可查看')
  await expect(page.locator('.notification-card a')).toHaveAttribute('href', '/posts/' + postId)
  console.log('PASS approved reply delivered once, Enter opens the correct reply and delayed receipt refreshes only that notification after returning')
}

export async function checkNotificationCategories(page, { base, query }) {
  // 只为临时测试用户补充跨页系统通知和一对已放行、未放行的奖励。
  const initial = JSON.parse(query(`
    ${model}
    const task = model.arena_inquiry_tasks.findOne({Responded:true})
    const sender = model.forum_posts.findOne({_id:task.InquiryPostId}).AuthorSubId
    const actor = task.TargetUserId
    const notices = model.forum_in_app_notifications
    const notice = (type, recipient = actor) => ({
      _id:ObjectId().toHexString(), Type:type, RecipientSubId:recipient,
      ActorSubId:'internal-test-actor', PostId:'', PostTitle:'', CreatedAtUtc:new Date()
    })
    const secret = {...notice('ArenaRevealHit'), BatchId:'not-yet-released'}
    const foreign = notice('ForumWarning', sender)
    notices.insertMany([
      ...Array.from({length:21}, () => notice('ForumWarning')), foreign, secret,
      {...notice('ArenaRevealHit'), BatchId:'released', ReleasedAtUtc:new Date()}
    ])
    const system = notices.countDocuments({RecipientSubId:actor, ReadAtUtc:null,
      Type:{$in:['ForumWarning','ReportAcknowledged','ReportResolved']}})
    JSON.stringify({system, hidden:[secret._id,foreign._id]})
  `))
  const original = page.viewportSize()
  await page.setViewportSize({ width: 320, height: 800 })
  await page.goto(base + '/notifications?category=replies&category=system')
  const center = page.getByRole('region', { name: '通知', exact: true })
  await expect(center.getByRole('alert')).toContainText('通知分类无效')
  await expect(center.getByRole('button', { name: /全部已读/ })).toHaveCount(0)
  await category(page, '全部').click()
  await expect(page).toHaveURL(base + '/notifications')
  const rows = center.locator('.notification-card')
  const headerBadge = page.locator('.notify-link .el-badge__content')
  await expect(category(page, '系统').locator('.count')).toHaveText(String(initial.system))
  await expect(category(page, '奖励').locator('.count')).toHaveText('1')
  await expect(category(page, '全部').locator('.count')).toHaveText(String(initial.system + 1))
  await expect(headerBadge).toHaveText(String(initial.system + 1))
  await expect(center).not.toContainText('internal-test-actor')
  expect(await page.locator('html').evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1)

  await category(page, '系统').click()
  const unread = center.getByRole('switch', { name: '只看未读' })
  await unread.press('Space')
  await expect(unread).toBeChecked()
  await expect(unread).toHaveAttribute('aria-checked', 'true')
  await center.locator('.el-switch__core').tap()
  await expect(unread).not.toBeChecked()
  await expect(unread).toHaveAttribute('aria-checked', 'false')
  await center.locator('.el-switch__core').tap()
  await expect(unread).toBeChecked()
  await expect(rows).toHaveCount(20)
  await button(center, '下一页').click()
  await expect(rows).toHaveCount(initial.system - 20)
  await page.reload()
  await expect(rows).toHaveCount(initial.system - 20)
  await expect(unread).toBeChecked()
  await expect(category(page, '系统')).toHaveAttribute('aria-current', 'page')
  const [bulk] = await Promise.all([
    page.waitForResponse(base + notifications + '/categories/system/read'),
    button(center, '系统全部已读').click(),
  ])
  expect(bulk.request().method()).toBe('POST')
  expect(bulk.status()).toBe(200)
  await expect(center).toContainText('暂无未读系统通知')
  await expect(page).toHaveURL(base + '/notifications?category=system&unread=1')
  await expect(headerBadge).toHaveText('1')
  await expect(category(page, '奖励').locator('.count')).toHaveText('1')
  await category(page, '全部').click()
  await expect(rows).toHaveCount(1)
  await expect(rows).toContainText('你在本轮指认中命中')
  await button(center, '全部已读').click()
  await expect(center).toContainText('暂无未读通知')
  await expect(headerBadge).toBeHidden()
  expect(query(`
    ${model}
    model.forum_in_app_notifications.countDocuments({_id:{$in:${JSON.stringify(initial.hidden)}},ReadAtUtc:null})
  `)).toBe('2')
  // 前一次全部已读不能覆盖将来才放行的奖励。刷新须同时更新页头和列表。
  const [laterReward, foreign] = initial.hidden
  expect(query(`
    ${model}
    model.forum_in_app_notifications.updateOne(
      {_id:${JSON.stringify(laterReward)},ReadAtUtc:null,ReleasedAtUtc:null},
      {$set:{ReleasedAtUtc:new Date()}}
    ).modifiedCount
  `)).toBe('1')
  await button(center, '刷新').click()
  await expect(rows).toHaveCount(1)
  await expect(category(page, '奖励').locator('.count')).toHaveText('1')
  await expect(headerBadge).toBeVisible()
  await expect(headerBadge).toHaveText('1')
  await button(center, '标为已读').click()
  await expect(center).toContainText('暂无未读通知')
  await expect(headerBadge).toBeHidden()
  expect(query(`
    ${model}
    model.forum_in_app_notifications.countDocuments({_id:${JSON.stringify(foreign)},ReadAtUtc:null})
  `)).toBe('1')
  await page.setViewportSize(original)
  console.log('PASS narrow filters, persisted unread page, protected recipients and manual refresh after a new reward is released')
}
