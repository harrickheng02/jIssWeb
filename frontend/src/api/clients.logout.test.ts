import { http, HttpResponse } from 'msw'
import { setupServer } from 'msw/node'
import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { useAuthStore } from '@/stores/auth'
import { bffEstablish, bffLogin, bffRevoke, updateProfile } from './clients'

const path = 'http://localhost:3000/api/bff/auth/revoke'
const server = setupServer()
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }))
afterEach(() => server.resetHandlers())
afterAll(() => server.close())

describe('显式退出', () => {
  beforeEach(() => {
    sessionStorage.clear()
    setActivePinia(createPinia())
    useAuthStore().applyAuthSession('current')
  })

  it('立即清理本地状态，只以当前 Bearer 撤销一次', async () => {
    const check = vi.fn()
    server.use(http.post(path, ({ request }) => {
      check(request.headers.get('authorization'), request.headers.get('x-bff-source'))
      return HttpResponse.json({ success: true })
    }))
    const result = bffRevoke()
    expect(useAuthStore().token).toBeNull()
    expect(await result).toBe(true)
    expect(check).toHaveBeenCalledExactlyOnceWith('Bearer current', 'web')
  })

  it.each([502, 200])('未确认撤销（HTTP %i）时仍清理本地状态', async status => {
    server.use(http.post(path, () => HttpResponse.json({ success: false }, { status })))
    expect(await bffRevoke()).toBe(false)
    expect(useAuthStore().token).toBeNull()
  })
})

it('发出请求的同一轮切换账号，不用后一个账户发出前者的写入', async () => {
  setActivePinia(createPinia())
  const auth = useAuthStore()
  const seen = vi.fn()
  server.use(http.put('http://localhost:3000/api/profile', ({ request }) => {
    seen(request.headers.get('authorization'))
    return HttpResponse.json({ success: true })
  }))
  auth.applyAuthSession('first')
  const save = updateProfile({ nickname: '第一位用户' })
  auth.applyAuthSession('second')
  await save
  expect(seen).toHaveBeenCalledExactlyOnceWith('Bearer first')
})

it('登录请求完成前退出，迟到的登录结果无效', async () => {
  setActivePinia(createPinia())
  const auth = useAuthStore()
  server.use(http.post('http://localhost:3000/api/bff/auth/login', () => {
    auth.clearAuth()
    return HttpResponse.json({ success: true, data: { accessToken: 'stale' } })
  }))
  await expect(bffLogin('test@example.test', 'example')).rejects.toThrow('会话已切换')
  expect(auth.token).toBeNull()
})

it('其他标签已换账号，旧标签退出时不能撤销新账号或覆盖共享代号', async () => {
  setActivePinia(createPinia())
  const auth = useAuthStore()
  auth.applyAuthSession('old')
  localStorage.setItem('jissweb.session.generation', 'another-login')
  const called = vi.fn()
  server.use(http.post(path, () => {
    called()
    return HttpResponse.json({ success: true })
  }))
  expect(await bffRevoke()).toBe(false)
  expect(called).not.toHaveBeenCalled()
  expect(auth.token).toBeNull()
  expect(localStorage.getItem('jissweb.session.generation')).toBe('another-login')
  expect(localStorage.getItem('jissweb.session.hint')).toBe('1')
})

describe('验证邮箱或重置密码后建立会话', () => {
  const session = { refreshToken: 'temporary', accessToken: 'verified' }
  const establish = 'http://localhost:3000/api/bff/auth/establish'
  beforeEach(() => {
    sessionStorage.clear()
    setActivePinia(createPinia())
  })

  it('确认 Cookie 成功建立后应用 Access Token', async () => {
    const auth = useAuthStore()
    const seen = vi.fn()
    server.use(http.post(establish, async ({ request }) => {
      seen(await request.json())
      return HttpResponse.json({ success: true })
    }))
    expect(await bffEstablish(session, auth.sessionVersion)).toBe(true)
    expect(seen).toHaveBeenCalledExactlyOnceWith({ refreshToken: 'temporary' })
    expect(auth.token).toBe('verified')
  })

  it('先前账号的兑换结果不得更新当前账号 Cookie', async () => {
    const auth = useAuthStore()
    const version = auth.sessionVersion
    auth.applyAuthSession('newer')
    const called = vi.fn()
    server.use(http.post(establish, () => {
      called()
      return HttpResponse.json({ success: true })
    }))
    expect(await bffEstablish(session, version)).toBe(false)
    expect(called).not.toHaveBeenCalled()
    expect(auth.token).toBe('newer')
  })

  it('建立 Cookie 期间已退出时忽略迟到的结果', async () => {
    const auth = useAuthStore()
    server.use(http.post(establish, () => {
      auth.clearAuth()
      return HttpResponse.json({ success: true })
    }))
    expect(await bffEstablish(session, auth.sessionVersion)).toBe(false)
    expect(auth.token).toBeNull()
  })

  it('不能确认 Cookie 已建立时不进入临时登录状态', async () => {
    const auth = useAuthStore()
    server.use(http.post(establish, () => HttpResponse.json({ success: false }, { status: 502 })))
    expect(await bffEstablish(session, auth.sessionVersion)).toBe(false)
    expect(auth.token).toBeNull()
  })
})
