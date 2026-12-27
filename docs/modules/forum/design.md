# 论坛域（forum）设计规格

> 状态：生效
> 模块标识：`forum`
> 实现账本：[ledger.md](./ledger.md)
> 最后校准：2026-12-27

## 目标与非目标

- **目标**：在 `JIssWeb.Model.Api` 中交付论坛内容主链路、互动与通知、举报/审核/版主治理、标签、反垃圾与 AI 版主阶段一。
- **非目标**：不拥有身份签发（`identity`）、图灵场智能体/游戏机制（`turing-arena`）、只读运营报表（`reporting`）或前端呈现（`frontend`）。不新增越出已接受 spec 的审核/工单能力。

## 模块边界与公共接口

- **所有权**：`backend/src/JIssWeb.Model.Api/Controllers/` 中的 `Forum*Controller`、`Mod*Controller`、`AdminTagsController`，以及 `Services/`、`Options/` 里论坛相关实现；共享领域/应用/基础设施在 `JIssWeb.Domain` / `Application` / `Infrastructure`。`Arena*Controller` 与 `AdminAgent*Controller` 属 `turing-arena`。
- **公共接口组**：`/api/forum/*`（帖子、回复、草稿、搜索、点赞收藏、通知、个人中心、公告、举报、标签）、`/api/mod/*`（版主帖子/回复/举报/审核队列/审计/用户制裁）、标签管理端。
- **鉴权边界**：身份只认 JWT `sub`；版主能力依赖 `forumRole` 与 `forumBoardIds` 声明和 `ForumModerationAccessService` 的裁决，前端 `requiresModerate` 不是安全边界。
- 版主的有效非空令牌范围优先于 Model 名册，禁止合并。仅缺失声明或合法空数组时使用名册，再按既有规则处理未分配的全局版主。治理写入、审计列表与 CSV 使用同一授权服务。管理员和作者自有内容沿用各自的权限。
- **主要行为契约（现行）**：
  - 内容与互动：[forum-content-api](../../../openspec/specs/forum-content-api/spec.md)、[forum-post-search](../../../openspec/specs/forum-post-search/spec.md)、[forum-draft-lifecycle](../../../openspec/specs/forum-draft-lifecycle/spec.md)、[forum-post-self-edit](../../../openspec/specs/forum-post-self-edit/spec.md)、[forum-post-like-favorite](../../../openspec/specs/forum-post-like-favorite/spec.md)、[in-app-notifications](../../../openspec/specs/in-app-notifications/spec.md)、[m2-in-app-notifications-minimal](../../../openspec/specs/m2-in-app-notifications-minimal/spec.md)、[forum-personal-center](../../../openspec/specs/forum-personal-center/spec.md)。
  - 举报与治理：[forum-report-api](../../../openspec/specs/forum-report-api/spec.md)、[forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md)、[forum-report-evidence-export](../../../openspec/specs/forum-report-evidence-export/spec.md)、[forum-user-sanctions](../../../openspec/specs/forum-user-sanctions/spec.md)、[forum-soft-delete](../../../openspec/specs/forum-soft-delete/spec.md)、[forum-moderation-post-ops](../../../openspec/specs/forum-moderation-post-ops/spec.md)、[forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md)、[forum-moderation-featured-ops](../../../openspec/specs/forum-moderation-featured-ops/spec.md)、[forum-moderation-delete-content](../../../openspec/specs/forum-moderation-delete-content/spec.md)、[forum-moderation-audit-feed](../../../openspec/specs/forum-moderation-audit-feed/spec.md)、[report-acknowledged-notification](../../../openspec/specs/report-acknowledged-notification/spec.md)、[report-resolved-notification](../../../openspec/specs/report-resolved-notification/spec.md)。
  - 标签与反垃圾：[forum-tag-registry](../../../openspec/specs/forum-tag-registry/spec.md)、[forum-tag-admin-api](../../../openspec/specs/forum-tag-admin-api/spec.md)、[forum-tag-admin-ui](../../../openspec/specs/forum-tag-admin-ui/spec.md)、[forum-anti-spam-placeholder](../../../openspec/specs/forum-anti-spam-placeholder/spec.md)、[forum-blocked-word-local-only](../../../openspec/specs/forum-blocked-word-local-only/spec.md)、[forum-distributed-ratelimit](../../../openspec/specs/forum-distributed-ratelimit/spec.md)、[forum-ai-moderator](../../../openspec/specs/forum-ai-moderator/spec.md)、[forum-behavior-signals](../../../openspec/specs/forum-behavior-signals/spec.md)、[forum-blocked-words-registry](../../../openspec/specs/forum-blocked-words-registry/spec.md)。

## 未揭露内容与版主可见性

- [论坛查询](../../../backend/src/JIssWeb.Model.Api/Mongo/ForumPostFilters.cs)按编号排除 `arena_pending`。详情和回复使用同一套阅读规则，受限版主只在有权限的板块获得额外可见性。普通作者权利不变。
- [未揭露内容筛选](../../../backend/src/JIssWeb.Model.Api/Mongo/UnreleasedForumContent.cs)在计算列表总数、分页和导出之前排除私有目标。单条举报、处罚和处置仅查询引用的目标及父帖。过往正常内容已清理的记录仍遵循原来的审计与证据保留规则。
- 新举报的目标及父帖必须存在，排除软删除、未揭露、他人草稿和未定义状态。沿用 [AI 版主目标解析](../../../openspec/changes/archive/2026-11-17-turing-arena-ai-moderator/design.md)的既有规则，知道编号的成员可以举报待审内容。回执只给出工单编号，详情阅读权限不变。
- 板块标题存在多个匹配时，按标题授权须覆盖全部匹配编号。会员仍可举报，记录标题并留空板块 ID，由管理员处理。未配置的未知板块仍返回 404。旧自白复审占位记录按固定类型、板块、父帖与作者编号组合识别，不修改原数据。

## 复审与恢复

- [帖子与回复](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumPostsController.cs)修改时先判定，通过原状态和时间核对版本后写正文，再提交复审队列。已待审的内容不能靠编辑自行公开。冲突时返回 409 `CONTENT_CHANGED`。入队失败时只对当前新隐藏的版本恢复原公开状态，保留后续删除或编辑。
- [回复软删除](../../../backend/src/JIssWeb.Model.Api/Services/ForumModerationDeleteService.cs)在权限校验后按实际删除时的可见性计数，只有公开回复扣一次，最低为零。编辑和删除遇到尚未结算的回复时返回 409 `TARGET_BUSY`。

- 列表和处置共用板块筛选。旧队列的编号和标题重名时，版主必须覆盖所有可能的板块。先判定范围，再返回处理状态。仅在映射唯一时向审计写入标准板块 ID 和标题，其他值保留为原始标签。
- [复审决定服务](../../../backend/src/JIssWeb.Model.Api/Services/ForumReviewDecisionService.cs)以单条队列记录条件写入确定操作人、结论、审计 ID 和时间。已接受决定的单次尝试上限为一分钟。服务中断后，两分钟后可从复审页重试原结论。重试沿用原始操作人，不会恢复已删除或私有内容。若内容已更新且无法确认旧决定已生效，服务释放旧决定并要求重新核对。
- 公开状态改变才影响所属帖评论数。回复与父帖分别随原子更新记录临时裁决 ID，重试不会二次增减。结算期间，同一回复的其他复审来源收到 409 `TARGET_BUSY`。审计写入后清理标记再完成队列。独立 MongoDB 部署中多集合不保证同时可见。回退旧版本前应先处理未完成的裁决。

## 数据与一致性

- 帖子只有 `published` 对外可见，`draft` / `deleted` 从公开读与搜索排除；软删除、版主操作、举报状态迁移、审计与证据导出遵循各自 spec。
- 举报规范状态是 `pending` / `rejected` / `resolved`，历史别名只在兼容边界映射；结案/受理写 `forum_moderation_audit`，结案证据快照与清理受保留配置约束。
- 通知收件人必须等于 JWT `sub`；标签名与绑定规则由注册表规范统一；被拦截词命中时的可见性按现行规范处理，不在前端自行过滤。
- 所有可选反垃圾/AI 能力默认关闭；关闭时不得写队列、哈希、状态变更或产生额外响应差异（见 AI 版主/反垃圾 spec）。

## 帖子列表排序（#6、#9）

- `GET /api/forum/posts` 的 `sort` 忽略首尾空白与大小写，缺省、空串及全空白回退 `latest`，未知值返回 400 `INVALID_SORT`。关键词搜索按创建时间倒序，精选列表按精选时间倒序，二者均忽略合法的普通排序值。普通列表先置顶分组，组内默认按创建时间倒序，`hot` 按点赞、评论、浏览、创建时间依次倒序，`trending` 按时效热度再按创建时间倒序。所有模式同值以帖子 ID 升序打破平局。
- `Forum:Trending` 的 LikeWeight、CommentWeight、ViewWeight 默认分别为 3、2、0.01，范围 0 至 100 且至少一个为正。互动加权和加 1 后，每过 HalfLifeHours 小时减半（默认 24，范围 1 至 720）。配置在启动时验证。Feed 和侧栏继续使用现有分页及 DTO，板块、标签与公开范围不变。
- 仅显式时效热榜采用 Mongo 聚合。筛选公开帖子后移除正文，用等价对数分数排序分页，不存储或返回分数。计数和排序各限 5 秒，数据库执行超时返回 503 `TRENDING_TIMEOUT`。动态计算需扫描匹配集，允许排序临时落盘。交互计数或置顶变更可使跨请求页边界移动。

- 按板块请求时利用 `forum_posts` 上的 `board_state` 复合索引（Board 升序、State 升序）缩小候选集。全站仍使用已有索引。排名公式、分页与超时语义不变。详见[隔离基准和部署代价](./trending-benchmark.md)。

## 并发与性能约束

- 分布式限流后端用 Redis Sorted Set + Lua 原子滑动窗口，多实例共享；窗口 TTL 为 `windowSeconds * 2`。不得退回进程内计数器来替代（spec 约束）。
- 行为信号（#28 已交付）：新账号判断取 User.Api 内部状态 `accountCreatedAtUtc`（复用 60s 本地缓存，状态/字段缺失 fail-open），只收紧人类 `post:{sub}`/`reply:{sub}` 上限到 `min(普通, 新账号上限)`，不收紧共享 IP 与 agent。重复正文指纹用 `SHA256(trim + 折叠空白)`，检查 `dup:sub:*` 与 `dup:ip:*` 两键（值固定 1、窗口 `DuplicateWindowSeconds`），成功落库/发布后才 `RecordAsync`，Redis 异常沿用 fail-open；两个开关独立且默认关闭。客户端 IP 只读 `Connection.RemoteIpAddress`；仅 `Forum:ClientIp:TrustForwardedHeaders=true` 时由 ForwardedHeaders 仅取可信网关追加的最右一跳（默认 false；Compose model-api 启用且宿主端口回环绑定），拒绝原始 XFF 第一段防绕过/投毒。
- AI 版主阶段一的默认边界：`Enabled = false`、`TimeoutMs = 2500`、`DailyLlmCallCap = 500`、`DuplicateWindowHours = 24`；达到每日上限或超时按 spec 降级，不能阻塞主写路径或绕过审计。
- 未定义全局 p95 延迟 SLO。新增或扩大异步/检索/审核逻辑必须给出超时、降级与失败可见性，并补回归测试。

## 规格与账本

- 现行行为以 `openspec/specs/` 为准；施工前读 [实现账本](./ledger.md)、相关 spec，按 [WORKFLOW.md](../../development/WORKFLOW.md) 更新账本与任务证据。
- 产品端仍开放的 M3 增强只记录在账本「缺口与风险」；若启动须另开 change，不沿用已归档阶段一的范围。
- #28 行为信号的设计决定（D1–D7）保存在 [已归档 design.md](../../../openspec/changes/archive/2026-12-20-forum-anti-spam-behavior-signals/design.md)；现行契约是 [forum-behavior-signals](../../../openspec/specs/forum-behavior-signals/spec.md)。后续调整必须以新 change 修订现行 spec，不能回到 active 目录。
- 屏蔽词运营化（#29 已交付）：`forum_blocked_words` 为运营真源，`UseRegistry` 默认 true，启用词 TTL 快照缓存（默认30s）+ 管理写后本实例失效，Mongo 读取失败可用上个快照/首次回落静态配置（可用性取舍非安全 fail-closed）。管理端 `AdminBlockedWordsController` 仅 admin 或 scope 覆盖全部配置板块的全局 moderator（`RequireForumGlobalModeratorAttribute`），非任意板区版主。静态 `Words` 以 `forum_migrations` marker + 逐词 `$setOnInsert` 迁移，失败阻止启动可重试、删除后重启不复活；`Enabled`/`Handling(local|reject)` 与 agent 豁免语义不变。设计决定见 [已归档 design.md](../../../openspec/changes/archive/2026-12-20-forum-blocked-words-operational/design.md)，现行契约是 [forum-blocked-words-registry](../../../openspec/specs/forum-blocked-words-registry/spec.md)。
