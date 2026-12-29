import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { defineConfig } from 'vitest/config'
import vue from '@vitejs/plugin-vue'

const __dirname = path.dirname(fileURLToPath(import.meta.url))

export default defineConfig({
  // public/ 下的根路径由浏览器解析，避免在 Windows 把 /icons/... 转为无盘符的 file URL。
  plugins: [vue({ template: { transformAssetUrls: { includeAbsolute: false } } })],
  resolve: {
    alias: { '@': path.resolve(__dirname, 'src') },
  },
  test: {
    setupFiles: ['./src/vitest.setup.ts'],
    environment: 'happy-dom',
    server: {
      deps: {
        inline: ['msw'],
      },
    },
  },
})
