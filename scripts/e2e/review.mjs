import { expect as assertion } from 'playwright/test'

const expect = assertion.configure({ timeout: 15_000 })
const button = (root, name) => root.getByRole('button', { name, exact: true })
const keep = '读者提交的第一条回复'
const remove = '读者提交的第二条回复'
const unreleased = 'unreleased-journey'
const pending = '读者稍后会撤回的第三条回复'
const edited = '已经修改但仍然需要复审的回复'

// The isolated stack has no external classifier. Publish real replies from the reader
// account, then seed the classifier outcomes and an unreleased post in the throwaway database.
export async function prepareReview(page, { query }) {
  const form = page.locator('.reply-form')
  for (const body of [keep, remove, pending]) {
    await form.locator('textarea').fill(body)
    await button(form, '发表回复').click()
    await expect(page.locator('.reply-row').filter({ hasText: body })).toHaveCount(1)
  }
  expect(query(`
    const model = db.getSiblingDB('jissweb_model')
    const post = model.forum_posts.findOne({State:'published'})
    if (post.CommentCount !== 3) throw new Error('Expected three public replies')
    model.forum_replies.updateOne({PostId:post._id, Body:${JSON.stringify(pending)}}, {$set:{State:'pending_review'}})
    model.forum_posts.updateOne({_id:post._id}, {$inc:{CommentCount:-1}})
    const bodies = ${JSON.stringify([keep, remove])}
    const rows = bodies.map((body, index) => {
      const reply = model.forum_replies.findOne({PostId:post._id, Body:body, State:'published'})
      if (index === 0) {
        model.forum_replies.updateOne({_id:reply._id}, {$set:{State:'pending_review'}})
        model.forum_posts.updateOne({_id:post._id}, {$inc:{CommentCount:-1}})
      }
      return {TargetType:'reply', TargetId:reply._id, PostId:post._id, BoardId:post.Board,
        AuthorSubId:reply.AuthorSubId, Source:'llm', CreatedAtUtc:new Date(), Verdict:'other',
        Status:index === 0 ? 'pending' : 'flagged', Reason:'合成复审样本'}
    })
    // 模拟分类发生在发表前。移除测试中两条待审回复先前作为普通回复生成的提醒。
    const moderated = model.forum_replies.distinct('_id', {PostId:post._id, State:'pending_review'})
    const withheld = model.forum_in_app_notifications.deleteMany({
      PostId:post._id, Type:'ReplyToPost', ReplyId:{$in:moderated}
    })
    if (moderated.length !== 2 || withheld.deletedCount !== 2) throw new Error('Pending notification fixture mismatch')
    const hidden = ${JSON.stringify(unreleased)}
    model.forum_posts.insertOne({_id:hidden, State:'arena_pending', Board:post.Board,
      Title:'合成私有帖', Body:'等待揭露', AuthorSubId:post.AuthorSubId, CreatedAtUtc:new Date(), ViewCount:0})
    rows.push({TargetType:'post', TargetId:hidden, PostId:hidden, BoardId:post.Board,
      AuthorSubId:post.AuthorSubId, Source:'llm', CreatedAtUtc:new Date(), Status:'pending'})
    model.forum_moderation_queue.insertMany(rows)
    model.forum_moderation_queue.countDocuments({})
  `)).toBe('3')
  await page.reload()
  const count = page.locator('.stat-text').filter({ hasText: '评 1' })
  const ownPending = page.locator('.reply-row').filter({ hasText: pending })
  await expect(count).toBeVisible()
  await expect(ownPending).toContainText(/待审|复审/)
  await button(ownPending, '编辑').click()
  const editor = page.getByPlaceholder('编辑回复内容…')
  await editor.fill(edited)
  await button(page.locator('.reply-edit-actions'), '保存').click()
  const changed = page.locator('.reply-row').filter({ hasText: edited })
  await expect(changed).toContainText(/待审|复审/)
  await expect(count).toBeVisible()
  await page.reload()
  await expect(changed).toContainText(/待审|复审/)
  await button(changed, '删除').click()
  await button(page.locator('.el-message-box'), '删除').click()
  await expect(changed).toHaveCount(0)
  await expect(count).toBeVisible()
  expect(query(`
    const model = db.getSiblingDB('jissweb_model')
    const post = model.forum_posts.findOne({State:'published'})
    if (post.CommentCount !== 1) throw new Error('Deleting a pending reply changed the public count')
    model.forum_replies.countDocuments({PostId:post._id, Body:${JSON.stringify(edited)}, State:'deleted'})
  `)).toBe('1')
  console.log('PASS reader edited and withdrew one pending reply without changing public count')
}

export async function reviewReplies(page, { base, query }, postId) {
  // Use the isolated HTTP client for expected 404s. The admin browser below
  // also must not see the unreleased post in its review count or first page.
  for (const suffix of ['', '/replies']) {
    const res = await page.request.get(base + '/api/forum/posts/' + unreleased + suffix)
    expect(res.status()).toBe(404)
    expect((await res.json()).code).toBe('NOT_FOUND')
    await res.dispose()
  }
  const original = page.viewportSize()
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(base + '/moderation/review-queue')
  const queue = page.locator('.review-queue')
  const row = queue.locator('.review-queue__row')
  await expect(row).toHaveCount(1)
  await expect(row).toContainText(keep)
  await row.locator('.review-queue__toggle').press('Enter')
  await expect(row).toContainText('合成复审样本')
  expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(1)
  await button(row, '通过').tap()
  await expect(queue.locator('.review-queue__empty')).toBeVisible()
  await queue.locator('.review-queue__filter').click()
  await page.getByRole('option', { name: '已标记', exact: true }).click()
  await expect(row).toHaveCount(1)
  await expect(row).toContainText(remove)
  await button(row, '驳回').click()
  await button(page, '驳回并删除').click()
  await expect(queue.locator('.review-queue__empty')).toBeVisible()

  const result = query(`
    const model = db.getSiblingDB('jissweb_model')
    const post = model.forum_posts.findOne({State:'published'})
    JSON.stringify({
      count:post.CommentCount,
      privatePost:model.forum_posts.countDocuments({_id:${JSON.stringify(unreleased)}, State:'arena_pending', ViewCount:0}),
      privateRow:model.forum_moderation_queue.countDocuments({TargetId:${JSON.stringify(unreleased)}, Status:'pending'}),
      states:model.forum_moderation_queue.distinct('Status',{TargetType:'reply'}).sort(),
      audits:model.forum_moderation_audit.countDocuments({TargetType:'reply',
        Action:{$in:['content.approve','content.reject']}, 'Metadata.boardId':'general'}),
      unfinished:model.forum_moderation_queue.countDocuments({InProgress:{$exists:true}}),
      receipts:model.forum_replies.countDocuments({PendingReviewCounts:{$exists:true}}) +
        model.forum_posts.countDocuments({PendingReviewCounts:{$exists:true}})
    })
  `)
  expect(JSON.parse(result)).toEqual({
    count: 1, privatePost: 1, privateRow: 1, states: ['approved', 'rejected'], audits: 2, unfinished: 0, receipts: 0,
  })
  await page.setViewportSize(original)
  // Keep the queue on the protected tab. The public detail must remain usable
  // after sign-out, but lose its moderator controls.
  const detail = await page.context().newPage()
  await detail.goto(base + '/posts/' + postId)
  await expect(button(detail, '取消置顶')).toBeVisible()
  await expect(detail.locator('.reply-row')).toHaveCount(1)
  await expect(detail.locator('.reply-row')).toContainText(keep)
  await expect(detail.locator('.stat-text').filter({ hasText: '评 1' })).toHaveCount(1)
  console.log('PASS unreleased detail and replies return 404, admin queue excludes private post')
  console.log('PASS approve and reject, audit boards, reply count and decision cleanup')
  return detail
}
