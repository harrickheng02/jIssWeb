import { checkAuthorSeason } from './seasons.mjs'
import { expect as assertion } from 'playwright/test'

const expect = assertion.configure({ timeout: 15_000 })
const button = (root, name) => root.getByRole('button', { name, exact: true })
const card = (root, name) => root.getByRole('article').filter({ has: root.page().getByRole('heading', { name, exact: true }) })
const model = "const model = db.getSiblingDB('jissweb_model')"
const question = '你在第一条回复中提到的想法，可以多说几句吗？'

// Seed published batches and source events in the isolated DB. The hosted consumer
// must deserialize the producer's timestamp and make actual ledger entries.
export function seedPoints({ query }, postId, hit = true) {
  const n = hit ? 6 : 2
  expect(query(`
    ${model}
    const user = model.forum_posts.findOne({_id:${JSON.stringify(postId)}}).AuthorSubId
    const type = ${JSON.stringify(hit ? 'accusation_hit' : 'accusation_miss')}
    model.arena_reveal_jobs.updateOne({WeekKey:'fixture'}, {$setOnInsert:{_id:ObjectId().toHexString(),State:'completed',PublishedAtUtc:new Date(),DeliveredAtUtc:new Date()}}, {upsert:true})
    const events = Array.from({length:${n}}, (_, index) => ({
      _id: ObjectId().toHexString(), EventId:type + '-' + index, UserId:user,
      Type:type, Delta:${hit ? 50 : -5}, TargetUserId:'fixture-' + index,
      AccusationId:'accusation-' + type + index, WeekId:'fixture', OccurredAt:new Date(), NotifyEligible:${hit},
    }))
    Object.keys(model.arena_points_events.insertMany(events).insertedIds).length
  `)).toBe(String(n))
}

async function awaitBalance({ query }, value) {
  await expect.poll(() => query(`
    ${model}
    model.user_points_ledger.findOne({})?.Balance ?? -1
  `), { timeout: 45_000, intervals: [1000, 3000, 5000] }).toBe(String(value))
}

export async function checkPostAuthor(page) {
  const original = page.viewportSize()
  await page.setViewportSize({ width: 390, height: 844 })
  const url = page.url()
  await button(page.locator('.report-bar'), '侦探技能').tap()
  const dialog = page.getByRole('dialog', { name: '侦探技能' })
  await expect(dialog.locator('.recipient')).toContainText('测试作者')
  await expect(dialog.locator('.wallet')).toContainText('0 积分')
  await expect(button(dialog, '怀疑是 AI？')).toBeVisible()
  await expect(button(dialog, '还差 30 分')).toBeDisabled()
  await expect(button(dialog, '扫描一次')).toHaveCount(0)
  await expect(page).toHaveURL(url)
  expect(await dialog.evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1)
  await dialog.locator('.el-dialog__headerbtn').tap()
  await expect(dialog).toBeHidden()
  await page.setViewportSize(original)
  console.log('PASS mobile author selection and empty personal inventory')
}

async function buy(dialog, name, count, balance) {
  const item = card(dialog, name)
  await button(item, count === 1 ? '购买一次' : '再买一次').click()
  await button(item, '确认购买').click()
  await expect(item).toContainText('可用 ' + count + ' 次')
  await expect(dialog.locator('.wallet')).toContainText(balance + ' 积分')
}

async function recoverPurchases(page, dialog, errors) {
  const path = '/api/accounting/skills/purchase'
  const orders = '/api/accounting/skills/orders/'
  const sent = []
  const observe = req => {
    if (new URL(req.url()).pathname === path) sent.push(req.postDataJSON())
  }
  page.on('request', observe)

  // Deliver to the real service twice with the same key. Lose the reply to the
  // browser. It must confirm via GET without requesting another purchase.
  let first, replay
  await page.route('**' + path, async route => {
    first = await route.fetch()
    replay = await route.fetch()
    await route.abort('failed')
  }, { times: 1 })
  const [confirmed] = await Promise.all([
    page.waitForResponse('**' + orders + '*'),
    buy(dialog, '行为扫描', 1, 270),
  ])
  expect(sent).toEqual([{ skillId: 'behavior_scan', orderId: expect.any(String) }])
  expect(confirmed.request().method()).toBe('GET')
  expect(new URL(confirmed.url()).pathname).toBe(orders + sent[0].orderId)
  expect(confirmed.headers()['cache-control']).toContain('no-store')
  expect(first.headers()['cache-control']).toContain('no-store')
  const receipt = (await first.json()).data
  expect(receipt).toEqual({
    ...sent[0], name: '行为扫描', price: 30, balanceAfter: 270,
    status: 'available', purchasedAtUtc: expect.any(String),
  })
  expect((await replay.json()).data).toEqual(receipt)
  expect((await confirmed.json()).data).toEqual(receipt)
  expect(errors.shift()).toBe('failed ' + path)

  // This time the request never reaches the service. Close and reopen the shop
  // and require a new confirmation for the original key before accepting it.
  const scan = card(dialog, '行为扫描')
  await page.route('**' + path, route => route.abort('failed'), { times: 1 })
  await button(scan, '再买一次').click()
  await button(scan, '确认购买').click()
  await expect(button(scan, '重试原单')).toBeEnabled()
  expect(sent).toHaveLength(2)
  expect(sent[1].orderId).not.toBe(sent[0].orderId)
  expect(errors.splice(0)).toEqual(['failed ' + path, '404 ' + orders + sent[1].orderId])
  await dialog.locator('.el-dialog__headerbtn').click()
  await expect(dialog).toBeHidden()
  await button(page.locator('.reply-row'), '侦探技能').click()
  await button(scan, '重试原单').click()
  await expect(scan).toContainText('若上次未扣款')
  expect(errors.splice(0)).toEqual(['404 ' + orders + sent[1].orderId])
  expect(sent).toHaveLength(2)
  await button(scan, '确认重试').click()
  await expect(scan).toContainText('可用 2 次')
  await expect(dialog.locator('.wallet')).toContainText('240 积分')
  expect(sent).toHaveLength(3)
  expect(sent[2]).toEqual(sent[1])
  page.off('request', observe)
  console.log('PASS lost receipt, real duplicate delivery, read-only lookup and explicit retry after reopening')
  return sent[0].orderId
}

async function recoverShield(page, dialog, { query }) {
  const shield = card(dialog, '免死护盾')
  const path = '/api/accounting/skills/purchase'
  const purchases = []
  const observe = req => { if (new URL(req.url()).pathname === path) purchases.push(req.postDataJSON()) }
  page.on('request', observe)
  // Block the actual receipt write in this throwaway database after the debit.
  const validator = rule => query(model + '; model.runCommand({collMod:"user_points_transactions",validator:' + rule + '}).ok')
  expect(validator('{Type:{$ne:"skill_purchase:death_shield"}}')).toBe('1')
  try {
    await button(shield, '购买一次').click()
    const [response] = await Promise.all([
      page.waitForResponse('**' + path),
      button(shield, '确认购买').click(),
    ])
    expect(response.status()).toBe(200)
    expect((await response.json()).data).toMatchObject({
      ...purchases[0], price: 50, balanceAfter: 190, status: 'processing',
    })
    await expect(button(shield, '核对订单')).toBeEnabled()
    await expect(shield).toContainText('正在发放')
    await expect(shield).toContainText('可用 0 次')
    await expect(dialog.locator('.wallet')).toContainText('190 积分')
    expect(query(model + '; model.user_skill_inventory.countDocuments({SkillId:"death_shield",GrantPending:true,Consumed:true})')).toBe('1')
    expect(query(model + '; model.user_points_transactions.countDocuments({Type:"skill_purchase:death_shield"})')).toBe('0')
  } finally {
    expect(validator('{}')).toBe('1')
  }
  // No further clicks or POST. The hosted recovery worker and the shop do the rest.
  await expect(shield).toContainText('可用 1 次', { timeout: 55_000 })
  await expect(shield).not.toContainText('正在发放')
  await expect(dialog.locator('.wallet')).toContainText('190 积分')
  page.off('request', observe)
  expect(purchases).toEqual([{ skillId: 'death_shield', orderId: expect.any(String) }])
  expect(query(model + '; model.user_points_transactions.countDocuments({Type:"skill_purchase:death_shield",BalanceAfter:190})')).toBe('1')
  console.log('PASS paid but unavailable shield, background fulfillment and automatic refresh without another POST')
}

async function checkOrderHistory(page, shop, orderId, target) {
  const history = shop.getByRole('region', { name: '购买记录' })
  await expect(history.locator('li')).toHaveCount(4)
  await expect(history.getByText('已使用', { exact: true })).toHaveCount(3)
  await expect(history.getByText('可使用', { exact: true })).toHaveCount(1)
  await expect(history).not.toContainText(target)
  const original = page.viewportSize()
  await page.setViewportSize({ width: 320, height: 800 })
  const row = history.locator('li').filter({ hasText: orderId })
  await expect(row).toContainText('付款后余额 270')
  await row.locator('summary').click()
  await expect(row.getByText(orderId, { exact: true })).toBeVisible()
  expect(await shop.evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1)
  await page.setViewportSize(original)
  console.log('PASS narrow purchase history, original balance and live consumption status')
}

export async function useSkills(page, stack, postId, errors) {
  await awaitBalance(stack, 300)
  const url = stack.base + '/posts/' + postId
  await page.goto(url)
  await expect(button(page.locator('.report-bar'), '侦探技能')).toHaveCount(0)
  await button(page.locator('.reply-row'), '侦探技能').click()
  const dialog = page.getByRole('dialog', { name: '侦探技能' })
  await expect(dialog.locator('.recipient')).toContainText('测试读者')
  await expect(dialog.locator('.wallet')).toContainText('300 积分')
  await expect(page).toHaveURL(url)
  const orderId = await recoverPurchases(page, dialog, errors)
  await recoverShield(page, dialog, stack)
  await buy(dialog, '公开质询', 1, 110)
  seedPoints(stack, postId, false)
  let accusations = 0
  const count = req => { if (new URL(req.url()).pathname === '/api/arena/accusations') accusations++ }
  page.on('request', count)
  const [scan] = await Promise.all([
    page.waitForResponse('**/api/arena/skills/behavior-scan'),
    button(dialog, '扫描一次').click(),
  ])
  expect(scan.request().method()).toBe('POST')
  expect(new URL(scan.url()).search).toBe('')
  expect(scan.headers()['cache-control']).toContain('no-store')
  const target = scan.request().postDataJSON().targetUserId
  expect(typeof target).toBe('string')
  expect(JSON.stringify(await scan.json())).not.toContain(target)
  await expect(card(dialog, '行为扫描')).toContainText('可用 1 次')
  await expect(dialog.locator('.words')).toContainText('读者')
  await expect(dialog).not.toContainText(target)

  const mark = button(card(dialog, '行为扫描'), '怀疑是 AI？')
  await mark.click()
  const confirm = page.locator('.arena-accuse-confirm')
  await button(confirm, '取消').click()
  await expect(confirm).toBeHidden()
  expect(accusations).toBe(0)
  const notificationCount = () => stack.query(model + '; model.forum_in_app_notifications.countDocuments({})')
  const before = notificationCount()
  await mark.click()
  const [silent] = await Promise.all([
    page.waitForResponse('**/api/arena/accusations'),
    button(confirm, '确认标记').click(),
  ])
  expect(silent.status()).toBe(200)
  expect(silent.request().postDataJSON()).toEqual({ targetUserId: target })
  expect(JSON.stringify(await silent.json())).not.toContain(target)
  await expect(page.getByText('已收到你的反馈', { exact: true })).toBeVisible()
  page.off('request', count)
  expect(accusations).toBe(1)
  expect(notificationCount()).toBe(before)
  expect(stack.query(model + '; model.arena_accusations.countDocuments({})')).toBe('1')
  console.log('PASS Chinese terms, explicit anonymous action, cancellation and no notification')

  await dialog.locator('textarea').fill(question)
  const [inquiry] = await Promise.all([
    page.waitForResponse('**/api/arena/skills/public-inquiry'),
    button(dialog, '发布质询').click(),
  ])
  expect(inquiry.request().postDataJSON()).toEqual({ targetUserId: target, question })
  const result = (await inquiry.json()).data
  expect(result).toEqual({ state: 'published', postId: expect.any(String) })
  await expect(card(dialog, '公开质询')).toContainText('可用 0 次')
  await dialog.getByRole('link', { name: '查看帖子' }).click()
  const post = stack.base + '/posts/' + result.postId
  await expect(page).toHaveURL(post)
  await expect(page.locator('.post-body')).toHaveText(question)
  await expect(page.locator('.inquiry-status')).toHaveCount(0)
  await expect(page.locator('.post-card')).not.toContainText(target)
  console.log('PASS two purchases, one scan, public inquiry and post without recipient disclosure')

  // One shield waives the first miss. Only the second miss debits five points.
  await awaitBalance(stack, 105)
  await page.goto(stack.base + '/skills')
  const shop = page.locator('.skill-shop')
  await expect(shop.locator('.wallet')).toContainText('105 积分')
  await expect(card(shop, '行为扫描')).toContainText('可用 1 次')
  await expect(card(shop, '免死护盾')).toContainText('可用 0 次')
  await checkOrderHistory(page, shop, orderId, target)
  await shop.getByRole('link', { name: '积分明细' }).click()
  await expect(page).toHaveURL(stack.base + '/me/points')
  const panel = page.locator('.points-panel')
  await expect(panel).toContainText('105 积分')
  await expect(panel.locator('li')).toHaveCount(10)
  await expect(panel.getByText('购买行为扫描', { exact: true })).toHaveCount(2)
  await expect(panel.getByText('指认失误', { exact: true })).toHaveCount(1)
  await button(panel, '加载更多').click()
  await expect(panel.locator('li')).toHaveCount(11)
  await expect(button(panel, '加载更多')).toHaveCount(0)
  await expect(panel).not.toContainText(target)
  console.log('PASS automatic shield, remaining inventory and paged purchase history')
  await checkAuthorSeason(page, stack)
  await page.getByRole('menuitem', { name: '收到的质询' }).click()
  await expect(page).toHaveURL(stack.base + '/me/inquiries')
  await expect(page.getByRole('region', { name: '收到的质询' })).toContainText('暂无进行中的质询')
  await expect(page.locator('.inbox')).not.toContainText(question)
  console.log('PASS the sender cannot view a recipient inbox even as an administrator')
  return { post, orderId }
}

export async function answerInquiry(page, { base, query }, { post, orderId }) {
  await page.goto(base + '/notifications')
  const notice = page.locator('.notification-card').filter({ hasText: '向你发起了公开质询' })
  await expect(notice).toHaveCount(1)
  const original = page.viewportSize()
  const inbox = page.getByRole('region', { name: '收到的质询' })
  const openList = page.getByRole('link', { name: '收到的质询', exact: true })
  const tabs = inbox.getByRole('navigation', { name: '质询分类' })
  await expect(notice).toHaveClass(/is-unread/)
  await page.setViewportSize({ width: 320, height: 760 })
  const [received] = await Promise.all([
    page.waitForResponse('**/api/arena/skills/inquiries?*'),
    openList.click(),
  ])
  expect(received.status()).toBe(200)
  expect(received.request().method()).toBe('GET')
  expect(received.headers()['cache-control']).toContain('no-store')
  expect((await received.json()).data.items).toEqual([{
    postId: new URL(post).pathname.split('/').at(-1), question, status: 'open', respondByUtc: expect.any(String),
  }])
  await expect(page).toHaveURL(base + '/me/inquiries')
  await expect(inbox.locator('li')).toHaveCount(1)
  await expect(inbox).toContainText(question)
  await expect(inbox.getByRole('link', { name: '去回复' })).toBeVisible()
  await expect(tabs.locator('[aria-current="page"]')).toHaveCount(1)
  expect(await page.locator('html').evaluate(el => el.scrollWidth - el.clientWidth)).toBeLessThanOrEqual(1)
  await tabs.getByRole('link', { name: '已到期' }).click()
  await expect(inbox).toContainText('暂无已到期的质询')
  await page.goto(base + '/notifications')
  await expect(notice).toHaveClass(/is-unread/)
  await page.setViewportSize(original)
  await notice.getByRole('link').click()
  await expect(page).toHaveURL(post)
  await expect(page.locator('.post-body')).toHaveText(question)
  const form = page.locator('.reply-form')
  const status = page.locator('.inquiry-status')
  await expect(status.locator('time')).toBeVisible()
  await button(status, '去回复').click()
  await expect(form.locator('textarea')).toBeFocused()
  // 打开质询通知只标记这一条，仍须在原帖实际回应。
  await page.goto(base + '/notifications')
  await expect(notice).toHaveCount(1)
  await expect(notice).not.toHaveClass(/is-unread/)
  await openList.click()
  await expect(inbox).toContainText(question)
  await inbox.getByRole('link', { name: '去回复' }).click()
  await expect(page).toHaveURL(post + '#reply')
  await expect(form.locator('textarea')).toBeFocused()
  await expect(form.locator('textarea')).toHaveValue('')
  await expect(page.locator('.reply-row')).toHaveCount(0)
  console.log('PASS separate read state, narrow private inquiry inbox and focus after rechecking eligibility')
  const answer = '我想补充一些当时参与讨论的细节。'
  await form.locator('textarea').fill(answer)
  await button(form, '发表回复').click()
  await expect(page.locator('.reply-row')).toContainText(answer)
  await expect(status).toContainText('你已回应')
  await page.reload()
  await expect(status).toContainText('你已回应')
  const id = JSON.stringify(new URL(post).pathname.split('/').at(-1))
  expect(query(`
    ${model}
    const task = model.arena_inquiry_tasks.findOne({InquiryPostId:${id}, Responded:true})
    const reader = model.forum_replies.findOne({PostId:${id}, State:'published'}).AuthorSubId
    if (!task || task.TargetUserId !== reader || task.RespondByUtc-task.CreatedAtUtc !== 86400000)
      throw new Error('Inquiry response not recorded')
    model.forum_in_app_notifications.countDocuments({Type:'ArenaInquiry',PostId:${id},RecipientSubId:reader})
  `)).toBe('1')
  const header = page.locator('header.topbar')
  await button(header, '账号菜单').click()
  await header.getByRole('link', { name: '侦探积分' }).click()
  await expect(page).toHaveURL(base + '/me/points')
  await expect(page.locator('.points-panel')).toContainText('暂无积分流水')
  await expect(page.locator('.earn-hint')).toContainText('指认命中')
  await page.getByRole('menuitem', { name: '收到的质询' }).click()
  await expect(inbox).toContainText('暂无进行中的质询')
  await tabs.getByRole('link', { name: '已回应' }).click()
  await expect(inbox.locator('li')).toHaveCount(1)
  await expect(inbox.locator('li')).toContainText(question)
  await expect(inbox.getByRole('link', { name: '去回复' })).toHaveCount(0)
  await page.reload()
  await expect(inbox.locator('li')).toContainText(question)
  await inbox.getByRole('link', { name: '查看原帖' }).click()
  await expect(page).toHaveURL(post)
  await expect(status).toContainText('你已回应')
  console.log('PASS answered inquiry moved to history and kept its state after reload')
  await button(header, '账号菜单').click()
  let foreign
  await page.route('**/api/accounting/skills/orders?*', async route => {
    foreign = await route.fetch({ url: base + '/api/accounting/skills/orders/' + orderId })
    await route.continue()
  }, { times: 1 })
  await header.getByRole('link', { name: '技能商店' }).click()
  await expect(page).toHaveURL(base + '/skills')
  await expect(page.locator('.wallet')).toContainText('0 积分')
  await expect(page.getByText('可用 0 次', { exact: true })).toHaveCount(3)
  await expect(page.locator('.earn-hint')).toContainText('指认命中')
  await expect(page.getByRole('region', { name: '购买记录' })).toContainText('暂无购买记录')
  expect(foreign.status()).toBe(404)
  expect((await foreign.json()).code).toBe('ORDER_NOT_FOUND')
  expect(await foreign.text()).not.toContain(orderId)
  await page.getByRole('link', { name: '去论坛' }).click()
  await expect(page).toHaveURL(base + '/')
  console.log('PASS recipient opens the only notice, responds and retains a separate inventory')
}
