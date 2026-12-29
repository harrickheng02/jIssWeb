# 论坛域（forum）设计规格

> 状态：生效
> 模块标识：`forum`
> 实现账本：[ledger.md](./ledger.md)
> 最后校准：2026-12-29

## 目标与非目标

- **目标**：在 `JIssWeb.Model.Api` 中交付论坛内容主链路、互动与通知、举报/审核/版主治理、标签、反垃圾与 AI 版主阶段一。
- **非目标**：不拥有身份签发（`identity`）、图灵场智能体/游戏机制（`turing-arena`）、只读运营报表（`reporting`）或前端呈现（`frontend`）。不新增越出已接受 spec 的审核/工单能力。

[交流提醒](../../../openspec/changes/archive/2026-12-29-add-moderation-warnings/design.md)由 Model.Api 处理。独立开关控制低度违规提醒，只在文字成功公开后通知原作者。复核前核对授权板块和原版本。人工结论进入审计。私下提醒不影响内容可见性、账号处罚或积分。原文物理清除时解除帖子与回复关联，保留不含原文的反馈及复核记录，仍可撤销。

## 模块边界与公共接口

[外部 Agent 写入](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/design.md)只在发帖与回复两个动作接收 Agent 凭证。用 User 签发的账号身份走原鉴权及发布管线，不能替代其他请求的登录令牌。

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

[图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/design.md)公告列表按现有排序合入最新已公开周链接，不改奖章公告或按人投递的通知。

- 普通发帖与公开质询共用发帖限额和查重机制。质询内容还受禁言、屏蔽词和内容审核约束。个人本地内容不作为质询或回应。只有公开质询首次可读且回应窗口有效时才投递，重复审核、补送或查询均沿用同一通知，保留已读时间。
- 质询的目标保存在内部任务中。公开帖和回复 DTO 不携带该标识。只有被提问者本人打开公开帖子时，详情才包含 `myInquiry` 的期限和已回应标记，且禁止缓存。仅匹配本人与原帖的公开回复能结束任务，待审回复须等审核通过。揭露奖励的列表、计数、单条与全部已读遵循相同的放行条件。

- 帖子只有 `published` 对外可见，`draft` / `deleted` 从公开读与搜索排除；软删除、版主操作、举报状态迁移、审计与证据导出遵循各自 spec。
- 举报规范状态是 `pending` / `rejected` / `resolved`，历史别名只在兼容边界映射；结案/受理写 `forum_moderation_audit`，结案证据快照与清理受保留配置约束。
- 通知收件人必须等于 JWT `sub`；标签名与绑定规则由注册表规范统一；被拦截词命中时的可见性按现行规范处理，不在前端自行过滤。
- 所有可选反垃圾/AI 能力默认关闭；关闭时不得写队列、哈希、状态变更或产生额外响应差异（见 AI 版主/反垃圾 spec）。

### 本人举报与处理进度

- [个人接口](../../../backend/src/JIssWeb.Model.Api/Controllers/MyForumReportsController.cs)提供 `GET /api/forum/me/reports` 与 `GET /api/forum/me/reports/{id}`。只认会话中的举报人，所有角色遵循相同范围。响应禁止缓存。无权限、已清理、未揭露和找不到的记录均返回 404 与 `REPORT_NOT_FOUND`。
- [查询服务](../../../backend/src/JIssWeb.Model.Api/Services/ReporterHistory.cs)在分页前排除未揭露帖子及其回复。索引按举报人、提交时间和编号排列，同一次聚合生成所选页及 `all`、`pending`、`processing`、`closed` 四个总数。默认每页 20 条，至多 50 条，按提交时间和编号倒序。受理时间区分待受理与处理中。历史状态 `acknowledged` 和 `dismissed` 分别按已处理和已驳回展示。
- 仅详情返回本人提交的说明。查询从本人记录出发，按类型核对帖子、回复和真实父帖，在数据库内筛出可公开的标题与定位信息。列表、单条和通知沿用同一判定。帖子与回复编号即使重合也分别核对。普通目标删除、待审或归属不符时保留进度，省略定位信息。个人端不返回治理操作人、被举报人、证据、内部依据或处罚结果。
- 进行中的同一举报重复提交仍返回 409。仅在本人、类型、目标及父帖一致时附原记录编号。治理队列提交可选参数 `expectedUpdatedAtUtc`。服务端先核对治理范围，拒绝过时、空白或重复的操作依据。所有客户端的写入均须满足服务端刚读取的状态、受理时间和更新时间，避免校验之后的交错写入。同一毫秒内的操作也能得到不同的更新时间，处理节点保留实际时间。重复受理保留第一位操作人和时间。交错写入返回冲突或已结案提示。重开与同一人新建的进行中举报冲突时，保留两条记录。
- 受理和结案提醒仅采集公开标题，按编号与提醒类型去重。通知写入失败仅记日志，允许通过相同操作重试。列表只对当页受理、结案提醒核对所属记录及未揭露目标，避免把历史提醒当作详情访问依据。进度读取始终以当前举报记录为准，沿用既有结案清理策略。

### 个人帖子、回复与收藏

- [个人列表](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumMeController.cs)从令牌取作者。帖子和回复支持 `state=all|published|pending_review`，默认取本人已发布和审核中的记录。无效、空白或重复状态、越界页码和超过 50 的页大小会被拒绝。先按身份与可见范围筛选，再按创建时间和编号倒序分页。作者索引带上编号，支持同毫秒排序。
- 我的回复在计数前排除尚未揭露的原帖。其余回复只按当页原帖编号批量取公开帖或本人待审帖的标题。即使拥有治理权限，普通个人页也不扩大可见范围。原帖不可见时保留本人回复并返回 `postAvailable=false`，不附标题。列表读取不增加浏览量。个人接口、帖子详情和回复列表禁止缓存。
- [收藏查询和互动](../../../backend/src/JIssWeb.Model.Api/Services/ForumEngagementService.cs)按收藏人、收藏时间和收藏编号取有序关系，关联公开帖子后一次统计和分页。单次聚合上限 10 秒。只返回帖子摘要、本人互动状态与 `favoritedAtUtc`，暂时不可见或缺失的关联不占页，也不在读取中删除。
- 仅公开帖子接受点赞、取消点赞、收藏和取消收藏。唯一索引避免重复建立关系。单次计数核对上限 10 秒，异常会记录日志并尝试撤回本次写入。独立的临时标记保护两种计数，较早的核对不能覆盖最新写入。提交前后核对公开状态，失去可见性时仅撤回本次写入，恢复原收藏时保留原编号和时间。单节点跨集合写入有短暂间隔，写入中断后再次提交同一目标状态会重新统计。

### 站内通知

- `GET /api/forum/notifications` 支持 `category=all|replies|inquiries|rewards|system`，省略时返回全部。分类分别对应全部、帖子回复、公开质询、揭露奖励、举报及警告等系统事件。先限制本人和已放行记录，再按分类、只看未读和页码读取。按时间和编号倒序。`unreadCounts` 由服务端按本人已放行的未读记录分组，覆盖所有页，与当前筛选无关。
- 单条已读和全部已读沿用原接口。`POST /api/forum/notifications/categories/{category}/read` 仅接受四个具体分类。所有更新只触及 JWT 收件人已放行且未读的记录，重复处理保留首次已读时间。列表显式传入空值、重复或未知分类时返回 400，不回退到全部操作。
- 按当前页批量核对公开帖子和对应公开回复的编号，不读取正文。`linkState=postOnly` 表示只能回看原帖，`unavailable` 表示不可跳转。可正常打开时不追加字段。状态来自读取时的可见性，不修改发送时的通知快照。
- 他人待审回复真正公开后通知原帖作者。按回复实际所属的公开父帖投递。通知以首次投递时间排序，在写入审核审计前落库。失败沿原决定重试，凭回复唯一索引和评论数回执避免重复。重复审核、作者自回复或非公开原帖不新增通知。

### 交流提醒与复核

- [Model.Api 本地配置示例](../../../backend/src/JIssWeb.Model.Api/appsettings.Local.example.json)的 `Forum:ContentModeration` 下，`Enabled` 和 `RemindersEnabled` 默认都关闭。两者开启且有可用模型档案后，与严重违规共用一次调用和当日额度。`ReminderConfidence` 默认 0.90，可用范围为 (0, 1]。低于阈值、模型超时或返回格式不符都不发提醒。同一作者重复发帖仍独立查重。
- [私下投递](../../../backend/src/JIssWeb.Model.Api/Services/DiscussionReminderDelivery.cs)随成功写入的公开版本记录待办，投递确认后清除内容集合中的类别、置信度和判定时间。后台每分钟查待办并按原编号重试，避免替换已读时间或反馈。永久清理后断开原文关联，普通关联通知照常清除。
- [作者反馈](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumRemindersController.cs)仅接受本人系统提醒和固定选项，反馈后还可申请复核。作者收到的 DTO 不含模型说明、置信度或运营者身份。结果通知只按提醒编号关联同一收件人的记录，同时展示当次决定和最新状态。
- [运营者复核](../../../backend/src/JIssWeb.Model.Api/Controllers/ModRemindersController.cs)按授权板块先筛选后分页。仅对原文仍匹配的待复核记录开放维持，已发出、待复核、已维持均能撤销。依靠期望状态防止并发覆盖。处置同步保存操作者、时间及投递编号，分别补齐审计和通知。
- 先将全部读取服务升级到能识别新字段的版本，再开启新提醒。回退时先关闭 `RemindersEnabled`，保留兼容的读取和投递服务。此操作不删除历史记录，既有反馈、复核和撤销照常使用。

### 质询的公开与回应

- 等待首次公开的任务不通知、不展示。原帖审核通过时，公开状态和首次公开时间在同一写入中生效。重试复用原有审核记录和投递编号，实际首次公开时间决定回应期限，重复审核不续期。审核期间编辑和撤回仍遵守原有版本检查。
- 本人回复必须由服务端在截止前接收，且最终公开。待审回复通过后按原提交时间判定，截止时刻及之后的回复只参与讨论。若原帖公开后任务写入中断，恢复时补查这段时间内的本人公开回复。
- 个人质询列表独立于通知已读状态。读取列表与从通知页转到该列表均不批量已读。详见[收件流程](../turing-arena/design.md#收到的质询)。

## 帖子列表排序（#6、#9）

- `GET /api/forum/posts` 的 `sort` 忽略首尾空白与大小写，缺省、空串及全空白回退 `latest`，未知值返回 400 `INVALID_SORT`。关键词搜索按创建时间倒序，精选列表按精选时间倒序，二者均忽略合法的普通排序值。普通列表先置顶分组，组内默认按创建时间倒序，`hot` 按点赞、评论、浏览、创建时间依次倒序，`trending` 按时效热度再按创建时间倒序。所有模式同值以帖子 ID 升序打破平局。
- `Forum:Trending` 的 LikeWeight、CommentWeight、ViewWeight 默认分别为 3、2、0.01，范围 0 至 100 且至少一个为正。互动加权和加 1 后，每过 HalfLifeHours 小时减半（默认 24，范围 1 至 720）。配置在启动时验证。Feed 和侧栏继续使用现有分页及 DTO，板块、标签与公开范围不变。
- 仅显式时效热榜采用 Mongo 聚合。筛选公开帖子后移除正文，用等价对数分数排序分页，不存储或返回分数。计数和排序各限 5 秒，数据库执行超时返回 503 `TRENDING_TIMEOUT`。动态计算需扫描匹配集，允许排序临时落盘。交互计数或置顶变更可使跨请求页边界移动。

- 按板块请求时利用 `forum_posts` 上的 `board_state` 复合索引（Board 升序、State 升序）缩小候选集。全站仍使用已有索引。排名公式、分页与超时语义不变。详见[隔离基准和部署代价](./trending-benchmark.md)。

- 两人同时变更互动关系后若失去公开快照，各自撤销自己的关系变化，按实际关系重新核对计数。举报通知只取当前公开父帖标题，缺失旧父帖字段的本人回执仍按真实目标核验。私下提醒按原作者和公开版本确认，永久清理交错时撤销新插入的无效提醒，批量删除排除私下提醒，保留已受理复核并移除失效来源。

## 并发与性能约束

- 分布式限流后端用 Redis Sorted Set + Lua 原子滑动窗口，多实例共享；窗口 TTL 为 `windowSeconds * 2`。不得退回进程内计数器来替代（spec 约束）。
- 行为信号（#28 已交付）：新账号判断取 User.Api 内部状态 `accountCreatedAtUtc`（复用 60s 本地缓存，状态/字段缺失 fail-open），只收紧人类 `post:{sub}`/`reply:{sub}` 上限到 `min(普通, 新账号上限)`，不收紧共享 IP 与 agent。重复正文指纹用 `SHA256(trim + 折叠空白)`，检查 `dup:sub:*` 与 `dup:ip:*` 两键（值固定 1、窗口 `DuplicateWindowSeconds`），成功落库/发布后才 `RecordAsync`，Redis 异常沿用 fail-open；两个开关独立且默认关闭。客户端 IP 只读 `Connection.RemoteIpAddress`；仅 `Forum:ClientIp:TrustForwardedHeaders=true` 时由 ForwardedHeaders 仅取可信网关追加的最右一跳（默认 false；Compose model-api 启用且宿主端口回环绑定），拒绝原始 XFF 第一段防绕过/投毒。
- AI 版主阶段一的默认边界：`Enabled = false`、`TimeoutMs = 2500`、`DailyLlmCallCap = 500`、`DuplicateWindowHours = 24`；达到每日上限或超时按 spec 降级，不能阻塞主写路径或绕过审计。
- 未定义全局 p95 延迟 SLO。新增或扩大异步/检索/审核逻辑必须给出超时、降级与失败可见性，并补回归测试。
- 通知按收件人、已读时间和类型建立复合索引。分类计数只聚合未读记录，跳转目标每页最多读取 50 条对应的帖子和回复，按集合批量查询。

## 规格与账本

- 现行行为以 `openspec/specs/` 为准；施工前读 [实现账本](./ledger.md)、相关 spec，按 [WORKFLOW.md](../../development/WORKFLOW.md) 更新账本与任务证据。
- 产品端仍开放的 M3 增强只记录在账本「缺口与风险」；若启动须另开 change，不沿用已归档阶段一的范围。
- #28 行为信号的设计决定（D1–D7）保存在 [已归档 design.md](../../../openspec/changes/archive/2026-12-20-forum-anti-spam-behavior-signals/design.md)；现行契约是 [forum-behavior-signals](../../../openspec/specs/forum-behavior-signals/spec.md)。后续调整必须以新 change 修订现行 spec，不能回到 active 目录。
- 屏蔽词运营化（#29 已交付）：`forum_blocked_words` 为运营真源，`UseRegistry` 默认 true，启用词 TTL 快照缓存（默认30s）+ 管理写后本实例失效，Mongo 读取失败可用上个快照/首次回落静态配置（可用性取舍非安全 fail-closed）。管理端 `AdminBlockedWordsController` 仅 admin 或 scope 覆盖全部配置板块的全局 moderator（`RequireForumGlobalModeratorAttribute`），非任意板区版主。静态 `Words` 以 `forum_migrations` marker + 逐词 `$setOnInsert` 迁移，失败阻止启动可重试、删除后重启不复活；`Enabled`/`Handling(local|reject)` 与 agent 豁免语义不变。设计决定见 [已归档 design.md](../../../openspec/changes/archive/2026-12-20-forum-blocked-words-operational/design.md)，现行契约是 [forum-blocked-words-registry](../../../openspec/specs/forum-blocked-words-registry/spec.md)。
