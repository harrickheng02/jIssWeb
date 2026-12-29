import { execFileSync, spawn } from 'node:child_process'
import { randomBytes } from 'node:crypto'
import { once } from 'node:events'
import { copyFileSync, cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, symlinkSync } from 'node:fs'
import { createServer } from 'node:net'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { createInterface } from 'node:readline'
import { setTimeout as delay } from 'node:timers/promises'
import { fileURLToPath } from 'node:url'

const root = fileURLToPath(new URL('../../', import.meta.url))
const host = '127.0.0.1'
const secret = () => randomBytes(32).toString('hex')
const dockerCli = (args, timeout = 10_000) => execFileSync('docker', args, {
  encoding: 'utf8', stdio: 'pipe', timeout, killSignal: 'SIGKILL',
}).trim()

// Published ports must belong to this machine. Resolve the active context once and pin it.
function localDocker() {
  const endpoint = dockerCli(['context', 'inspect', '--format', '{{.Endpoints.docker.Host}}'])
  for (const value of [endpoint, process.env.DOCKER_HOST ?? endpoint]) {
    if (!value.startsWith('unix:///') && !value.startsWith('npipe:////./pipe/')) {
      throw new Error('Browser checks require a local Docker socket')
    }
  }
  return (args, timeout) => dockerCli(['--host=' + endpoint, ...args], timeout)
}

const loopback = port => 'http://' + host + ':' + port

async function freePort() {
  const server = createServer().listen(0, host)
  await once(server, 'listening')
  const { port } = server.address()
  server.close()
  await once(server, 'close')
  return port
}

async function waitFor(name, check) {
  const deadline = Date.now() + 45_000
  while (Date.now() < deadline) {
    if (await check()) return
    await delay(200)
  }
  throw new Error(name + ' failed readiness check')
}

async function ready(name, url) {
  const path = name === 'Vite' ? '/' : name === 'Frontend.Bff' ? '/api/bff/bootstrap' : '/api/health'
  const response = await fetch(url + path, { signal: AbortSignal.timeout(2000), redirect: 'error' })
  if (!response.ok) {
    await response.body?.cancel()
    return false
  }
  if (name === 'Vite') return (await response.text()).includes('/src/main.ts')
  const { success, data } = await response.json()
  if (!success) return false
  if (name !== 'Frontend.Bff') return data === name.split('.')[0].toLowerCase()
  return ['user', 'customer'].every(api => data.services.some(s => s.name === api && s.available === true))
}

async function stop(child) {
  if (!child.pid || child.exitCode !== null || child.signalCode) return
  const force = setTimeout(() => child.kill('SIGKILL'), 5000)
  try {
    child.kill()
    await once(child, 'exit')
  } finally {
    clearTimeout(force)
  }
}

// All writes target containers created for this run. Never read an existing Mongo/Redis URL.
export async function withStack(test, { seed, recoverReveals = false, localModeration = false } = {}) {
  const docker = localDocker()
  const directory = mkdtempSync(join(tmpdir(), 'jissweb-browser-'))
  const containers = []
  const processes = []
  const services = ['User.Api', 'Customer.Api', 'Model.Api', 'Accounting.Api', 'Report.Api', 'Frontend.Bff', 'Gateway.Api']
  const project = name => join(root, 'backend/src/JIssWeb.' + name)
  const dll = name => join(project(name), 'bin/Debug/net8.0/JIssWeb.' + name + '.dll')
  const verification = new Map()
  function container(image, port) {
    const file = join(directory, port + '.cid')
    containers.push(file)
    const id = docker(['run', '--rm', '--cidfile', file, '-d', '-p', host + '::' + port, image], 180_000)
    const address = docker(['port', id, port + '/tcp'])
    if (!/^127\.0\.0\.1:\d+$/.test(address)) throw new Error('Expected a loopback container port')
    return { id, address }
  }

  async function launch(name, command, args, cwd, options, url) {
    if (cleaning) throw new Error('Startup interrupted')
    const env = { ...options, HOME: directory, TMPDIR: directory }
    for (const key of ['PATH', 'DOTNET_ROOT', 'LD_LIBRARY_PATH', 'LANG']) {
      if (process.env[key]) env[key] = process.env[key]
    }
    const child = spawn(command, args, { cwd, env, stdio: ['ignore', 'pipe', 'pipe'] })
    processes.push(child)
    let failure
    child.once('error', err => { failure = err })
    for (const stream of [child.stdout, child.stderr]) {
      createInterface({ input: stream }).on('line', line => {
        // Capture only mail sent to our synthetic signups. Never write verification URLs to logs.
        const match = name === 'User.Api' && line.match(/verify-email to=(\S+) .* link=(\S+)/)
        if (match) verification.set(match[1], match[2])
        if (line.includes('Unhandled exception')) failure = new Error(name + ': ' + line.split(':')[0])
      })
    }
    await waitFor(name, async () => {
      if (failure) throw failure
      if (child.exitCode !== null || child.signalCode) throw new Error(name + ' exited during startup')
      return ready(name, url).catch(() => false)
    })
  }

  async function cleanup() {
    const outcomes = await Promise.allSettled(processes.map(stop))
    const errors = outcomes.filter(r => r.status === 'rejected').map(r => r.reason)
    for (const file of containers) {
      try {
        if (!existsSync(file)) continue
        const id = readFileSync(file, 'utf8').trim()
        if (/^[0-9a-f]{64}$/.test(id)) docker(['rm', '-f', id])
      } catch (error) { errors.push(error) }
    }
    try { rmSync(directory, { recursive: true, force: true }) } catch (error) { errors.push(error) }
    if (errors.length) throw new AggregateError(errors, 'Browser stack cleanup failed')
  }

  let cleaning, failed
  const close = () => cleaning ??= cleanup()
  const interrupt = signal => close().finally(() => process.exit(signal === 'SIGINT' ? 130 : 143))
  process.on('SIGINT', interrupt)
  process.on('SIGTERM', interrupt)
  try {
    for (const name of services) {
      if (!existsSync(dll(name))) throw new Error('Build backend/src/JIssWeb.sln first. Missing ' + name)
    }
    const mongo = container('mongo:7.0', 27017)
    const redis = container('redis:7-alpine', 6379)
    const query = (expression, timeout) => docker(['exec', mongo.id, 'mongosh', '--quiet', 'jissweb_user', '--eval', expression], timeout)
    await waitFor('Redis', () => {
      try { return docker(['exec', redis.id, 'redis-cli', 'ping'], 3000) === 'PONG' } catch { return false }
    })
    await waitFor('MongoDB', () => {
      try { return query("db.adminCommand('ping').ok", 5000) === '1' } catch { return false }
    })

    await seed?.(query)

    const port = {}
    for (const name of [...services, 'Vite']) {
      let next
      do { next = await freePort() } while (Object.values(port).includes(next))
      port[name] = next
    }
    const url = name => loopback(port[name])
    const base = url('Vite')
    const common = {
      ASPNETCORE_ENVIRONMENT: 'Development',
      Mongo__ConnectionString: 'mongodb://' + mongo.address,
      Redis__ConnectionString: redis.address,
      Redis__Password: '',
      Jwt__Key: secret(),
      InternalService__ApiKey: secret(),
      UserService__BaseUrl: url('User.Api'),
      SmtpEmail__Enabled: 'false',
      ArenaReveal__Enabled: recoverReveals ? 'true' : 'false',
      ArenaReveal__CatchUpEnabled: 'false',
      Forum__ContentModeration__Enabled: localModeration ? 'true' : 'false',
      Forum__ContentModeration__RemindersEnabled: localModeration ? 'true' : 'false',
      AgentRotation__Enabled: 'false',
      AgentScheduler__Enabled: 'false',
      Captcha__Enabled: 'false',
      Registration__Enabled: 'true',
      EmailVerification__Secret: secret(),
      EmailVerification__LinkBaseUrl: base + '/api/auth/verify-email',
      EmailVerification__SuccessRedirectUrl: base + '/register/verified',
    }
    const vite = { VITE_DEV_SERVER_PORT: port.Vite, VITE_TURNSTILE_SITE_KEY: '' }
    for (const name of services) {
      const prefix = name.split('.')[0]
      const cluster = name === 'Frontend.Bff' ? 'frontend-bff' : prefix.toLowerCase() + '-service'
      const suffix = name === 'Frontend.Bff' ? 'BFF' : name === 'Gateway.Api' ? 'GATEWAY' : prefix.toUpperCase() + '_API'
      vite['VITE_PROXY_' + suffix + '_PORT'] = port[name]
      if (name === 'Gateway.Api') continue
      common['ReverseProxy__Clusters__' + cluster + '__Destinations__d1__Address'] = url(name) + '/'
      common['DownstreamServices__' + prefix + 'ApiBaseUrl'] = url(name)
    }
    // Use a clean content root so local overrides cannot send mail or connect to another database.
    for (const name of services) {
      const cwd = join(directory, name)
      mkdirSync(cwd)
      copyFileSync(join(project(name), 'appsettings.json'), join(cwd, 'appsettings.json'))
      await launch(name, 'dotnet', [dll(name)], cwd, { ...common, Kestrel__Endpoints__Local__Url: url(name) }, url(name))
    }
    // Vite's config reads .env from its parent directory. Keep that parent clean as well.
    const frontend = join(directory, 'frontend')
    mkdirSync(frontend)
    for (const file of ['src', 'public', 'index.html', 'package.json', 'vite.config.ts', 'tsconfig.json', 'tsconfig.app.json', 'tsconfig.node.json']) {
      cpSync(join(root, 'frontend', file), join(frontend, file), { recursive: true })
    }
    // Resolve dependencies from the parent, leaving frontend/node_modules/.vite private to this run.
    const modules = join(directory, 'node_modules')
    symlinkSync(join(root, 'frontend/node_modules'), modules, 'junction')
    await launch('Vite', process.execPath, [join(modules, 'vite/bin/vite.js'), '--host', host, '--strictPort'],
      frontend, vite, base)
    await test({ base, query, verification })
  } catch (error) {
    failed = true
    throw error
  } finally {
    try {
      await close()
    } catch (error) {
      if (!failed) throw error
      console.error(error.message)
    } finally {
      process.off('SIGINT', interrupt)
      process.off('SIGTERM', interrupt)
    }
  }
}
