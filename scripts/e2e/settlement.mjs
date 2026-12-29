import { chromium, expect as assertion } from 'playwright/test'
import { withStack } from './stack.mjs'

const expect = assertion.configure({ timeout: 15_000 })
const model = "const model = db.getSiblingDB('jissweb_model')"

// The first process stopped after claiming its week. Nothing downstream of the
// original accusations is seeded. No LLM profile is installed in this stack.
function seedInterruptedWeek(query) {
  expect(query(`
    ${model}
    const id = () => ObjectId().toHexString()
    const week = '2024-12-16', target = 'original-private-target'
    const time = new Date('2024-12-27T14:00:00.000Z')
    model.agent_personas.insertOne({_id:id(), AgentUserId:target, PersonaId:'fixture-agent',
      Nickname:'临时成员', State:'active', CreatedAtUtc:time})
    model.arena_target_tallies.insertOne({_id:id(), WeekKey:week, TargetUserId:target,
      Count:3, Status:'threshold_reached', UpdatedAtUtc:time})
    model.arena_accusations.insertMany([1,2,3].map(n => ({
      _id:id(), WeekKey:week, TargetUserId:target, AccuserId:'original-player-' + n,
      Status:'pending', CreatedAtUtc:new Date('2024-12-19T12:00:00Z'),
    })))
    // Exclude the normal monthly wallet adjustment from this test of a historical reward.
    model.arena_decay_runs.insertOne({YearMonth:new Date().toISOString().slice(0,7),RunAtUtc:new Date()})
    model.arena_reveal_jobs.insertOne({_id:id(), WeekKey:week, State:'settling',
      CreatedAtUtc:time, UpdatedAtUtc:time, LeaseUntilUtc:time, RunId:'expired'}).acknowledged
  `)).toBe('true')
}

export async function checkSeasonRecovery(register) {
  await withStack(async stack => {
    const read = expression => stack.query(model + '; ' + expression)
    await expect.poll(() => read("model.user_points_transactions.countDocuments({Type:'accusation_hit'})"),
      { timeout: 50_000, intervals: [1000, 3000, 5000] }).toBe('3')
    const verified = read(`
      const job = model.arena_reveal_jobs.findOne({WeekKey:'2024-12-16'})
      const posted = model.user_points_transactions.find({Type:'accusation_hit'}).toArray()
      job.State === 'completed' && job.PublishedAtUtc instanceof Date && job.DeliveredAtUtc instanceof Date && !job.RunId && !job.Deliveries &&
        job.ConfessionPostIds.length === 1 &&
        model.forum_posts.countDocuments({_id:job.ConfessionPostIds[0], State:'published'}) === 1 &&
        model.agent_personas.countDocuments({State:'eliminated'}) === 1 &&
        model.forum_in_app_notifications.countDocuments({BatchId:job._id, ReleasedAtUtc:{$type:'date'}}) === 3 &&
        model.arena_points_events.countDocuments({WeekId:job.WeekKey,Delta:50}) === 3 &&
        model.user_points_ledger.countDocuments({Balance:50}) === 3 &&
        new Set(posted.map(t => t.UserId)).size === 3 &&
        posted.every(t => t.Delta === 50 && +t.OccurredAtUtc === +job.CreatedAtUtc && !t.TargetUserId && !t.EventId)
    `)
    expect(verified).toBe('true')
    console.log('PASS real reveal recovery publishes one confession, three rewards and three original-period credits')

    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined })
    try {
      const page = await browser.newPage({ viewport: { width: 390, height: 844 } })
      page.setDefaultTimeout(15_000)
      await register(page, stack, 'season-observer@example.test')
      const [response] = await Promise.all([
        page.waitForResponse(r => new URL(r.url()).pathname === '/api/accounting/points/seasons'),
        page.goto(stack.base + '/me/seasons?period=2024-Q4'),
      ])
      expect(response.status()).toBe(200)
      const { data } = await response.json()
      expect(data.period).toBe('2024-Q4')
      expect(data.mine).toBeNull()
      expect(data.leaders).toEqual([{ rank: 1, score: 50, players: 3 }])
      expect(JSON.stringify(data)).not.toMatch(/original-|target|userId|eventId|balance/i)
      const board = page.getByRole('region', { name: '侦探赛季', exact: true })
      await expect(board).toContainText('2024年第4季度')
      await expect(board.locator('tbody tr')).toHaveCount(1)
      await expect(board.locator('tbody')).toContainText('3 人')
      await expect(board.locator('tbody')).toContainText('+50')
      await board.getByRole('link', { name: '回到本季' }).click()
      await expect(board).toContainText('本期还没有人上榜')
      await expect(board.locator('.headline')).toContainText('0 分')
      await expect(board).toContainText('暂无名次')
      console.log('PASS anonymous quarterly standings from real weekly settlement, with no carryover to current quarter')
    } finally {
      await browser.close()
    }
  }, { seed: seedInterruptedWeek, recoverReveals: true })
}
