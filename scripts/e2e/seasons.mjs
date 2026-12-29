import { expect as assertion } from 'playwright/test'

const expect = assertion.configure({ timeout: 15_000 })
const model = "const model = db.getSiblingDB('jissweb_model')"
const view = page => page.getByRole('region', { name: '侦探赛季', exact: true })
const button = (root, name) => root.getByRole('button', { name, exact: true })
const link = (root, name) => root.getByRole('link', { name, exact: true })
const seasonPath = '/api/accounting/points/seasons'

// Only the throwaway MongoDB is available here. The hosted worker, not the test,
// must close the previous quarter before either synthetic user opens the page.
export function seedSeasonHistory(query) {
  expect(query(`
    ${model}
    const row = (user, month, delta, balance) => ({
      TxId: ObjectId().toHexString(), UserId:user, BalanceAfter:balance, Delta:delta,
      OccurredAtUtc:new Date(Date.UTC(2024,month-1,7)), Type:delta>0?'accusation_hit':'accusation_miss',
    })
    Object.keys(model.user_points_transactions.insertMany([
      row('old-hunter-a',10,75,75), row('old-hunter-a',11,-5,70), row('old-hunter-b',12,70,70),
    ]).insertedIds).length
  `)).toBe('3')
}

async function statement(page, action) {
  const [response] = await Promise.all([
    page.waitForResponse(res => new URL(res.url()).pathname === seasonPath),
    action(),
  ])
  expect(response.status()).toBe(200)
  expect(response.headers()['cache-control']).toContain('no-store')
  const { data } = await response.json()
  expect(JSON.stringify(data)).not.toMatch(/userId|target|eventId|balance|nickname|old-hunter|private-source|txId/i)
  for (const group of data.leaders) expect(Object.keys(group).sort()).toEqual(['players', 'rank', 'score'])
  await expect(view(page).locator('.period')).toBeVisible()
  return data
}

async function fits(page) {
  const board = view(page)
  await expect(board).toBeVisible()
  const overflow = await board.evaluate(el => Math.max(
    el.scrollWidth - el.clientWidth, document.documentElement.scrollWidth - innerWidth,
  ))
  expect(overflow).toBeLessThanOrEqual(1)
}

export async function checkAuthorSeason(page, { base }) {
  const board = view(page)
  const live = await statement(page, () => link(page.locator('.points-panel'), '侦探赛季').click())
  await expect(page).toHaveURL(base + '/me/seasons')
  expect(live.mine).toEqual({ score: 295, earned: 300, deducted: 5, rank: 1, hits: 6, penalties: 1 })
  await expect(board.locator('.headline')).toContainText('+295')
  await expect(board.locator('tbody .me')).toHaveText('我')
  await expect(board).not.toContainText('105 积分')
  const quarter = await statement(page, () => link(board, '季度战绩').click())
  expect(quarter.mine).toEqual(live.mine)
  expect(quarter.months.reduce((total, month) => total + month.score, 0)).toBe(295)
  await expect(board.locator('.months a')).toHaveCount(quarter.months.length)
  await fits(page)
  await link(board, '积分明细').click()
  await expect(page.locator('.points-panel')).toContainText('105 积分')
  console.log('PASS season score counts real rewards and penalties, excludes purchases and waived mistakes')
}

export function queueLateResult({ query }, post) {
  const postId = JSON.stringify(new URL(post).pathname.split('/').at(-1))
  expect(query(`
    ${model}
    const reader = model.forum_replies.findOne({PostId:${postId}, State:'published'}).AuthorSubId
    model.arena_reveal_jobs.insertOne({_id:ObjectId().toHexString(), WeekKey:'late', State:'revealing'})
    model.arena_points_events.insertOne({
      _id:ObjectId().toHexString(), WeekId:'late', UserId:reader, Delta:65, Type:'accusation_hit',
      EventId:'private-source', TargetUserId:'private-target', AccusationId:'private-accusation',
      NotifyEligible:true, OccurredAt:new Date('2024-12-31T23:59:59.999Z'),
    }).acknowledged
  `)).toBe('true')
}

export async function checkReaderSeason(page, { base, query }) {
  const original = page.viewportSize()
  const board = view(page)
  const header = page.locator('header.topbar')
  await button(header, '账号菜单').click()
  await link(header, '侦探积分').click()
  await expect(page).toHaveURL(base + '/me/points')
  await expect(page.locator('.points-panel')).toContainText('暂无积分流水')
  await page.mouse.move(0, 0)
  await expect(link(header, '侦探积分')).toBeHidden()
  const live = await statement(page, async () => {
    await page.getByRole('menuitem', { name: '侦探赛季', exact: true }).click({ timeout: 6000 })
    await expect(page).toHaveURL(base + '/me/seasons', { timeout: 6000 })
  })
  expect(live.mine).toBeNull()
  expect(live.leaders).toEqual([{ score: 295, players: 1, rank: 1 }])
  await expect(board).toContainText('本期未参赛')
  await expect(board.locator('.headline')).toHaveCount(0)
  await expect(board.locator('.me')).toHaveCount(0)

  await page.setViewportSize({ width: 320, height: 780 })
  const historic = base + '/me/seasons?period=2024-Q4'
  await button(board, '选择月份').tap()
  await board.getByLabel('赛季月份').fill('2024-12')
  await statement(page, () => button(board, '查看月赛季').tap())
  const closed = await statement(page, () => link(board, '季度战绩').tap())
  expect(closed.status).toBe('archived')
  expect(closed.leaders).toEqual([{ score: 70, rank: 1, players: 2 }])
  expect(closed.mine).toBeNull()
  await expect(board).toContainText('已归档')
  await fits(page)
  const october = await statement(page, () => link(board, '查看2024年10月赛季').tap())
  expect(october.participants).toBe(1)
  expect(october.leaders[0].score).toBe(75)
  await expect(page).toHaveURL(base + '/me/seasons?period=2024-10')
  await page.goBack()
  await expect(board).toContainText('2024年第4季度')
  await page.goForward()
  await expect(board).toContainText('2024年10月')
  await link(board, '季度战绩').tap()
  await expect(page).toHaveURL(historic)
  await expect(board).toContainText('已归档')
  expect(query(`${model}; model.arena_points_consumed_events.countDocuments({EventId:'private-source'})`)).toBe('0')
  console.log('PASS anonymous tied standings, separate account, month picker, browser history and 320px layout')

  expect(query(`
    ${model}
    model.arena_reveal_jobs.updateOne({WeekKey:'late',State:'revealing'},
      {$set:{State:'completed',PublishedAtUtc:new Date(),DeliveredAtUtc:new Date()}}).modifiedCount
  `)).toBe('1')
  const postings = `${model}; model.user_points_transactions.countDocuments({Type:'accusation_hit',Delta:65})`
  await expect.poll(() => query(postings), { timeout: 45_000, intervals: [1000, 3000, 5000] }).toBe('1')
  const corrected = await statement(page, () => button(board, '刷新战绩').tap())
  expect(corrected.status).toBe('closed')
  expect(corrected.mine).toEqual({ rank: 3, score: 65, earned: 65, deducted: 0, hits: 1, penalties: 0 })
  expect(corrected.months.map(m => m.score)).toEqual([0, 0, 65])
  await expect(board.locator('.headline')).toContainText('+65')
  await expect(board.locator('.placement')).toContainText('第 3 名')
  await fits(page)
  const current = await statement(page, () => link(board, '回到本季').tap())
  expect(current.mine).toBeNull()
  await link(board, '积分明细').tap()
  await expect(page.locator('.points-panel')).toContainText('65 积分')
  expect(query(postings)).toBe('1')
  await page.setViewportSize(original)
  console.log('PASS late publication updates the original quarter once and preserves spendable credit in the new quarter')
}
