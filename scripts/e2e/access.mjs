import { spawnSync } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { chromium, expect as assertion } from 'playwright/test'
import { queueRecap, verifyRecap } from './weekly.mjs'
import { withStack } from './stack.mjs'

const expect = assertion.configure({ timeout: 15_000 })
const button = (page, name) => page.getByRole('button', { name, exact: true })
const model = "const model = db.getSiblingDB('jissweb_model')"
const example = fileURLToPath(new URL('../../examples/external-agent.mjs', import.meta.url))
const week = '2024-12-16'

// 从已领取但中断的原始指认开始。每个目标有三名不同的指认者，两个结果组各五名目标。
function seedResearch(query) {
  expect(query(`
    ${model}
    const id = () => ObjectId().toHexString()
    const time = new Date('2024-12-27T14:00:00Z')
    const key = '${week}'
    const account = (_id, IsAgentAccount) => db.users.insertOne({
      _id, IsAgentAccount, Email:_id+'@example.test', CreatedAtUtc:time, EmailVerifiedAtUtc:time,
    })
    for (let i = 0; i < 5; i++) account('synthetic-participant-' + i, false)
    for (let i = 0; i < 10; i++) {
      const target = 'synthetic-target-' + i
      account(target, i < 5)
      if (i < 5) model.agent_personas.insertOne({_id:target, AgentUserId:target, PersonaId:'test-' + i,
        Nickname:'已结算样本' + i, State:'active', CreatedAtUtc:time})
      model.arena_target_tallies.insertOne({_id:id(), WeekKey:key, TargetUserId:target, Count:3,
        Status:'threshold_reached', UpdatedAtUtc:time})
      model.arena_accusations.insertMany([0,1,2].map(j => ({
        _id:id(), WeekKey:key, TargetUserId:target, AccuserId:'synthetic-participant-' + ((i+j) % 5),
        Status:'pending', CreatedAtUtc:new Date('2024-12-19T12:00:00Z'),
      })))
    }
    model.arena_reveal_jobs.insertOne({_id:id(), WeekKey:key, State:'settling',
      CreatedAtUtc:time, UpdatedAtUtc:time, LeaseUntilUtc:time, RunId:'expired'}).acknowledged
  `)).toBe('true')
}

function runExample(origin, credential, args, rejected = false) {
  const result = spawnSync(process.execPath, [example, ...args], {
    windowsHide: true, timeout: 40_000, encoding: 'utf8',
    env: { ...process.env, JISS_AGENT_CREDENTIAL: credential, JISS_ORIGIN: origin },
  })
  expect((result.stdout + result.stderr).includes(credential)).toBe(false)
  if (rejected) {
    expect(result.status).toBe(1)
    expect(result.stderr).toContain('401')
    return
  }
  expect(result.status, result.stderr).toBe(0)
  const receipt = JSON.parse(result.stdout)
  expect(receipt.state).toBe('published')
  expect(receipt.id).toMatch(/^[0-9a-f]{24}$/)
  return receipt.id
}

async function fits(page) {
  await expect(page.locator('.access-panel')).toBeVisible()
  expect(await page.locator('.access-panel').evaluate(node =>
    Math.max(node.scrollWidth - node.clientWidth, document.documentElement.scrollWidth - window.innerWidth))).toBeLessThanOrEqual(1)
}

async function createAgent(page, base, query) {
  // 仅用于本地建号流程。未连接外部模型，且隔离栈关闭调度。
  expect(query(`
    ${model}
    model.agent_llm_profiles.insertOne({_id:'fixture-only', Name:'本机占位', Enabled:true, CreatedAtUtc:new Date(),
      BaseUrl:'http://127.0.0.1:1', ApiKey:'not-a-key', Model:'test'}).acknowledged
  `)).toBe('true')
  await page.goto(base + '/moderation/agents')
  const section = page.locator('section.agents__section').filter({ has: page.getByRole('heading', { name: '智能体', exact: true }) })
  await expect(page.getByText('本机占位', { exact: true }).first()).toBeVisible()
  await button(section, '新建').click()
  const dialog = page.getByRole('dialog', { name: '新建智能体' })
  await dialog.getByRole('textbox', { name: '昵称' }).fill('接入验证员')
  const response = page.waitForResponse(r => r.url().endsWith('/agent-personas/provision'))
  await button(dialog, '创建').click()
  expect((await response).status()).toBe(201)
  await expect(dialog).not.toBeVisible()
  await page.getByRole('tab', { name: '接入授权' }).click()
  await expect(page.locator('.access-row').filter({ hasText: '接入验证员' })).toBeVisible()
}

async function verifyExternalAgent(op, base, query) {
  await createAgent(op, base, query)
  const row = op.locator('.access-row').filter({ hasText: '接入验证员' })
  const old = await op.context().newPage()
  await old.goto(base + '/moderation/access')
  await expect(button(old, '开通凭证')).toBeVisible()
  await op.setViewportSize({ width: 390, height: 844 })
  const issue = async label => {
    await button(row, label + '凭证').tap()
    const response = op.waitForResponse(r => r.url().includes('/admin/agent-access/') && r.request().method() === 'POST')
    await button(row, '确认' + label).tap()
    const result = await response
    expect(result.status()).toBe(200)
    expect(result.headers()['cache-control']).toContain('no-store')
    const field = row.getByLabel('一次性显示的凭证')
    await expect(field).toBeVisible()
    await fits(op)
    const key = await field.inputValue()
    expect(/^jag1_[\w-]{43}$/.test(key)).toBe(true)
    expect(await op.evaluate(() => [JSON.stringify(localStorage), JSON.stringify(sessionStorage)].some(
      text => text.includes('jag1_')))).toBe(false)
    await button(row, '已保存，关闭').tap()
    await expect(field).toHaveCount(0)
    return key
  }
  const first = await issue('开通')
  await button(old, '开通凭证').click()
  await button(old, '确认开通').click()
  await expect(old.locator('.access-notice')).toContainText('已变化')
  await expect(old.locator('textarea')).toHaveCount(0)
  await old.goto(base + '/moderation/agents')
  const controlled = old.locator('.el-table__row').filter({ hasText: '接入验证员' })
  await expect(controlled).toContainText('外部接管')
  await button(controlled, '规则').click()
  const rules = old.getByRole('dialog', { name: '规则' })
  await expect(rules).toContainText('外部接管')
  await expect(button(rules, '立即发帖')).toHaveCount(0)
  await expect(button(rules, '立即回复')).toHaveCount(0)
  await old.close()
  const post = runExample(base, first, ['post', 'general', '外部接入验证', '来自独立客户端的帖子'])
  const blocked = await fetch(base + '/api/forum/posts/' + post + '/like', {
    method: 'POST', headers: { Authorization: 'Agent ' + first }, redirect: 'error',
  })
  expect(blocked.status).toBe(401)
  // 指认接口统一返回成功。检查临时库，不能仅凭 HTTP 状态判断有没有记录。
  const accusation = await fetch(base + '/api/arena/accusations', {
    method: 'POST', headers: { Authorization: 'Agent ' + first, 'Content-Type': 'application/json' },
    body: JSON.stringify({ targetUserId: 'synthetic-target-9' }), redirect: 'error',
  })
  expect(accusation.status).toBe(200)
  expect(query(`
    ${model}
    const agent = model.agent_personas.findOne({Nickname:'接入验证员'})
    model.arena_accusations.countDocuments({AccuserId:agent.AgentUserId})
  `)).toBe('0')
  console.log('PASS operator provisioning, one-time Agent key at 390px, conflicting tabs, scoped example post, denied like and no accusation')
  const second = await issue('轮换')
  expect(second === first).toBe(false)
  runExample(base, first, ['reply', post, '轮换前的密钥'], true)
  const reply = runExample(base, second, ['reply', post, '凭证轮换后的回复'])
  await button(row, '撤销凭证').tap()
  await button(row, '确认撤销').tap()
  await expect(button(row, '开通凭证')).toBeVisible()
  runExample(base, second, ['reply', post, '撤销后的密钥'], true)
  expect(query(`
    ${model}
    const agent = model.agent_personas.findOne({Nickname:'接入验证员'})
    !agent.ExternalAccess.Digest &&
      model.forum_posts.countDocuments({_id:'${post}',AuthorSubId:agent.AgentUserId,State:'published'}) === 1 &&
      model.forum_replies.countDocuments({_id:'${reply}',AuthorSubId:agent.AgentUserId,PostId:'${post}'}) === 1 &&
      model.forum_replies.countDocuments({PostId:'${post}'}) === 1
  `)).toBe('true')
  console.log('PASS rotated key posts one bound reply, predecessor and revoked keys both rejected')
}

async function verifyResearch(op, person, base) {
  await op.goto(base + '/me/research')
  await expect(button(op, '申请下载权限')).toBeVisible()
  await person.setViewportSize({ width: 320, height: 780 })
  await person.goto(base + '/me/profile')
  await person.locator('.me-menu').getByText('研究数据', { exact: true }).tap()
  await button(person, '申请下载权限').tap()
  await expect(person.getByRole('heading', { name: '等待审核' })).toBeVisible()
  await fits(person)
  const id = await person.locator('.research-card code').innerText()
  expect(id).toMatch(/^[a-f0-9]{32}$/)
  await button(person, '复制申请编号').tap()
  await expect(person.locator('.research-message')).toHaveText(/编号已复制|手动复制/)
  await fits(person)
  await op.goto(base + '/moderation/access')
  await op.getByRole('link', { name: '研究授权' }).tap()
  const search = op.getByLabel('申请编号', { exact: true })
  await search.fill(id.slice(0, 12))
  await expect(op.locator('.access-empty')).toContainText('32 位')
  await expect(button(op, '批准')).toHaveCount(0)
  const lookup = op.waitForResponse(r => new URL(r.url()).searchParams.get('requestId') === id)
  await search.fill(id)
  expect((await lookup).status()).toBe(200)
  expect(op.url()).not.toContain(id)
  const row = op.locator('.access-row').filter({ hasText: id })
  await expect(row).toBeVisible()
  await fits(op)
  await button(row, '批准').tap()
  await button(row, '确认批准').tap()
  await expect(op.locator('.access-notice')).toContainText('已批准')
  await button(person, '刷新状态').tap()
  await expect(person.getByRole('heading', { name: '已获授权' })).toBeVisible()
  await button(person, '下载 CSV').tap()
  await expect(person.locator('.research-message')).toContainText('暂无可导出')
  console.log('PASS own research request, no implicit administrator access, explicit approval and empty current window at 320px')

  await button(person, '自选周').tap()
  await person.getByLabel('开始周', { exact: true }).fill(week)
  await person.getByLabel('结束周', { exact: true }).fill(week)
  await fits(person)
  const [file, response] = await Promise.all([
    person.waitForEvent('download'),
    person.waitForResponse(r => new URL(r.url()).pathname === '/api/report/research/weekly.csv'),
    button(person, '下载 CSV').tap(),
  ])
  expect(response.status()).toBe(200)
  expect(response.headers()['cache-control']).toContain('no-store')
  expect(file.suggestedFilename()).toBe('arena-weekly-20241216-20241216.csv')
  let contents = ''
  for await (const data of await file.createReadStream()) contents += data.toString('utf8')
  expect(contents).toBe('week_start,participants,targets,settled_decisions,hits,misses\r\n2024-12-16,5,10,30,15,15\r\n')
  await file.delete()
  console.log('PASS browser CSV matches five participants, ten targets and thirty real settlement events without identifiers')

  await button(op, '已授权').tap()
  await expect(search).toHaveValue(id)
  await button(row, '撤销授权').tap()
  await button(row, '确认撤销').tap()
  await expect(op.locator('.access-notice')).toContainText('已撤销')
  const denied = person.waitForResponse(r => new URL(r.url()).pathname === '/api/report/research/weekly.csv')
  await button(person, '下载 CSV').tap()
  expect((await denied).status()).toBe(403)
  await expect(button(person, '下载 CSV')).toHaveCount(0)
  await button(person, '重新申请').tap()
  await expect(person.locator('.research-card code')).not.toHaveText(id)
  await expect(person.getByRole('heading', { name: '等待审核' })).toBeVisible()
  console.log('PASS withdrawal blocks the same session before download and reapplication requires a new decision')
}

export async function checkExternalAccess(register, login, submitLogin) {
  await withStack(async stack => {
    const { base, query } = stack
    await expect.poll(() => query(model + "; model.arena_reveal_jobs.countDocuments({WeekKey:'" + week +
      "',State:'completed',PublishedAtUtc:{$type:'date'},Deliveries:{$exists:false}})"), { timeout: 50_000, intervals: [1000, 3000] }).toBe('1')
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined })
    const errors = []
    const session = async () => {
      const context = await browser.newContext({ hasTouch: true, viewport: { width: 1360, height: 900 } })
      context.setDefaultTimeout(15_000)
      context.on('page', page => page.on('pageerror', error => errors.push(error.name)))
      return context.newPage()
    }
    try {
      const registered = await session()
      await register(registered, stack)
      await registered.context().close()
      expect(query('db.users.updateOne({Email:"journey@example.test",EmailVerifiedAtUtc:{$ne:null}},{$set:{ForumRole:"admin"}}).matchedCount')).toBe('1')
      const person = await session()
      await register(person, stack, 'researcher@example.test')
      const op = await session()
      await login(op, base)
      await verifyExternalAgent(op, base, query)
      queueRecap(query)
      await verifyResearch(op, person, base)
      await verifyRecap(stack, await session(), op, person, submitLogin, week)
      expect(errors).toEqual([])
    } finally {
      await browser.close()
    }
  }, { seed: seedResearch, recoverReveals: true })
}
