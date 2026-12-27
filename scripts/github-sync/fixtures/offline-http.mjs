// Preloaded in an isolated CLI process. No request ever falls through to the network.
import { appendFileSync, readFileSync } from 'node:fs'

const responses = JSON.parse(readFileSync('responses.json', 'utf8'))
globalThis.fetch = async (url, options = {}) => {
  const u = new URL(url)
  const github = process.env.PM_SYNC_PROVIDER === 'github'
  const base = github
    ? 'https://api.github.com/repos/example/project/'
    : 'https://gitee.com/api/v5/repos/example/project/'
  const authorized = github
    ? options.headers.Authorization === 'Bearer offline'
    : u.searchParams.get('access_token') === 'offline'
  if (!url.startsWith(base) || !authorized) throw new Error('Unexpected target or credentials')
  u.searchParams.delete('access_token')
  const key = (options.method || 'GET') + ' ' + u.pathname.split('/').slice(github ? 4 : 6).join('/')
  const request = { key, query: Object.fromEntries(u.searchParams), body: JSON.parse(options.body || 'null') }
  appendFileSync('requests.jsonl', JSON.stringify(request) + '\n')
  const response = responses[key]?.shift()
  if (!response) throw new Error('Unexpected request: ' + key)
  return Response.json(response.data, { status: response.status || 200 })
}
