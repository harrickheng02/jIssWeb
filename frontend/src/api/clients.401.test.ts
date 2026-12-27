import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'

vi.mock('@/utils/authRedirect', () => ({
  redirectToLogin: vi.fn().mockResolvedValue(undefined),
}))

import { getProfile } from './clients'
import { redirectToLogin } from '@/utils/authRedirect'

let refreshCalls = 0

const server = setupServer(
  // BFF refresh endpoint (now used by the 401 interceptor)
  http.post('http://localhost:3000/api/bff/auth/refresh', async () => {
    refreshCalls++
    return HttpResponse.json({
      success: true,
      data: {
        accessToken: 'new-access',
        accessTokenExpiresAtUtc: new Date().toISOString(),
      },
    })
  }),
  http.get('http://localhost:3000/api/profile', ({ request }) => {
    const auth = request.headers.get('authorization') ?? ''
    if (auth.includes('bad-access')) {
      return HttpResponse.json({ success: false }, { status: 401 })
    }
    return HttpResponse.json({
      success: true,
      data: {
        id: '1',
        ownerUserId: 'u',
        nickname: '',
        birthDate: '',
        gender: '',
        createdAtUtc: new Date().toISOString(),
        updatedAtUtc: new Date().toISOString(),
      },
    })
  }),
)

beforeAll(() => {
  server.listen({ onUnhandledRequest: 'error' })
})

afterEach(() => {
  server.resetHandlers()
  refreshCalls = 0
  vi.mocked(redirectToLogin).mockClear()
})

afterAll(() => {
  server.close()
})

describe('401 refresh', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
  })

  it('401 后 BFF refresh 一次并重试成功', async () => {
    const auth = useAuthStore()
    auth.applyAuthSession('bad-access')
    const res = await getProfile()
    expect(res.success).toBe(true)
    expect(res.data?.id).toBe('1')
    expect(refreshCalls).toBe(1)
  })

  it('并行 401 只触发一次 BFF refresh', async () => {
    const auth = useAuthStore()
    auth.applyAuthSession('bad-access')
    const [a, b] = await Promise.all([getProfile(), getProfile()])
    expect(a.success && b.success).toBe(true)
    expect(refreshCalls).toBe(1)
  })

  it('BFF refresh 失败时清会话并调用 redirectToLogin', async () => {
    server.use(
      http.post('http://localhost:3000/api/bff/auth/refresh', () =>
        HttpResponse.json({ success: false }, { status: 401 }),
      ),
    )
    const auth = useAuthStore()
    auth.applyAuthSession('bad-access')
    await expect(getProfile()).rejects.toBeDefined()
    expect(auth.token).toBeNull()
    expect(redirectToLogin).toHaveBeenCalled()
  })
})

describe('保护身份切换中的请求', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
  })

  it('原请求返回 401 时已切换账号，不发刷新或以新身份重试', async () => {
    const auth = useAuthStore()
    auth.applyAuthSession('bad-access')
    let requests = 0
    server.use(
      http.get('http://localhost:3000/api/profile', () => {
        requests++
        auth.applyAuthSession('another-account')
        return HttpResponse.json({ success: false }, { status: 401 })
      }),
    )
    await expect(getProfile()).rejects.toBeDefined()
    expect(auth.token).toBe('another-account')
    expect(requests).toBe(1)
    expect(refreshCalls).toBe(0)
    expect(redirectToLogin).not.toHaveBeenCalled()
  })

  it.each([200, 401])('迟到的刷新 %i 不更新后续会话', async status => {
    const auth = useAuthStore()
    auth.applyAuthSession('bad-access')
    server.use(
      http.post('http://localhost:3000/api/bff/auth/refresh', () => {
        auth.clearAuth()
        auth.applyAuthSession('current')
        return HttpResponse.json({ success: status === 200, data: { accessToken: 'stale' } }, { status })
      }),
    )
    await expect(getProfile()).rejects.toBeDefined()
    expect(auth.token).toBe('current')
    expect(redirectToLogin).not.toHaveBeenCalled()
  })
})
