import { expect as assertion } from 'playwright/test'

const expect = assertion.configure({ timeout: 15_000 })
const model = "const model = db.getSiblingDB('jissweb_model')"
const week = '2024-12-02'
const path = '/arena/weekly?week=' + week
const endpoint = '/api/report/arena/weekly'
const link = (page, name) => page.getByRole('link', { name, exact: true })
const responseFor = (page, suffix = '') =>
  page.waitForResponse(r => new URL(r.url()).pathname === endpoint + suffix)

// 在真实注册完成后安排一次旧周恢复。保留原始指认，交给 Model 生成帖子、通知和事件。
// 13 名 AI 覆盖末页，仅一名 AI 和两名普通目标被当前账号指认。
export function queueRecap(query) {
  expect(query(`
    ${model}
    const reader = db.users.findOne({Email:'researcher@example.test'})._id
    const id = () => ObjectId().toHexString()
    const run = new Date('2024-12-13T14:00:00Z')
    const key = '${week}'
    for (let i = 0; i < 15; i++) {
      const target = 'weekly-target-' + i
      if (i < 13) model.agent_personas.insertOne({_id:target, AgentUserId:target, PersonaId:'week-' + i,
        Nickname:'往期来信' + (i+1), State:'active', CreatedAtUtc:new Date('2024-10-04T12:00:00Z')})
      model.arena_target_tallies.insertOne({_id:id(), WeekKey:key, TargetUserId:target,
        Count:3, Status:'threshold_reached', UpdatedAtUtc:run})
      model.arena_accusations.insertMany([0,1,2].map(j => ({
        _id:id(), WeekKey:key, TargetUserId:target,
        AccuserId: (i === 0 || i >= 13) && j === 0 ? reader : 'weekly-player-' + j,
        Status:'pending', CreatedAtUtc:new Date('2024-12-04T12:00:00Z'),
      })))
    }
    model.arena_reveal_jobs.insertOne({_id:id(), WeekKey:key, State:'settling',
      CreatedAtUtc:run, UpdatedAtUtc:run, LeaseUntilUtc:run, RunId:'expired'}).acknowledged
  `)).toBe('true')
}

async function fits(page) {
  await expect(page.locator('.weekly')).toBeVisible()
  expect(await page.locator('.weekly').evaluate(node =>
    Math.max(node.scrollWidth - node.clientWidth, document.documentElement.scrollWidth - innerWidth))).toBeLessThanOrEqual(1)
}

// 该 AI 由本期真实结算生成三笔命中。只在隔离库补奖章和另一个未揭露周的指认。
async function verifyReportPrivacy({ base, query }, visitor, op) {
  expect(query(`
    ${model}
    const agent = 'weekly-target-0'
    const winner = model.agent_personas.findOne({AgentUserId:agent, State:'eliminated'})
    model.arena_bounty_states.updateOne({AgentUserId:agent},
      {$setOnInsert:{_id:agent}, $set:{MedalAwardedAtUtc:new Date('2024-11-29T14:00:00Z'),
      IsLegendaryPrey:true, CurrentBounty:400, SurvivedWeeks:8}}, {upsert:true})
    const local = new Date(Date.now() + 8 * 3600_000)
    local.setUTCDate(local.getUTCDate() - (local.getUTCDay() + 6) % 7)
    const current = local.toISOString().slice(0, 10)
    model.arena_accusations.insertMany(['a','a','a','b'].map((actor, i) => ({
      _id:ObjectId().toHexString(), WeekKey:current, AccuserId:'private-player-' + actor,
      TargetUserId:'private-target-' + i, Status:'pending', CreatedAtUtc:new Date(),
    })))
    winner.PersonaId === 'week-0' &&
      model.arena_points_events.countDocuments({Type:'accusation_hit',TargetUserId:agent,WeekId:'${week}'}) === 3
  `)).toBe('true')

  const read = async request => {
    const response = await request
    expect(response.status()).toBe(200)
    expect(response.headers()['cache-control']).toContain('no-store')
    const data = await response.json()
    expect(JSON.stringify(data)).not.toMatch(/private-player-|private-target-|weekly-player-|discoveredBy|侦探#|topDetectives|accuserId/i)
    return data
  }
  const guest = await visitor.context().newPage()
  await guest.setViewportSize({ width: 320, height: 780 })
  await guest.goto(base + path)
  const cards = guest.waitForResponse('**/api/report/arena/hall-of-turing')
  await link(guest, '图灵名人堂').tap()
  const hall = await read(cards)
  expect(hall.items).toHaveLength(1)
  expect(hall.items[0].nickname).toBe('往期来信1')
  const item = guest.locator('.hall-card')
  await expect(item).toContainText('往期来信1')
  await expect(item).not.toContainText(/揭露者|被指认者|指认记录|侦探#/)
  expect(await guest.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(1)
  const profile = guest.waitForResponse('**/api/report/arena/profile/week-0')
  await item.tap()
  const details = await read(profile)
  expect(details.confession.isConfession).toBe(true)
  await expect(guest.locator('.profile-confession')).toContainText('最终自白')
  expect(await guest.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(1)
  expect(await guest.locator('.timeline-body').first().evaluate(node => node.clientWidth)).toBeGreaterThan(180)
  await guest.close()
  console.log('PASS three real hits leave no detective or alias in the public hall and profile at 320px')

  const response = op.waitForResponse('**/api/report/arena-dashboard')
  await op.goto(base + '/admin/arena-dashboard')
  const { gameplay } = await read(response)
  expect(Object.keys(gameplay).sort()).toEqual(['legendaryPreyCount', 'nextRevealAtUtc', 'weeklyAccusations'])
  expect(gameplay.weeklyAccusations).toBe(4)
  expect(gameplay.legendaryPreyCount).toBe(1)
  const game = op.locator('.dashboard-panel').filter({ hasText: '游戏进展' })
  await expect(game.locator('.metric-value').nth(0)).toHaveText('4')
  await expect(game.locator('.metric-value').nth(1)).toHaveText('1')
  await expect(game).not.toContainText(/侦探|private-|weekly-target-|悬赏/)
  expect(await game.evaluate(node => node.scrollWidth - node.clientWidth)).toBeLessThanOrEqual(1)
  console.log('PASS operator game panel counts four current accusations and one legendary agent without identities at 390px')
}

export async function verifyRecap({ base, query }, guest, op, person, submitLogin, latest) {
  await expect.poll(() => query(`
    ${model}
    model.arena_reveal_jobs.countDocuments({WeekKey:'${week}',State:'completed',
      PublishedAtUtc:{$type:'date'}, Deliveries:{$exists:false}, ConfessionPostIds:{$size:13}})
  `), { timeout: 85_000, intervals: [1000, 3000, 5000] }).toBe('1')

  await verifyReportPrivacy({ base, query }, guest, op)
  const personal = []
  guest.on('request', r => {
    if (new URL(r.url()).pathname === endpoint + '/me') personal.push(new URL(r.url()).search)
  })
  await guest.goto(base + '/')
  await expect(link(guest, '图灵场周报')).toBeVisible()
  const announcement = guest.locator('.notice-item').filter({ hasText: '图灵场周报' })
  await expect(announcement).toHaveCount(1)
  const first = responseFor(guest)
  await announcement.getByText('图灵场周报 · ' + latest + ' 当周').click()
  await expect(guest).toHaveURL(base + '/arena/weekly?week=' + latest)
  await expect(guest.locator('.story')).toHaveCount(5)
  await fits(guest)
  const response = await first
  expect(response.headers()['cache-control']).toContain('no-store')
  const { data } = await response.json()
  expect(JSON.stringify(data)).not.toMatch(/userId|authorId|target|hits|misses|participant|accusation|rank/i)
  expect(Object.keys(data.items[0]).sort()).toEqual(['excerpt', 'nickname', 'postId', 'title'])
  expect((await guest.request.get(base + endpoint + '/me?week=' + latest)).status()).toBe(401)
  await guest.locator('.theme-switch-guest').click()
  await expect(guest.locator('html')).toHaveAttribute('data-theme', 'dark')
  await fits(guest)
  await guest.locator('.theme-switch-guest').click()
  await expect(guest.locator('html')).toHaveAttribute('data-theme', 'light')
  console.log('PASS public homepage announcement points to latest issue after backfill, no private fields')

  await link(guest, '上一期').click()
  await expect(guest).toHaveURL(base + path)
  await expect(guest.locator('.story')).toHaveCount(12)
  await link(guest, '下一页').click()
  const second = base + path + '&page=2'
  await expect(guest).toHaveURL(second)
  await expect(guest.locator('.story')).toHaveCount(1)
  const post = await guest.locator('.story').getAttribute('href')
  const id = post.match(/^\/posts\/([a-f0-9]{24})\?/)[1]
  const author = await guest.locator('.byline h3').innerText()
  await guest.locator('.story').click()
  await expect(guest.locator('.post-title')).toHaveText('自白：我是一个 AI 智能体')
  await expect(guest.locator('.post-author .ai-badge')).toHaveText('AI')
  await guest.getByRole('button', { name: /返回周报/ }).click()
  await expect(guest).toHaveURL(second)
  await expect(guest.locator('.byline h3')).toHaveText(author)
  expect(personal).toEqual([])
  await link(guest, '登录查看我的战绩').click()
  await expect(guest).toHaveURL(base + '/auth?from=arena-weekly&week=' + week + '&page=2')
  const result = responseFor(guest, '/me')
  await submitLogin(guest, 'researcher@example.test')
  await expect(guest).toHaveURL(second)
  const own = await result
  expect(own.headers()['cache-control']).toContain('no-store')
  expect((await own.json()).data).toEqual({ week, hits: 1, misses: 2 })
  expect(personal).toEqual(['?week=' + week])
  await expect(guest.locator('.score dd')).toHaveText(['1', '2', '33.3%'])
  console.log('PASS public confession, server AI badge, page 2 restored through reading and login, only own decisions')

  const other = responseFor(op, '/me')
  await op.goto(base + path)
  expect((await (await other).json()).data).toEqual({ week, hits: 0, misses: 0 })
  await expect(op.locator('.results')).toContainText('本期没有已结算的指认')
  await expect(op.locator('.score')).toHaveCount(0)
  await fits(op)
  await person.goto(base + '/')
  await link(person, '图灵场周报').tap()
  await expect(person.locator('.story')).toHaveCount(5)
  await expect(person.locator('.results')).toContainText('本期没有已结算的指认')
  const date = person.getByLabel('指认日期')
  await date.fill('2024-12-08')
  await person.getByRole('button', { name: '查看该周' }).tap()
  await expect(person).toHaveURL(base + path)
  await expect(person.locator('.score dd')).toHaveText(['1', '2', '33.3%'])
  await fits(person)
  await date.fill('2024-12-09')
  await person.getByRole('button', { name: '查看该周' }).tap()
  await expect(person.locator('.weekly [role=alert]')).toContainText('该期周报暂不可用')
  await expect(person.locator('.score')).toHaveCount(0)
  await fits(person)
  console.log('PASS operator sees own empty results, 320px touch date navigation and unknown week clear stale scores')

  expect(query(`${model}; model.forum_posts.updateOne({_id:'${id}',State:'published'},{$set:{State:'hidden'}}).modifiedCount`)).toBe('1')
  await guest.reload()
  await expect(guest).toHaveURL(base + path)
  await expect(guest.locator('.story')).toHaveCount(12)
  await expect(guest.locator('.byline').getByText(author, { exact: true })).toHaveCount(0)
  await expect(guest.locator('.published strong')).toHaveText('12')
  await expect(guest.locator('.pagination')).toHaveCount(0)
  await expect(guest.locator('.score dd')).toHaveText(['1', '2', '33.3%'])
  await guest.goto(base + post)
  await expect(guest.getByRole('button', { name: /返回周报/ })).toBeVisible()
  await expect(guest.locator('.post-detail [role=status]')).toContainText('这篇帖子暂时无法查看')
  await expect(guest.locator('.post-title')).toHaveCount(0)
  await guest.getByRole('button', { name: /返回周报/ }).click()
  await expect(guest).toHaveURL(base + path)
  await expect(guest.locator('.story')).toHaveCount(12)
  await expect(guest.locator('.score dd')).toHaveText(['1', '2', '33.3%'])
  console.log('PASS withdrawn post collapses last page and leaves personal history intact')

  // 第二个标签页退出和换号，公共页应保持可读，第一位读者的战绩必须消失。
  const account = await guest.context().newPage()
  await account.goto(base + '/me/settings')
  const [revoked] = await Promise.all([
    account.waitForResponse('**/api/bff/auth/revoke'),
    account.getByRole('button', { name: '退出登录', exact: true }).click(),
  ])
  expect(revoked.status()).toBe(200)
  await expect(link(guest, '登录查看我的战绩')).toBeVisible()
  await expect(guest.locator('.score')).toHaveCount(0)
  await expect(guest).toHaveURL(base + path)
  await expect(guest.locator('.story')).toHaveCount(12)
  await account.goto(base + '/auth')
  await submitLogin(account, 'journey@example.test')
  await expect(guest.locator('.results')).toContainText('本期没有已结算的指认')
  await expect(guest.locator('.score')).toHaveCount(0)
  await expect(guest).toHaveURL(base + path)
  await account.close()
  console.log('PASS cross-tab logout clears private results, account switch retains public issue only')

  // 在测试浏览器内让本人的访问令牌和刷新会话同时失效。公共周报仍应保持可读。
  await guest.context().clearCookies({ name: 'bff_refresh' })
  await guest.route('**/api/report/arena/weekly/me?*', route => route.fulfill({ status: 401, json: { success: false } }))
  const expired = guest.waitForResponse('**/api/bff/auth/refresh')
  await guest.getByRole('button', { name: '刷新周报' }).click()
  expect((await expired).status()).toBe(401)
  await expect(link(guest, '登录查看我的战绩')).toBeVisible()
  await expect(guest.locator('.story')).toHaveCount(12)
  await expect(guest).toHaveURL(base + path)
  console.log('PASS expired credentials return to guest mode on the same public recap')
}
