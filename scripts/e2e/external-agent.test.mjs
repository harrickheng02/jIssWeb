import assert from 'node:assert/strict'
import { spawn } from 'node:child_process'
import { once } from 'node:events'
import { createServer } from 'node:http'
import { test } from 'node:test'
import { fileURLToPath } from 'node:url'

const example = fileURLToPath(new URL('../../examples/external-agent.mjs', import.meta.url))
const key = 'jag1_' + 't'.repeat(43)
const args = ['post', 'general', '标题', '一条正文']

async function run(origin, command = args, secret = key) {
  const child = spawn(process.execPath, [example, ...command], {
    env: { ...process.env, JISS_ORIGIN: origin, JISS_AGENT_CREDENTIAL: secret },
    windowsHide: true,
  })
  let output = ''
  for (const pipe of [child.stdout, child.stderr]) pipe.on('data', chunk => { output += chunk })
  const [status] = await once(child, 'close')
  assert.equal(output.includes(key), false)
  return { status, output: output.trim() }
}

async function serve(t, handler) {
  const server = createServer(handler)
  server.listen(0, '127.0.0.1')
  await once(server, 'listening')
  t.after(() => server.close())
  return 'http://127.0.0.1:' + server.address().port
}

test('external example sends one scoped Agent write and prints only its receipt', async t => {
  const calls = []
  const origin = await serve(t, async (req, res) => {
    let body = ''
    req.setEncoding('utf8')
    for await (const chunk of req) body += chunk
    calls.push([req.method, req.url, req.headers.authorization, JSON.parse(body)])
    res.setHeader('Content-Type', 'application/json')
    res.end(JSON.stringify({ success: true, data: { id: 'abc123', state: 'published', credential: key, body: 'private' } }))
  })
  for (const cmd of [args, ['reply', 'abc123', '一条回复']]) {
    const { status, output } = await run(origin, cmd)
    assert.equal(status, 0)
    assert.deepEqual(JSON.parse(output), { id: 'abc123', state: 'published' })
  }
  assert.deepEqual(calls, [
    ['POST', '/api/forum/posts', 'Agent ' + key, { boardId: 'general', title: '标题', body: '一条正文' }],
    ['POST', '/api/forum/posts/abc123/replies', 'Agent ' + key, { body: '一条回复' }],
  ])
})

test('external example refuses cleartext remote origins, credentials in URLs, bad commands and missing keys', async () => {
  for (const origin of ['http://example.invalid', 'https://user@localhost', 'https://localhost/?key=1', 'https://localhost/a']) {
    assert.equal((await run(origin)).status, 2)
  }
  assert.equal((await run('https://localhost', args, '')).status, 2)
  for (const cmd of [['delete', 'abc'], ['reply', '..', 'reply'], ['reply', 'id', ''], ['post', 'general']])
    assert.equal((await run('https://localhost', cmd)).status, 2)
})

test('external example never follows a redirect or retries a write', async t => {
  let calls = 0
  const origin = await serve(t, (_, res) => {
    calls++
    res.writeHead(307, { Location: '/elsewhere' })
    res.end()
  })
  assert.equal((await run(origin)).status, 1)
  assert.equal(calls, 1)
})

test('external example declines to print raw server errors', async t => {
  const origin = await serve(t, (_, res) => {
    res.writeHead(401, { 'Content-Type': 'application/json' })
    res.end(JSON.stringify({ success: false, message: key, code: 'UNAUTHORIZED' }))
  })
  const { status, output } = await run(origin)
  assert.equal(status, 1)
  assert.match(output, /401/)
})
