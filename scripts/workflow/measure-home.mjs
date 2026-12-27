// Run after vite build --manifest. Include both the eager entry and the lazy home page.
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { gzipSync } from 'node:zlib'

const paths = process.argv.slice(2)
for (const dir of paths.length ? paths : ['frontend/dist']) {
  const manifest = JSON.parse(readFileSync(join(dir, '.vite/manifest.json'), 'utf8'))
  const html = readFileSync(join(dir, 'index.html'), 'utf8')
  const files = new Set([...html.matchAll(/(?:src|href)="\/(assets\/[^"]+\.(?:js|css))"/g)].map(m => m[1]))
  const visited = new Set()
  function visit(key) {
    if (visited.has(key)) return
    visited.add(key)
    const item = manifest[key]
    files.add(item.file)
    item.css?.forEach(file => files.add(file))
    item.imports?.forEach(visit)
  }
  visit('index.html')
  visit('src/views/HomeView.vue')

  const rows = [...files].map(file => {
    const raw = readFileSync(join(dir, file))
    return { file, bytes: raw.length, gzip: gzipSync(raw).length }
  })
  console.log(dir)
  if (process.env.DETAIL) console.table(rows)
  for (const extension of ['.js', '.css', '']) {
    const matches = rows.filter(row => row.file.endsWith(extension))
    const sum = key => matches.reduce((total, row) => total + row[key], 0)
    console.log(extension || 'all', { count: matches.length, bytes: sum('bytes'), gzip: sum('gzip') })
  }
}
