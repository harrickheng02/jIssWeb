import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import test from 'node:test'

// Only shell builtins are reachable. Trace commands on fd 3, separately from Docker output.
function run(group, cached, ...results) {
  const result = spawnSync('/bin/bash', ['-c', `
    exec 3>&1
    sleep() { echo "sleep $*" >&3; }
    timeout() { shift 2; "$@"; }
    docker() {
      echo "$*" >&3
      if [[ "$1 $2" == 'image inspect' ]]; then
        [[ "$CACHED" == all || "$CACHED" == "$3" ]]
        return
      fi
      [[ "$1" == pull ]] || return 42
      read -r response || return 99
      [[ "$response" == ok ]] && return 0
      [[ "$response" == timeout ]] && return 124
      echo "$response?token=synthetic-secret" >&2
      return 17
    }
    source scripts/workflow/pull-test-images.sh "$1"
  `, 'test', group], {
    encoding: 'utf8', env: { PATH: '/nonexistent', CACHED: cached }, input: results.join('\n') + '\n',
  })
  assert.doesNotMatch(result.stdout + result.stderr, /synthetic-secret/)
  return result
}

test('后端包升级时核对两张默认镜像，浏览器跟随实际栈，缓存命中不拉取', () => {
  const project = readFileSync('backend/tests/JIssWeb.Model.Api.Tests/JIssWeb.Model.Api.Tests.csproj', 'utf8')
  assert.match(project, /Include="Testcontainers\.Redis"\s+Version="4\.4\.0"/, '升级后请核对 Redis 和 Ryuk 默认标签')
  const stack = readFileSync('scripts/e2e/stack.mjs', 'utf8')
  const browser = [...stack.matchAll(/\bcontainer\(\s*['"]([^'"]+)['"]/g)].map(m => m[1])
  for (const [group, images] of [['backend', ['testcontainers/ryuk:0.9.0', 'redis:7.0']], ['browser', browser]]) {
    const result = run(group, 'all')
    assert.equal(result.status, 0, result.stderr)
    assert.deepEqual(result.stdout.trim().split('\n'), images.map(image => 'image inspect ' + image))
  }
})

test('Docker Hub 鉴权 502 与超时只重试缺失镜像，成功后继续', () => {
  const result = run('backend', '', 'failed to authorize: 502 Bad Gateway', 'timeout', 'ok', 'ok')
  assert.equal(result.status, 0, result.stderr)
  assert.match(result.stderr, /HTTP 502/)
  assert.deepEqual(result.stdout.trim().split('\n'), [
    'image inspect testcontainers/ryuk:0.9.0',
    'pull --quiet testcontainers/ryuk:0.9.0', 'sleep 5',
    'pull --quiet testcontainers/ryuk:0.9.0', 'sleep 10',
    'pull --quiet testcontainers/ryuk:0.9.0',
    'image inspect redis:7.0', 'pull --quiet redis:7.0',
  ])
})

test('临时失败最多拉三次，永久失败立即保留退出码', () => {
  for (const [error, count] of [['503 Service Unavailable', 3], ['TLS handshake timeout', 3], ['401 Unauthorized', 1], ['manifest unknown', 1]]) {
    const result = run('browser', 'mongo:7.0', error, error, error, 'ok')
    assert.equal(result.status, 17, result.stderr)
    assert.equal(result.stdout.match(/^pull --quiet redis:7-alpine$/gm)?.length, count)
    assert.equal(result.stdout.match(/^sleep /gm)?.length ?? 0, count - 1)
    assert.doesNotMatch(result.stdout, /pull .*mongo/)
  }
})

test('错误的镜像组不执行 Docker', () => {
  const result = run('unknown', 'all')
  assert.equal(result.status, 2, result.stderr)
  assert.equal(result.stdout, '')
})
