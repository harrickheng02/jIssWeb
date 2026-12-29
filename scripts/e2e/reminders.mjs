import { createServer } from 'node:http'
import { once } from 'node:events'
import { chromium, expect as assertion } from 'playwright/test'
import { withStack } from './stack.mjs'

const expect = assertion.configure({ timeout: 15_000 })
const button = (root, name) => root.getByRole('button', { name, exact: true })
const model = "const model = db.getSiblingDB('jissweb_model')"
const heated = '这是一条用于核对交流语气的测试回复。'
const personal = '这是一篇用于核对交流对象的测试正文。'

async function publish(page, title, body) {
  await button(page, '立即发帖').click()
  const dialog = page.getByRole('dialog', { name: '发帖' })
  await dialog.locator('input[maxlength="200"]').fill(title)
  await dialog.locator('textarea').fill(body)
  await button(dialog, '发布').click()
  await expect(page).toHaveURL(/\/posts\/[^/]+$/)
  await expect(page.locator('h1.post-title')).toHaveText(title)
  return new URL(page.url()).pathname
}

async function fits(page, selector) {
  await expect(page.locator(selector)).toBeVisible()
  const overflow = await page.locator(selector).evaluate(node =>
    Math.max(node.scrollWidth - node.clientWidth, document.documentElement.scrollWidth - window.innerWidth))
  expect(overflow).toBeLessThanOrEqual(1)
}

// Exercise the real HTTP classifier and private feedback path without installing a third-party credential.
export async function checkReminders(register, login) {
  const seen = []
  const server = createServer(async (req, res) => {
    try {
      if (req.method !== 'POST' || req.url !== '/chat/completions') throw new Error()
      const parts = []
      for await (const part of req) parts.push(part)
      const { messages } = JSON.parse(Buffer.concat(parts).toString())
      if (messages.length !== 2 || !messages[0].content.includes('personal_attack|heated_language')) throw new Error()
      const body = messages[1].content
      const verdict = body.endsWith(heated) ? 'heated_language' : body.endsWith(personal) ? 'personal_attack' : 'ok'
      seen.push(verdict)
      const content = JSON.stringify({ verdict, confidence: 0.96, reason: 'fixture-private-model-output' })
      res.writeHead(200, { 'content-type': 'application/json' }).end(JSON.stringify({ choices: [{ message: { content } }] }))
    } catch { res.writeHead(400).end() }
  })
  server.listen(0, '127.0.0.1')
  await once(server, 'listening')
  const seed = query => {
    const baseUrl = 'http://127.0.0.1:' + server.address().port
    expect(query(`
      ${model}
      model.agent_llm_profiles.insertOne({_id:'only-local', Name:'offline', Enabled:true, CreatedAtUtc:new Date(),
        BaseUrl:${JSON.stringify(baseUrl)}, ApiKey:'synthetic-only', Model:'test'}).acknowledged
    `)).toBe('true')
  }
  try {
    await withStack(async stack => {
      const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined })
      const errors = []
      const session = async width => {
        const context = await browser.newContext({ hasTouch: true, viewport: { width, height: 900 } })
        context.setDefaultTimeout(15_000)
        context.on('page', page => page.on('pageerror', error => errors.push(error.name)))
        return context.newPage()
      }
      try {
        const { base, query } = stack
        const op = await session(1360)
        await register(op, stack)
        const thread = await publish(op, '一起讨论社区交流', '普通讨论正文。')
        await op.context().close()

        const writer = await session(1360)
        await register(writer, stack, 'writer@example.test')
        await writer.goto(base + thread)
        const form = writer.locator('.reply-form')
        await form.locator('textarea').fill(heated)
        const [response] = await Promise.all([
          writer.waitForResponse(r => r.request().method() === 'POST' && new URL(r.url()).pathname.endsWith('/replies')),
          button(form, '发表回复').click(),
        ])
        const reply = (await response.json()).data
        expect(reply.state).toBe('published')
        expect(JSON.stringify(reply)).not.toMatch(/heated_language|private-model-output|reminder/i)
        await expect(writer.locator('.reply-row')).toContainText(heated)
        await writer.goto(base + '/')
        const ownPost = await publish(writer, '欢迎核对交流对象', personal)
        expect(seen).toEqual(['ok', 'heated_language', 'personal_attack'])
        await writer.goto(base + '/moderation/reminders')
        await expect(writer).toHaveURL(base + '/')
        await writer.setViewportSize({ width: 320, height: 800 })
        const inbox = base + '/notifications?category=system'
        const [notifications] = await Promise.all([
          writer.waitForResponse(r => new URL(r.url()).pathname === '/api/forum/notifications'),
          writer.goto(inbox),
        ])
        expect(notifications.headers()['cache-control']).toContain('no-store')
        const records = (await notifications.json()).data
        expect(records.totalCount).toBe(2)
        expect(JSON.stringify(records)).not.toMatch(/confidence|only-local|private-model-output|actorSub/i)
        const card = writer.locator('.notification-card').filter({ hasText: '一起讨论社区交流' }).first()
        await expect(card).toContainText('不计入账号处罚')
        await expect(card).toContainText('过激')
        await expect(card.getByRole('link')).toHaveAttribute('href', thread + '?reply=' + reply.id)
        await button(card, '没帮助').tap()
        await expect(card).toContainText('已反馈')
        await button(card, '申请复核').tap()
        await card.getByLabel('引用他人的话').check()
        await fits(writer, '.notifications-page')
        await button(card, '提交复核').press('Enter')
        await expect(card).toContainText('等待复核')
        console.log('PASS loopback classifier, both reminder categories, private mobile feedback and keyboard request')

        expect(query('db.users.updateOne({Email:"journey@example.test", EmailVerifiedAtUtc:{$ne:null}},{$set:{ForumRole:"admin"}}).matchedCount')).toBe('1')
        const reviewer = await session(1360)
        await login(reviewer, base)
        await reviewer.goto(inbox)
        await expect(reviewer.locator('.notifications-page')).toContainText('暂无系统通知')
        await reviewer.goto(base + '/notifications?category=replies')
        await expect(reviewer.locator('.notification-card')).toHaveCount(1)
        await expect(reviewer.locator('.notification-card a')).toHaveAttribute('href', thread + '?reply=' + reply.id)
        await reviewer.goto(base + '/moderation/audit')
        await reviewer.getByRole('tab', { name: '交流提醒' }).click()
        const review = reviewer.locator('.review')
        await expect(review).toHaveCount(1)
        await expect(review).toContainText(heated)
        await expect(review).toContainText('引用他人的话')
        await expect(review).toContainText('没帮助')
        await expect(review).toContainText('96%')
        const stale = await reviewer.context().newPage()
        await stale.goto(base + '/moderation/reminders')
        await expect(stale.locator('.review')).toHaveCount(1)
        await reviewer.setViewportSize({ width: 390, height: 844 })
        await fits(reviewer, '.reminders')
        await button(review, '维持提醒').tap()
        await expect(reviewer.locator('.reminders')).toContainText('已维持提醒')
        const [collision] = await Promise.all([
          stale.waitForResponse(r => new URL(r.url()).pathname.endsWith('/withdraw')),
          button(stale.locator('.review'), '撤销提醒').click(),
        ])
        expect(collision.status()).toBe(409)
        await expect(stale.locator('.reminders')).toContainText('状态已变化')
        await expect(stale.locator('.review')).toHaveCount(0)
        await stale.close()
        await button(reviewer, '已维持').tap()
        await button(review, '撤销提醒').tap()
        await expect(reviewer.locator('.reminders')).toContainText('已撤销提醒')
        await button(reviewer, '已发出').tap()
        await expect(review).toContainText(personal)
        await button(review, '撤销提醒').tap()
        await expect(reviewer.locator('.reminders')).toContainText('暂无已发出的提醒')
        await button(reviewer, '已撤销').tap()
        await expect(review).toHaveCount(2)
        await expect(button(review, '撤销提醒')).toHaveCount(0)
        await fits(reviewer, '.reminders')
        console.log('PASS private moderator scope, normal OP notice, stale review conflict and one-click withdrawal')

        await writer.reload()
        const archive = writer.locator('.notification-card')
        await expect(archive).toHaveCount(5)
        await expect(archive.filter({ hasText: '已撤销' })).toHaveCount(5)
        await expect(button(writer, '申请复核')).toHaveCount(0)
        await fits(writer, '.notifications-page')
        await card.getByRole('link').press('Enter')
        await expect(writer.locator('.reply-row--highlight')).toContainText(heated)
        const guest = await session(390)
        await guest.goto(base + ownPost)
        await expect(guest.locator('h1.post-title')).toHaveText('欢迎核对交流对象')
        await expect(guest.locator('body')).not.toContainText('交流提醒')
        await guest.goto(base + thread)
        await expect(guest.locator('.reply-row')).toContainText(heated)
        await expect(guest.locator('.reply-row')).not.toContainText('提醒')
        const stored = JSON.parse(query(`
          ${model}
          const notices=model.forum_in_app_notifications
          const decisions=model.forum_moderation_audit.find({Action:/^reminder\\./}).toArray()
          JSON.stringify({
            published:model.forum_posts.countDocuments({State:'published'}),
            publicReplies:model.forum_replies.countDocuments({State:'published'}),
            reminders:notices.countDocuments({Type:'DiscussionReminder','Reminder.Status':'withdrawn'}),
            feedback:notices.countDocuments({'Reminder.Feedback':'unhelpful','Reminder.ReviewReason':'quotation'}),
            results:notices.countDocuments({Type:'DiscussionReminderResult'}),
            pending:notices.countDocuments({'Reminder.Decisions.Pending':true}),
            actions:decisions.map(d=>d.Action).sort(),
            penalties:db.user_sanctions.countDocuments({}),
            points:model.user_points_transactions.countDocuments({}),
            hidden:model.forum_moderation_queue.countDocuments({})
          })
        `))
        expect(stored).toEqual({
          published: 2, publicReplies: 1, reminders: 2, feedback: 1, results: 3, pending: 0,
          actions: ['reminder.uphold', 'reminder.withdraw', 'reminder.withdraw'], penalties: 0, points: 0, hidden: 0,
        })
        console.log('PASS latest outcome, original reply deep link, decision audits and no sanctions, points or hidden posts')

        const editReply = async body => {
          await button(writer.locator('.reply-row'), '编辑').click()
          await writer.getByPlaceholder('编辑回复内容…').fill(body)
          await button(writer.locator('.reply-edit-actions'), '保存').click()
          await expect(writer.locator('.reply-body')).toHaveText(body)
        }
        await editReply('第二版。' + heated)
        await writer.goto(inbox)
        const newReminder = archive.filter({ has: button(writer, '申请复核') })
        await expect(newReminder).toHaveCount(1)
        await button(newReminder, '申请复核').click()
        const open = archive.filter({ has: button(writer, '提交复核') })
        await open.getByLabel('缺少上下文').check()
        await button(open, '提交复核').click()
        await expect(archive.filter({ hasText: '等待复核' })).toHaveCount(1)
        await button(reviewer, '待复核').click()
        await expect(review).toContainText('第二版。' + heated)
        await writer.goto(base + thread)
        await editReply('第三版。换一种说法讨论。')
        const [changed] = await Promise.all([
          reviewer.waitForResponse(r => new URL(r.url()).pathname.endsWith('/uphold')),
          button(review, '维持提醒').click(),
        ])
        expect(changed.status()).toBe(409)
        expect((await changed.json()).code).toBe('TARGET_UNAVAILABLE')
        await expect(review).toContainText('原文已修改')
        await expect(review).not.toContainText(/第二版|第三版/)
        await expect(button(review, '维持提醒')).toHaveCount(0)
        await button(review, '撤销提醒').click()
        await expect(reviewer.locator('.reminders')).toContainText('暂无待复核的提醒')
        await writer.goto(inbox)
        await expect(archive).toHaveCount(7)
        await expect(archive.filter({ hasText: '原文已修改' })).toHaveCount(5)
        await expect(archive.filter({ hasText: '原文已修改' }).getByRole('link')).toHaveCount(0)
        await expect(archive.filter({ hasText: '已撤销' })).toHaveCount(7)
        expect(seen).toEqual(['ok', 'heated_language', 'personal_attack', 'heated_language', 'ok'])
        console.log('PASS reclassified reply, old source rejected before uphold and changed-version links removed')
        expect(errors).toEqual([])
      } finally { await browser.close() }
    }, { seed, localModeration: true })
  } finally {
    server.close()
    server.closeAllConnections()
    await once(server, 'close')
  }
}
