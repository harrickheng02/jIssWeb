/** 同一账号续期也可能改变角色或管辖板块。只改变板块顺序时仍属同一授权。 */
export function forumScopeKey(auth: { forumRole: string; forumBoardIds: readonly string[] }): string {
  return JSON.stringify([auth.forumRole, [...auth.forumBoardIds].sort()])
}
