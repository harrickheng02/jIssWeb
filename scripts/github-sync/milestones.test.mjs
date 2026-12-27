import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import test from 'node:test'
import { fileURLToPath } from 'node:url'

const cli = fileURLToPath(new URL('./index.mjs', import.meta.url))
const mock = new URL('./fixtures/offline-http.mjs', import.meta.url).href
const existing = { number: 9, id: 300, title: '发布', description: '旧', state: 'closed' }
const change = { title: '发布', description: '新 #36\n第二行\n', due_on: '2027-01-01' }

function run(plan, responses, { provider = 'github', token = 'offline', dry = false, fails = false } = {}) {
  const cwd = mkdtempSync(join(tmpdir(), 'pm-test-'))
  try {
    writeFileSync(join(cwd, 'plan.yaml'), typeof plan === 'string' ? plan : JSON.stringify(plan))
    writeFileSync(join(cwd, 'responses.json'), JSON.stringify(responses))
    writeFileSync(join(cwd, 'requests.jsonl'), '')
    const args = ['--import', mock, cli, '--plan', 'plan.yaml']
    if (dry) args.push('--dry-run')
    const result = spawnSync(process.execPath, args, {
      cwd,
      encoding: 'utf8',
      // No inherited credentials or git lookup of the developer's origin.
      env: {
        PATH: '', PM_SYNC_PROVIDER: provider,
        GITHUB_TOKEN: token, GH_TOKEN: '', GITHUB_OWNER: 'example', GITHUB_REPO: 'project',
        GITEE_ACCESS_TOKEN: token, GITEE_OWNER: 'example', GITEE_REPO: 'project',
      },
    })
    assert.equal(result.status, fails ? 1 : 0, result.stderr)
    const calls = readFileSync(join(cwd, 'requests.jsonl'), 'utf8').split('\n').filter(Boolean).map(JSON.parse)
    return { ...result, calls, writes: calls.filter(({ key }) => !key.startsWith('GET ')) }
  } finally {
    rmSync(cwd, { recursive: true, force: true })
  }
}

test('push preview needs no credentials and makes no requests', () => {
  const plan = { milestones: [change], issues: [] }
  const result = run(plan, {}, { token: '', dry: true })
  assert.deepEqual(JSON.parse(result.stdout), plan)
  assert.deepEqual(result.calls, [])
})

test('remote pushes reject missing credentials before any network access', () => {
  for (const provider of ['github', 'gitee']) {
    const result = run({ milestones: [change] }, {}, { provider, token: '', fails: true })
    assert.match(result.stderr, /缺少 .*TOKEN/)
    assert.deepEqual(result.calls, [])
  }
})

test('closed match on page two gets only description by number, then an identical push is silent', () => {
  const first = Array.from({ length: 100 }, (_, i) => ({ number: i + 10, title: 'M' + i }))
  const updated = { ...existing, description: change.description }
  const result = run({ milestones: [change] }, {
    'GET milestones': [{ data: first }, { data: [existing] }],
    'PATCH milestones/9': [{ data: updated }],
  })
  assert.deepEqual(result.calls.map(({ key }) => key), ['GET milestones', 'GET milestones', 'PATCH milestones/9'])
  assert.deepEqual(result.calls.slice(0, 2).map(({ query }) => query),
    ['1', '2'].map(page => ({ state: 'all', per_page: '100', page })))
  assert.deepEqual(result.writes[0].body, { description: change.description })
  const repeat = run({ milestones: [change] }, { 'GET milestones': [{ data: [updated] }] })
  assert.deepEqual(repeat.writes, [])
})

test('omitted, null and unchanged descriptions preserve remote text and unrelated milestones', () => {
  const plan = `milestones:
  - title: A
  - title: B
    description:
  - title: C
    description: >-
      已合并 #36
`
  const data = ['A', 'B', 'C', 'D'].map((title, i) =>
    ({ ...existing, title, description: '已合并 #36', number: i + 1 }))
  assert.deepEqual(run(plan, { 'GET milestones': [{ data }] }).writes, [])
})

test('explicit empty string clears once and is equal to remote null', () => {
  const plan = { milestones: [{ title: existing.title, description: '' }] }
  const empty = { ...existing, description: null }
  const result = run(plan, {
    'GET milestones': [{ data: [existing] }], 'PATCH milestones/9': [{ data: empty }],
  })
  assert.deepEqual(result.writes, [{ key: 'PATCH milestones/9', query: {}, body: { description: '' } }])
  assert.deepEqual(run(plan, { 'GET milestones': [{ data: [empty] }] }).writes, [])
})

test('missing title is created with the existing date convention and linked to an issue', () => {
  const issue = { title: '任务', issue_number: 42, milestone: change.title, state: 'closed', priority: '主要' }
  const labels = ['pm-state-progressing', 'pm-state-rejected'].map(name => ({ name }))
  const result = run({ milestones: [change], issues: [issue], issue_content_classifications: [] }, {
    'GET milestones': [{ data: [] }],
    'POST milestones': [{ data: { ...change, number: 21 } }],
    'GET labels': [{ data: labels }],
    'GET issues': [{ data: [{ number: 42, title: issue.title, state: 'closed' }] }],
    'PATCH issues/42': [{ data: issue }],
  })
  assert.deepEqual(result.writes.map(({ key }) => key), ['POST milestones', 'PATCH issues/42'])
  assert.deepEqual(result.writes[0].body, { ...change, due_on: '2027-01-01T12:00:00Z' })
  assert.equal(result.writes[1].body.milestone, 21)
  assert.equal(result.writes[1].body.state, 'closed')
  assert.deepEqual(result.writes[1].body.labels, ['主要'])
})

test('invalid descriptions and duplicate titles fail locally before writing', () => {
  for (const invalid of [{ title: 'A', description: false }, change, { title: ' ' }]) {
    const result = run({ milestones: [change, invalid] }, {}, { fails: true })
    assert.match(result.stderr, /milestone (title|description)/)
    assert.deepEqual(result.calls, [])
  }
})

test('failed or malformed listing cannot lead to a replacement', () => {
  for (const page of [{ status: 403, data: { message: 'forbidden' } }, { data: {} },
    { data: [{ title: '发布' }] }, { data: [{ ...existing, description: 123 }] },
    { data: [existing, { ...existing, number: 10 }] }]) {
    const result = run({ milestones: [change] }, { 'GET milestones': [page] }, { fails: true })
    assert.match(result.stderr, /HTTP 403|milestone (list|title)/)
    assert.deepEqual(result.calls.map(({ key }) => key), ['GET milestones'])
  }
})

test('failed patch is reported and stops subsequent creates', () => {
  const result = run({ milestones: [change, { title: '下一个' }] }, {
    'GET milestones': [{ data: [existing] }],
    'PATCH milestones/9': [{ status: 422, data: { message: 'invalid text' } }],
  }, { fails: true })
  assert.match(result.stderr, /HTTP 422 PATCH .*milestones\/9: invalid text/)
  assert.deepEqual(result.calls.map(({ key }) => key), ['GET milestones', 'PATCH milestones/9'])
})

test('Gitee keeps existing descriptions and creates missing milestones as before', () => {
  const missing = { ...change, title: '下一个' }
  const result = run({ milestones: [change, missing], issue_content_classifications: [] }, {
    'GET labels': [{ data: [] }],
    'GET milestones': [{ data: [existing] }, { data: [existing, { ...missing, number: 10 }] }],
    'POST milestones': [{ data: { ...missing, number: 10 } }],
    'GET issues': [{ data: [] }],
  }, { provider: 'gitee' })
  assert.deepEqual(result.writes, [{ key: 'POST milestones', query: {}, body: missing }])
})

test('full GitHub plans update changed descriptions before associating issues', () => {
  const issue = { title: '任务', issue_number: 42, milestone: change.title, state: 'closed' }
  const labels = ['pm-state-progressing', 'pm-state-rejected'].map(name => ({ name }))
  const result = run({ milestones: [change], issues: [issue], issue_content_classifications: [] }, {
    'GET labels': [{ data: labels }],
    'GET milestones': [{ data: [existing] }],
    'PATCH milestones/9': [{ data: { ...existing, description: change.description } }],
    'GET issues': [{ data: [{ number: 42, title: issue.title, state: 'closed' }] }],
    'PATCH issues/42': [{ data: issue }],
  })
  assert.deepEqual(result.writes.map(({ key }) => key), ['PATCH milestones/9', 'PATCH issues/42'])
  assert.equal(result.writes[1].body.milestone, 9)
})

test('creation without a description omits it and repeated pushes do not create duplicates', () => {
  const milestone = { title: '新发布' }
  const created = { ...milestone, number: 17, description: null }
  const plan = { milestones: [milestone] }
  const first = run(plan, { 'GET milestones': [{ data: [] }], 'POST milestones': [{ data: created }] })
  assert.deepEqual(first.writes, [{ key: 'POST milestones', query: {}, body: milestone }])
  assert.deepEqual(run(plan, { 'GET milestones': [{ data: [created] }] }).writes, [])
})

test('a failed later page aborts before touching a match on the first page', () => {
  const data = Array.from({ length: 99 }, (_, i) => ({ number: i + 10, title: 'M' + i }))
  const result = run({ milestones: [change] }, {
    'GET milestones': [{ data: [existing, ...data] }, { status: 403, data: { message: 'forbidden' } }],
  }, { fails: true })
  assert.match(result.stderr, /HTTP 403/)
  assert.deepEqual(result.writes, [])
})

test('invalid issue references abort before mutating milestones', () => {
  const plan = { milestones: [change], issues: [{ title: '任务', milestone: '未声明' }] }
  const result = run(plan, { 'GET milestones': [{ data: [existing] }] }, { fails: true })
  assert.match(result.stderr, /Unknown milestone title/)
  assert.deepEqual(result.writes, [])
})

test('creation without a repository number cannot silently unlink an issue', () => {
  const plan = { milestones: [change], issues: [{ title: '任务', milestone: change.title }] }
  const result = run(plan, { 'GET milestones': [{ data: [] }], 'POST milestones': [{ data: {} }] },
    { fails: true })
  assert.match(result.stderr, /Missing GitHub milestone number/)
  assert.deepEqual(result.writes.map(({ key }) => key), ['POST milestones'])
})
