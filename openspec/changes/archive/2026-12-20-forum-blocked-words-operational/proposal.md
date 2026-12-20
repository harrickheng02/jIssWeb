# 提案：反机器人 change-E 屏蔽词运营化（forum-blocked-words-operational）

## 背景

Issue #29（父 Issue #24）要求把屏蔽词从静态 `appsettings` 的 `Forum:BlockedWords:Words` 升级为可运营的 Mongo 注册表。当前 `ForumBlockedWordFilter` 只读 `IOptions<ForumBlockedWordsOptions>`，词表改动必须改配置并重启；版主/管理员没有列表、新增、禁用、删除入口；既有反垃圾写路径（发帖、回复、草稿发布、自编辑、图灵场生成内容）已统一调用 `IForumBlockedWordFilter`，可在此集中替换数据源。前置 change-A/B/C/D 均已交付。

## 目标

- 新增 `forum_blocked_words` 集合：`word` 唯一索引，记录 `createdBy`、`createdAtUtc`、`isEnabled`（以及更新审计字段）。
- 新增仅**全局论坛版主**（`forumRole=moderator` 且板块 scope 覆盖全部已配置板块）或 `admin` 可用的 `AdminBlockedWordsController`：分页/搜索/状态筛选列表、新增、更新（改词/启用/停用）、删除；返回统一 `ApiResult` 与明确错误码。仅管理单个/部分板块的版主不得改全站词表（安全复核加固，比 AdminTags 的角色级鉴权更严）。
- `ForumBlockedWordFilter` 在注册表模式（默认 `UseRegistry=true`）下读 Mongo 中启用的词；进程内快照缓存，`CacheTtlSeconds` 可配置（默认 30 秒）；管理端写入后立即失效本实例缓存，多实例由 TTL 刷新；Mongo 读取失败使用最后成功快照，首次失败回落静态配置。
- 可选地保留 `UseRegistry=false` 静态模式兼容既有配置/测试；`Enabled` 仍是总开关、`Handling` 仍为 `local|reject`，所有既有写路径（含 publish/PUT 与图灵场生成内容）自动使用新数据源。
- 启动初始化迁移：`UseRegistry=true` 且配置静态词非空、尚未完成迁移标记时，逐词 `$setOnInsert` upsert 到 Mongo（`createdBy="config-seed"`，保留已有运营状态）；全部成功后写 `forum_migrations` marker，失败抛错阻止启动并在下次重试。之后以 DB 为唯一运营真源，删除词不会被重启复活。
- 前端治理工作台新增「屏蔽词管理」Tab/路由/页面：列表、搜索/状态筛选、新增、编辑、启用/禁用、删除（带确认），遵循 `forum-tokens.css` 与既有 Element Plus 约定；API 客户端与 composable 分层。

## 非目标

- 多语言同义词、正则/模糊匹配、语义相似度、A/B 实验
- 历史 `.env`/已写入帖子的追溯清理或内容删除
- 自动封禁/惩罚、审核队列改造
- 为所有历史服务统一引入分布式缓存（只用单进程缓存 + TTL + 本实例即时失效）
- 重写 change-A/B/C/D 已交付的限流/行为信号/验证码逻辑

## 方案要点

1. `ForumBlockedWordRecord` 使用 BsonElement 小驼峰字段以匹配契约命名；`ForumMongoSetup` 建唯一索引 `uniq_blocked_word`，`Program` 启动调用 `SeedBlockedWordsFromConfigAsync`（迁移 marker + 逐词 setOnInsert）。
2. `ForumBlockedWordsOptions` 增 `UseRegistry=true`、`CacheTtlSeconds=30`，保留 `Enabled`/`Handling`/`Words`。`ForumBlockedWordFilter` 以不可变快照 + 锁刷新；`InvalidateCache()` 纳入 `IForumBlockedWordFilter`；保留单参数旧构造仅用于直接单测的静态兼容。
3. 管理端路由 `api/forum/admin/blocked-words`，`[Authorize] + [RequireForumGlobalModerator]`（admin 或 scope 覆盖全部配置板块的 moderator；仅部分板块版主 403）。词规范化为 trim + lower invariant；最大 64 字符；重复唯一键冲突返回 409 `BLOCKED_WORD_CONFLICT`。DTO 输出 camelCase 字段。
4. 前端 `clients.ts` 增分页/DTO 与 CRUD 函数，新增 `useAdminBlockedWords` composable 和 `AdminBlockedWordsView.vue`、路由 `moderation-blocked-words`、Hub Tab 入口及 `/admin/blocked-words` 旧路径重定向。

## 影响

- **后端 Model.Api**：新增 model/controller/service options/filter 缓存；Mongo 初始化迁移；现有调用方无需改接口签名，但注册表模式下词表来源变为 Mongo。
- **数据/性能**：每次无缓存命中一次 `find(isEnabled).project(word)` 查询，默认 30s 缓存；管理写入本实例同步失效，跨实例最多延迟 TTL；查询失败不阻断所有写入（stale snapshot 优先、首败回落静态配置），并写日志 warning。
- **前端**：治理工作台新增管理入口；无公开注册/普通用户可见变化。
- **兼容性/部署**：旧 `UseRegistry=false` 继续按静态配置；默认切到注册表并靠启动 seed 迁移现有静态词，不丢既有词表。首次部署后运营修改数据库立即生效，不再改 appsettings。
