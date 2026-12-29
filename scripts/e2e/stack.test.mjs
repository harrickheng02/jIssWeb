import assert from 'node:assert/strict'
import commands from 'node:child_process'
import { copyFileSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs'
import { syncBuiltinESMExports } from 'node:module'
import os from 'node:os'
import { dirname, join } from 'node:path'
import test from 'node:test'
import { pathToFileURL } from 'node:url'
import { withStack } from './stack.mjs'

const local = 'unix:///offline.sock'

function sandbox(t, docker) {
  const root = mkdtempSync(join(os.tmpdir(), 'jissweb-stack-test-'))
  const temp = join(root, 'tmp')
  mkdirSync(temp)
  // No real commands, inherited credentials or user config even if a mock is bypassed.
  const original = process.env
  process.env = { HOME: root, PATH: root, TMPDIR: temp }
  t.after(() => {
    process.env = original
    t.mock.restoreAll()
    syncBuiltinESMExports()
    rmSync(root, { recursive: true, force: true })
  })
  t.mock.method(os, 'tmpdir', () => temp)
  t.mock.method(commands, 'execFileSync', (file, args) => {
    assert.equal(file, 'docker')
    return docker(args)
  })
  syncBuiltinESMExports()
  return root
}

test('拒绝远端 Docker context 或 DOCKER_HOST，仅查询本地 context 元数据', async t => {
  let endpoint = 'ssh://example.invalid'
  const calls = []
  sandbox(t, args => {
    calls.push(args.slice(0, 2))
    return endpoint
  })
  await assert.rejects(withStack(assert.fail), /local Docker socket/)
  endpoint = local
  process.env.DOCKER_HOST = 'tcp://example.invalid:2375'
  await assert.rejects(withStack(assert.fail), /local Docker socket/)
  assert.ok(calls.length > 0)
  for (const call of calls) assert.deepEqual(call, ['context', 'inspect'])
})

test('仅使用临时配置和凭据，启动失败仍逐一回收自建资源，保留其他运行目录', async t => {
  const ids = ['a'.repeat(64), 'b'.repeat(64)]
  const removed = []
  let created = 0
  const root = sandbox(t, args => {
    if (args[0] === 'context') return local
    assert.equal(args[0], '--host=' + local)
    switch (args[1]) {
      case 'run': {
        const id = ids[created++]
        writeFileSync(args[args.indexOf('--cidfile') + 1], id)
        return id
      }
      case 'port': return args[2] === ids[0] ? '127.0.0.1:31001' : '127.0.0.1:31002'
      case 'exec': return args.includes('redis-cli') ? 'PONG' : '1'
      case 'rm':
        removed.push(args.at(-1))
        if (removed.length === 1) throw new Error('simulated cleanup failure')
        return ''
      default: assert.fail('Unexpected Docker command')
    }
  })
  // A failed removal must not hide the startup error, skip Redis or touch another run.
  t.mock.method(console, 'error', () => {})
  mkdirSync(join(process.env.TMPDIR, 'jissweb-browser-unrelated'))
  // Use a synthetic checkout, independent of the developer's builds and local settings.
  const runner = join(root, 'scripts/e2e/stack.mjs')
  mkdirSync(dirname(runner), { recursive: true })
  copyFileSync(new URL('./stack.mjs', import.meta.url), runner)
  for (const name of ['User.Api', 'Customer.Api', 'Model.Api', 'Accounting.Api', 'Report.Api', 'Frontend.Bff', 'Gateway.Api']) {
    const project = join(root, 'backend/src/JIssWeb.' + name)
    const bin = join(project, 'bin/Debug/net8.0')
    mkdirSync(bin, { recursive: true })
    writeFileSync(join(bin, 'JIssWeb.' + name + '.dll'), '')
    writeFileSync(join(project, 'appsettings.json'), '{}')
    writeFileSync(join(project, 'appsettings.Local.json'), 'canary')
  }
  Object.assign(process.env, {
    ASPNETCORE_ENVIRONMENT: 'Production', Mongo__ConnectionString: 'mongodb://example.invalid',
    Forum__ContentModeration__Enabled: 'true', Forum__ContentModeration__RemindersEnabled: 'true',
    Redis__Password: 'canary', Jwt__Key: 'canary', SmtpEmail__Enabled: 'true', SmtpEmail__Password: 'canary',
  })
  const failure = new Error('simulated startup failure')
  t.mock.method(commands, 'spawn', (file, args, { cwd, env }) => {
    assert.equal(file, 'dotnet')
    assert.equal(dirname(cwd), env.HOME)
    assert.equal(env.HOME, env.TMPDIR)
    assert.equal(dirname(env.HOME), process.env.TMPDIR)
    assert.equal(readFileSync(join(cwd, 'appsettings.json'), 'utf8'), '{}')
    assert.ok(!existsSync(join(cwd, 'appsettings.Local.json')))
    assert.equal(env.ASPNETCORE_ENVIRONMENT, 'Development')
    assert.equal(env.Mongo__ConnectionString, 'mongodb://127.0.0.1:31001')
    assert.equal(env.Redis__ConnectionString, '127.0.0.1:31002')
    assert.equal(env.Redis__Password, '')
    assert.equal(env.ArenaReveal__Enabled, 'false')
    assert.equal(env.ArenaReveal__CatchUpEnabled, 'false')
    assert.equal(env.Forum__ContentModeration__Enabled, 'false')
    assert.equal(env.Forum__ContentModeration__RemindersEnabled, 'false')
    assert.equal(env.AgentRotation__Enabled, 'false')
    assert.equal(env.SmtpEmail__Enabled, 'false')
    assert.equal(env.SmtpEmail__Password, undefined)
    assert.match(env.Jwt__Key, /^[0-9a-f]{64}$/)
    throw failure
  })
  syncBuiltinESMExports()
  const stack = await import(pathToFileURL(runner))
  await assert.rejects(stack.withStack(assert.fail), error => error === failure)
  assert.deepEqual(removed.sort(), ids)
  assert.deepEqual(readdirSync(process.env.TMPDIR), ['jissweb-browser-unrelated'])
})
