# forum-blocked-words-registry Specification

## Purpose
定义论坛屏蔽词运营注册表的持久化、全局版主/管理员 CRUD、Mongo 启用词 TTL 热刷新过滤、静态词幂等迁移与治理台管理 UI，保持既有 local/reject 与 agent 豁免语义。
## Requirements
### Requirement: Blocked words registry persists operator-managed records

系统 SHALL 在 MongoDB `forum_blocked_words` 集合保存记录，字段至少包括 `word`（唯一索引、trim 后小写、规范化为 1–64 字符）、`createdBy`、`createdAtUtc`、`isEnabled`（默认 true）；可选记录 `updatedBy`/`updatedAtUtc`。`Forum:BlockedWords` SHALL 新增 `UseRegistry`（默认 `true`）与 `CacheTtlSeconds`（默认 `30`，最小按 1 秒）；`Enabled` 仍默认 `false` 作为总开关，`Handling` 仍仅 `local`/`reject`。`UseRegistry=false` 时 MUST 保持只读静态 `Words` 的既有行为。

#### Scenario: Duplicate normalized words conflict

- **WHEN** moderator 已创建词 `badword`，admin 再 `POST /api/forum/admin/blocked-words` 提交 `"  BADWORD  "`
- **THEN** 系统 SHALL 返回 409 与错误码 `BLOCKED_WORD_CONFLICT`，集合 MUST 仍只有一条规范化记录

#### Scenario: Disabled master switch ignores registry

- **WHEN** `Forum:BlockedWords:Enabled=false` 且 Mongo 注册表存在 `isEnabled=true` 的词 `badword`
- **THEN** 写入口 SHALL 全部 Pass，MUST NOT 因该动态词被拒绝或返回 local-only

#### Scenario: Legacy static mode remains available

- **WHEN** `UseRegistry=false`、`Enabled=true`、`Handling=reject`、静态 `Words=["legacy"]`
- **THEN** 现有静态词表行为 SHALL 保持不变，无需 Mongo 注册表记录

### Requirement: Moderator and admin CRUD is authorized and validated

系统 SHALL 暴露 `api/forum/admin/blocked-words`：`GET` 分页/搜索/按 `isEnabled` 筛选；`POST {word}` 创建；`PATCH {id}` 修改 `word` 与/或 `isEnabled`；`DELETE {id}` 删除。所有端点 SHALL 要求已认证且为 `admin`，或 `moderator` 的治理板块 scope 覆盖 `Forum:Boards` 全部已配置板块（`[RequireForumGlobalModerator]`）：匿名 401、member 403、仅部分板块的 moderator 403、全局 moderator/admin 200。`createdBy` SHALL 取 JWT `sub`。空/超长词 SHALL 400 `INVALID_BLOCKED_WORD`；未找到 SHALL 404 `BLOCKED_WORD_NOT_FOUND`；改词冲突 SHALL 409 `BLOCKED_WORD_CONFLICT`；PATCH 无任何字段 SHALL 400 `NO_FIELDS_TO_UPDATE`。成功创建、更新、删除 SHALL 立即失效本实例词表缓存。

#### Scenario: Member and board-scoped moderator cannot manage global registry but global moderator/admin can

- **WHEN** member JWT 或仅有 `forumBoardIds=["general"]`（配置含 general+tech）的 moderator JWT 请求 `GET/POST/PATCH/DELETE /api/forum/admin/blocked-words`，而 admin 或无范围/scope 覆盖全部配置板块的 moderator 执行创建、列表、修改、删除
- **THEN** 匿名/member/board-scoped moderator 请求 SHALL 分别为 401/403/403 且不改变集合
- **AND** admin/全局 moderator 的成功响应 SHALL 返回 `ApiResult.success=true`，记录/响应包含有效 `id/word/isEnabled/createdBy/createdAtUtc`，删除后列表不再包含该 id

#### Scenario: Invalid word or empty patch is rejected

- **WHEN** 提交空词、超过 64 字符的词，或 PATCH 请求体为空/只含 null 字段
- **THEN** 系统 SHALL 返回 400 及对应错误码，MUST NOT 插入/更新记录

### Requirement: Filter reads enabled registry words with hot refresh

在 `Enabled=true` 且 `UseRegistry=true` 时，`IForumBlockedWordFilter.Evaluate` SHALL 仅使用 Mongo 中 `isEnabled=true` 的词，大小写不敏感匹配标题或正文；`isEnabled=false` 的记录 MUST NOT 触发拦截。管理 API 写入成功后本实例缓存 SHALL 立即失效，下一次 Evaluate SHALL 见到新词表；直接写库（其它实例）的变化 SHALL 最迟在下一次 `CacheTtlSeconds` 过期后的 Evaluate 生效，无需重启。该过滤 SHALL 自动覆盖既有的发帖、回复、草稿发布（含原来 local-only 的 publish）、帖子/回复自编辑与图灵场生成内容路径。

#### Scenario: Enable, disable and delete apply without restart

- **WHEN** 管理员 POST 词 `ops-word` 成功后，用户发帖正文包含 `OPS-WORD`；随后管理员 PATCH `isEnabled=false`，用户再发含该词的不同正文；最后重新启用后 DELETE 该词
- **THEN** 首次写请求 SHALL 被拒（按 reject 400 `BLOCKED_CONTENT` 或 local 语义），停用后同一词 SHALL 放行，删除后 SHALL 继续放行

#### Scenario: Existing publish and self-edit write paths use registry

- **WHEN** 注册表启用词 `pub-word`，依次执行：草稿发布正文含该词、已有帖子 PUT 正文含该词、回复正文含该词
- **THEN** 上述写请求 SHALL 按当前 `Handling` 被拦截，不得落库/更新为新内容

#### Scenario: External Mongo change becomes visible after TTL without invalidation

- **WHEN** `CacheTtlSeconds=1`，先有请求缓存空/旧词表，随后直接向 Mongo 插入 `isEnabled=true` 的词 `ttl-word`（不经过管理 API），等待超过 1 秒后再发含 `ttl-word` 的请求
- **THEN** 过期后的 Evaluate SHALL 读到新词并拒绝该写请求，无需重启

### Requirement: Static configuration words are migrated idempotently at startup

当 `UseRegistry=true`、静态 `BlockedWords:Words` 非空且 `forum_migrations` 尚无 `_id="blocked_words_static_seed_v1"` 标记时，`Model.Api` 启动 SHALL 逐词规范化去重并以 `$setOnInsert` upsert 到 `forum_blocked_words`（`createdBy="config-seed"`、`isEnabled=true`），已有同词记录 MUST NOT 被覆盖；仅全部词成功处理后 SHALL 写入 marker。非并发重复键的迁移异常 MUST 向上抛出阻止应用以残缺词表启动并可在下次重试；并发同词/marker 的重复键视为另一实例完成。marker 已存在时启动 MUST NOT 再从静态配置插入/恢复词；运营删除后重启 MUST NOT 复活已删词。`UseRegistry=false` 时 MUST NOT 迁移/写入。迁移后运行时词表 SHALL 以 Mongo 为准。

#### Scenario: First startup migrates configured words once

- **WHEN** 无 marker 且配置 `Enabled=true, UseRegistry=true, Words=["LegacySeedWord"]`，启动应用，再以相同数据库/配置重启
- **THEN** 启动后集合 SHALL 存在唯一规范化词 `legacyseedword`，`createdBy="config-seed"`，marker `_id="blocked_words_static_seed_v1"` SHALL 存在，启用写请求含该词 SHALL 被拒
- **AND** 第二次启动后文档数量 MUST 保持 1，不重复插入；此后运营删除该词并再次重启，集合 MUST 保持为空，不复活

#### Scenario: Partial migration is healed without overwriting operator state

- **WHEN** marker 不存在，集合已有同词记录但 `isEnabled=false` 且由运营创建，配置还包含另一个缺失词，启动应用
- **THEN** 系统 SHALL 补齐缺失词（`createdBy="config-seed"`）并写入 marker
- **AND** 已有词的 `isEnabled=false` 与 `createdBy` MUST 保持不变

### Requirement: Governance workbench provides blocked-word management UI

前端 SHALL 在治理工作台提供「屏蔽词管理」Tab 与路由 `/admin/blocked-words`（requiresAuth+requiresModerate），页面通过 API 客户端/composable 展示注册表分页列表、搜索和状态筛选，并支持新增、编辑、启用/禁用与删除（确认后）。UI SHALL 使用 `forum-tokens.css` 变量/既有 Element Plus 组件，无硬编码颜色或任意间距；API 错误码 `BLOCKED_WORD_CONFLICT`/`INVALID_BLOCKED_WORD` 等 SHALL 显示可辨识错误反馈。无关用户 MUST NOT 看到可绕过鉴权的入口（前端守卫只是体验，后端鉴权仍为边界）。

#### Scenario: Moderator can find the management entry and call API functions

- **WHEN** 查看治理工作台路由/导航或调用前端 blocked-word 客户端函数
- **THEN** 路由 SHALL 存在且带 `requiresAuth` 与 `requiresModerate`，Tab SHALL 链接 `moderation-blocked-words`
- **AND** 列表/新增/更新/删除函数 SHALL 分别调用 `/forum/admin/blocked-words` 的 GET/POST/PATCH/DELETE 并携带预期参数

#### Scenario: Golden-path verification is recorded honestly

- **WHEN** 本变更实施阶段无法在可用浏览器环境执行人工黄金路径
- **THEN** PR/ledger MUST 明确写「未在浏览器人工验证」及原因，只可声称实际运行的客户端测试、类型检查与构建结果，不得把构建通过等同端到端通过
