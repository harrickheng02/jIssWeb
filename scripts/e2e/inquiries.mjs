import { expect as assertion } from 'playwright/test'

const expect = assertion.configure({ timeout: 15_000 })
const model = "const model = db.getSiblingDB('jissweb_model')"

// Run after the real purchase and reply. Use that pair of synthetic accounts to
// reproduce a page boundary and an elapsed deadline without waiting a day.
export async function checkInboxHistory(page, { query, base }, errors) {
  expect(query(`
    ${model}
    const answered = model.arena_inquiry_tasks.findOne({Responded:true})
    const author = model.forum_posts.findOne({_id:answered.InquiryPostId}).AuthorSubId
    const now = Date.now()
    for (let i = 0; i <= 12; i++) {
      const post = 'inbox-' + i
      const end = new Date(now + (i === 0 ? -1 : i) * 3600000)
      const created = new Date(end.getTime() - 86400000)
      model.forum_posts.insertOne({_id:post, AuthorSubId:author, State:'published', IsInquiry:true,
        Title:'公开质询', Body:'合成质询 ' + i, CreatedAtUtc:created, RepliesLocked:i===1})
      model.arena_inquiry_tasks.insertOne({_id:ObjectId().toHexString(), InquiryPostId:post,
        Responded:false, TargetUserId:answered.TargetUserId, CreatedAtUtc:created, RespondByUtc:end})
      if (i===0 || i===2) model.forum_replies.insertOne({_id:ObjectId().toHexString(),
        PostId:post, AuthorSubId:answered.TargetUserId, State:'pending_review', Body:'仅作者可见的待审回复',
        CreatedAtUtc:new Date(Math.min(now, end.getTime() - 1))})
    }
    model.arena_inquiry_tasks.countDocuments({Responded:false})
  `)).toBe('13')

  await page.setViewportSize({ width: 320, height: 760 })
  await page.goto(base + '/me/inquiries')
  const inbox = page.getByRole('region', { name: '收到的质询' })
  const rows = inbox.locator('li')
  const more = inbox.getByRole('button', { name: '加载更多' })
  await expect(rows).toHaveCount(10)
  await expect(rows.first()).toContainText('已锁定')
  await expect(rows.nth(1)).toContainText('回复待审')
  await expect(inbox.getByRole('link', { name: '去回复' })).toHaveCount(8)
  await expect(rows.last()).toContainText('合成质询 10')
  expect(query(`
    ${model}
    model.forum_posts.updateOne({_id:'inbox-10'}, {$set:{State:'deleted'}}).modifiedCount
  `)).toBe('1')
  const [stale] = await Promise.all([
    page.waitForResponse(response => response.url().includes('inquiries?') && response.status() === 400),
    more.click(),
  ])
  expect((await stale.json()).code).toBe('INVALID_INQUIRY_PAGE')
  expect(errors.shift()).toBe('400 /api/arena/skills/inquiries')
  await expect(rows.last()).toContainText('合成质询 11')
  await expect(inbox).not.toContainText('合成质询 10')
  await more.click()
  await expect(rows).toHaveCount(11)
  await expect(rows.last()).toContainText('合成质询 12')
  await expect(more).toHaveCount(0)
  await inbox.getByRole('link', { name: '已到期', exact: true }).click()
  await expect(rows).toHaveCount(1)
  await expect(rows).toContainText('按时提交，回复待审')
  await expect(inbox).not.toContainText('仅作者可见的待审回复')
  await expect(inbox.getByRole('link', { name: '去回复' })).toHaveCount(0)
  await inbox.getByRole('link', { name: '查看原帖' }).click()
  await expect(page.locator('.inquiry-status')).toContainText('审核通过后仍计为回应')
  await expect(page.locator('.inquiry-status button')).toHaveCount(0)
  console.log('PASS hidden pagination cursor, locked thread and pending answers before and after the deadline')
}
