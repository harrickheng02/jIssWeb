// Cookie mutations must finish in order, even if a delayed refresh overlaps a logout.
// Web Locks also serializes requests from other tabs on the same origin.
let pending: Promise<void> = Promise.resolve()

export function sessionRequest<T>(request: () => Promise<T>): Promise<T> {
  if (navigator.locks?.request) return navigator.locks.request('jissweb.session', request)
  const result = pending.then(request)
  pending = result.then(() => undefined, () => undefined)
  return result
}
