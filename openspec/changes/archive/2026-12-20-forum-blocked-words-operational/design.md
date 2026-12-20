# 设计：屏蔽词运营化（forum-blocked-words-operational）

## 上下文

`IForumBlockedWordFilter.Evaluate` 被 `ForumPostsController`（Create/CreateReply/UpdatePost/UpdateReply）、`ForumDraftsController.PublishDraft`、`ArenaRevealService` 等同步调用；目前依赖 `IOptions<ForumBlockedWordsOptions>` 的 `Enabled/Handling/Words`。新增运营后端需要保持这些调用点语义（agent 豁免、local 只回显不入库、reject 400 `BLOCKED_CONTENT`），并把词表来源切换为可热更新的 MongoDB 集合。

## 决策

### D1 集合模型与索引

集合名 `forum_blocked_words`，`ForumBlockedWordRecord`：

| 字段（BSON） | 说明 |
| --- | --- |
| `_id` | ObjectId 字符串主键 |
| `word` | 规范化（trim + ToLowerInvariant）后的唯一词，1–64 字符，唯一索引 `uniq_blocked_word` |
| `createdBy` | 创建者 JWT `sub`；配置迁移为 `config-seed` |
| `createdAtUtc` | 创建时间 |
| `isEnabled` | 是否生效，默认 true；停用保留记录便于审计/再启用 |
| `updatedAtUtc` / `updatedBy` | 可选最后修改审计 |

`ForumMongoSetup.EnsureIndexes` 在启动时创建唯一索引；新增/改词遇 Mongo 重复键返回 409 `BLOCKED_WORD_CONFLICT`。

### D2 配置模式与兼容

`ForumBlockedWordsOptions` 增 `UseRegistry=true`、`CacheTtlSeconds=30`。`Enabled` 仍为总开关（默认 false），`Handling` 仍 default `local` / `reject`。当 `Enabled=false` 时直接 Pass，不触库、不读缓存。`UseRegistry=false` 或旧单参数 `new ForumBlockedWordFilter(options)` 保持静态 `Words` 行为，便于已有部署回滚/既有静态测试。注册表模式（默认）只使用 Mongo 启用词，不再把静态 `Words` 合并进运行词表（避免删掉 DB 词仍被配置复活）。

### D3 缓存与热刷新

`ForumBlockedWordFilter` 在单例内保存 `WordSnapshot(string[] Words, DateTime ExpiresAtUtc)`，volatile 引用 + 锁只允许一个刷新者；TTL = `max(1, CacheTtlSeconds)` 秒。查询 `find({isEnabled:true}).project({word:1})` 后规范化去重。命中缓存直接遍历仅内存词表；未命中同步查询（单次小集合）。`InvalidateCache()` 清空快照，`AdminBlockedWordsController` 在创建/更新/删除成功后调用（共享单例，本进程立即生效）。其它实例无通知，最迟 TTL 后刷新；无需重启。读取异常：记录 Warning，优先返回上次成功快照（缩短下次重试为 1 秒内），否则回落静态 `Words`（fail-safe 可用性），不抛出到写请求。

### D4 管理 API 与权限

路由 `api/forum/admin/blocked-words`，`[Authorize]` + 新增 `[RequireForumGlobalModerator]`：

- **权限最小化（安全复核加固）**：`RequireForumModerator` 只检查 `forumRole`，不检查 `forumBoardIds`；新属性允许 `admin`，或 `moderator` 的 scope 经 `ForumModerationAccessService.GetModeratorBoardIdScope` 解析后覆盖 `Forum:Boards` 的所有已配置 id（无 board claim 的 legacy 全局版主仍按原语义得到全部板块）。仅部分板块版主返回 403，不能读取/写入全站词表。member 403、匿名 401、admin/全局 moderator 200。该设计比 `AdminTagsController` 的粗粒度鉴权更严格。

- `GET ?page=1&pageSize=20&q=&isEnabled=true|false` → `ApiResult<PagedBlockedWordsDto>{ items [{id,word,isEnabled,createdBy,createdAtUtc,updatedBy,updatedAtUtc}], totalCount,page,pageSize }`，按 `createdAtUtc` 倒序，分页上限 50。
- `POST {word}` → trim/lower 后插入（`createdBy=JWT sub`,`isEnabled=true`）；空/超长 400 `INVALID_BLOCKED_WORD`，重复 409 `BLOCKED_WORD_CONFLICT`。
- `PATCH {id}` body 至少含 `word` 或 `isEnabled`（可同时）；空/超长/全空更新 400，未找到 404 `BLOCKED_WORD_NOT_FOUND`，改词撞唯一键 409；成功更新 `updatedAtUtc/updatedBy` 并失效缓存。
- `DELETE {id}` 硬删除并失效缓存；不存在 404。

### D5 初始化迁移

`ForumMongoSetup.SeedBlockedWordsFromConfigAsync` 在 `Program` 启动、索引创建后调用：仅 `UseRegistry=true` 且 `Words` 非空时执行。以独立 `forum_migrations` 集合的 `_id="blocked_words_static_seed_v1"` 为完成标记；未标记时逐词对 `Word` 做 `$setOnInsert` upsert（`createdBy="config-seed"`、`isEnabled=true`、服务端 id/时间），**不覆盖已有运营记录/停用状态**。全部词处理成功后才插入 marker；非并发重复键异常向上抛出阻止应用启动，下次重启重试补齐。并发首启时同一个词或 marker 的重复键仅视为另一实例已完成同操作。marker 永久化后运营商删除任意/全部词不会被重启复活（不再以 count==0 推断迁移完成，静态配置在标记后也不再重新导入）。`UseRegistry=false` 不 seed。

### D6 前端管理页

新增 `AdminBlockedWordsView.vue`（路由 `/admin/blocked-words`，`moderation-blocked-words`，requiresAuth+requiresModerate；`/admin/blocked-words` 重定向保留）。治理 Hub Tabs 新增「屏蔽词管理」。复用标签管理的 Element Plus 列表/分页/对话框与 `AdminTagsView` CSS 变量布局（`--space-*`, `--color-*`, `--border-color`, `--el-color-danger`），无硬编码颜色/间距。`clients.ts` 提供 DTO 与 list/create/update/delete 函数；`useAdminBlockedWords.ts` 封装列表加载/操作，view 不直接调客户端（与 `useAdminTags` 同约定）。操作：新增、编辑词、启用/禁用、删除确认与错误消息。

## 并发与一致性

- 管理端写后只失效当前实例；多实例在下一次 TTL 过期后读到新词表。默认 30 秒可从业务容忍窗口调整；要求秒级全实例一致需另立变更引入 pub/sub。
- 缓存刷新使用引用原子替换，旧快照在途读安全；刷新中的并发请求阻塞在锁，单次查询后继续。
- 删除/停用词仅影响之后 Evaluate 请求，不追溯已有内容。
- 迁移以逐词 `$setOnInsert` + marker 完成，并发同词/同 marker 重复键被忽略；其他失败不吞。marker 之后运营删除不会复活静态词；若首次启动时静态 `Words` 为空，则不会写 marker（之后配置新增静态词仍会触发首次迁移），运营应在首次上线配置好词表。

## 风险

- 默认 `UseRegistry=true` 为数据源切换：若 Mongo 不可用且有旧快照，会继续使用陈旧词表并每秒重试；无旧快照才回落静态配置，此时新增的 DB 词不生效（可用性回退，不是严格安全 fail-closed）。启用词表作为安全控制前应监控 Warning 日志/健康告警，不把回退称为 fail-safe。
- 迁移失败（非并发重复键）会抛错阻止启动，不再静默漏词；多实例首次启动并发重复键容忍并最终由 marker 统一。静态配置在 marker 后不再导入，运营以 DB 为准。
- 仅超级版主/管理员全局限定，无按版区词表范围；UI 未做拖拽/批量导入。前端黄金路径需在后续可用浏览器环境人工验收（本轮若无法则明确记未验证及原因）。
