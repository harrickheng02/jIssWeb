# forum 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；本轮已合并 PR #56 `588a725`、流程重构 PR #57 `dab00d8`；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：论坛主链路、治理与反垃圾基线已在主线；AI 版主阶段一（V0.3）与 #24 的全部 change-A/B/C/D/E（含 #28 行为信号降速、#29 屏蔽词运营化）均已合并归档。
- **已交付基线**：内容/互动、举报与治理、标签、CAPTCHA 接入、分布式限流与 AI 版主阶段一在现行规范中。
- **V1.0** 质询计时、个人内容与通知中心、举报进度、私下提醒及复核已归档。治理事项 #18 继续开放。
- **进行中** 无。
- **主要缺口**：CI 自 PR #67 起跑五个后端测试项目，十万帖基准需显式启用。#18 继续按子变更推进。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录、合并历史与 CI 配置，不是本轮重新执行测试。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 论坛内容主链路：帖子/回复、首页、搜索、草稿、自编辑、点赞收藏、个人中心 | [forum-content-api](../../../openspec/specs/forum-content-api/spec.md)、[forum-post-search](../../../openspec/specs/forum-post-search/spec.md)、[forum-draft-lifecycle](../../../openspec/specs/forum-draft-lifecycle/spec.md)、[forum-post-self-edit](../../../openspec/specs/forum-post-self-edit/spec.md)、[forum-post-like-favorite](../../../openspec/specs/forum-post-like-favorite/spec.md)、[forum-personal-center](../../../openspec/specs/forum-personal-center/spec.md) | [ForumPostsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumPostsController.cs)、[ForumDraftsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumDraftsController.cs)、[ForumMeController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumMeController.cs) | 归档 `2026-04-10-add-forum-homepage-skeleton`、`2026-04-11-forum-mvp-api-feed`、`2026-04-12-forum-post-search`、`2026-04-18-post-like-favorite-foundation`、`2026-05-31-forum-post-edit-draft-minimal` 等；现行 spec 已同步 |
| 站内通知与举报/结案通知 | [in-app-notifications](../../../openspec/specs/in-app-notifications/spec.md)、[m2-in-app-notifications-minimal](../../../openspec/specs/m2-in-app-notifications-minimal/spec.md)、[report-acknowledged-notification](../../../openspec/specs/report-acknowledged-notification/spec.md)、[report-resolved-notification](../../../openspec/specs/report-resolved-notification/spec.md) | [ForumNotificationsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumNotificationsController.cs) | 归档 `2026-04-12-m2-in-app-notifications`、`2026-04-19-m2-in-app-notifications-minimal`、`2026-05-15-m3-report-resolved-notification`、`2026-05-31-forum-report-acknowledged-notification` |
| 举报、证据导出、版主帖子/回复/举报操作、制裁、审计、软删除 | [forum-report-api](../../../openspec/specs/forum-report-api/spec.md)、[forum-report-evidence-export](../../../openspec/specs/forum-report-evidence-export/spec.md)、[forum-user-sanctions](../../../openspec/specs/forum-user-sanctions/spec.md)、[forum-moderation-post-ops](../../../openspec/specs/forum-moderation-post-ops/spec.md)、[forum-moderation-delete-content](../../../openspec/specs/forum-moderation-delete-content/spec.md)、[forum-moderation-audit-feed](../../../openspec/specs/forum-moderation-audit-feed/spec.md)、[forum-soft-delete](../../../openspec/specs/forum-soft-delete/spec.md) | [ModReportsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModReportsController.cs)、[ModPostsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModPostsController.cs)、[ModUserSanctionsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModUserSanctionsController.cs)、[ModAuditController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModAuditController.cs) | 归档 `2026-05-07-forum-report-governance-full`、`2026-06-01-forum-report-evidence-export-operational`、`2026-05-31-forum-user-sanctions-minimal`、`2026-05-15-m3-forum-post-featured-operation`、`2026-06-02-forum-moderation-audit-global-feed` 等 |
| 标签注册表与管理端、精选、置顶、审核审计等 | [forum-tag-registry](../../../openspec/specs/forum-tag-registry/spec.md)、[forum-tag-admin-api](../../../openspec/specs/forum-tag-admin-api/spec.md)、[forum-tag-admin-ui](../../../openspec/specs/forum-tag-admin-ui/spec.md)、[forum-post-featured-feed](../../../openspec/specs/forum-post-featured-feed/spec.md)、[forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md) | [ForumTagsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumTagsController.cs)、[AdminTagsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminTagsController.cs) | 归档 `2026-05-25-forum-tag-registry` 及 2026-04/05 相关治理归档；现行 spec 已同步 |
| 反垃圾基础：屏蔽词本地模式、分布式滑动窗口限流、AI 版主阶段一 | [forum-anti-spam-placeholder](../../../openspec/specs/forum-anti-spam-placeholder/spec.md)、[forum-blocked-word-local-only](../../../openspec/specs/forum-blocked-word-local-only/spec.md)、[forum-distributed-ratelimit](../../../openspec/specs/forum-distributed-ratelimit/spec.md)、[forum-ai-moderator](../../../openspec/specs/forum-ai-moderator/spec.md) | `backend/src/JIssWeb.Model.Api/Services/` 限流/审核服务、[ModReviewQueueController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ModReviewQueueController.cs) | 归档 `2026-06-14-forum-anti-spam-write-path`、`2026-06-21-forum-anti-spam-distributed-ratelimit`、`2026-11-17-turing-arena-ai-moderator`；AI 版主阶段一随 PR #53 合并，Issue #55 closed；`ci.yml` Backend 自包含门禁包含 `ContentModeration` 等筛选 |
| **行为信号降速（V0.3 后 M3，#24 change-D / Issue #28）**：新人类账号更严 per-sub 发帖/回复配额、同 sub/IP 重复正文拒绝、两独立开关默认关闭、agent 豁免、可信代理来源 IP | [forum-behavior-signals](../../../openspec/specs/forum-behavior-signals/spec.md) | [ForumBehaviorSignalService.cs](../../../backend/src/JIssWeb.Model.Api/Services/ForumBehaviorSignalService.cs)、[ForumBehaviorSignalsOptions.cs](../../../backend/src/JIssWeb.Model.Api/Options/ForumBehaviorSignalsOptions.cs)、[ForumPostRateLimitService.cs](../../../backend/src/JIssWeb.Model.Api/Services/ForumPostRateLimitService.cs)、[ForumRateLimitHttpHelpers.cs](../../../backend/src/JIssWeb.Model.Api/Middleware/ForumRateLimitHttpHelpers.cs)、[ForumPostsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumPostsController.cs)、[ForumDraftsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/ForumDraftsController.cs)、[UserSanctionService.cs](../../../backend/src/JIssWeb.User.Api/Services/UserSanctionService.cs)、[clients.ts](../../../frontend/src/api/clients.ts) | PR [#58](https://github.com/harrickheng02/jIssWeb/pull/58) 合并 `fc21252`（实现 `575f97a`、文档 `5dd7518`）；CI run `50618796795` 的 Backend、Frontend、**Workflow docs (ledger + links)** 全绿（2026-12-20）；归档 [2026-12-20-forum-anti-spam-behavior-signals](../../../openspec/changes/archive/2026-12-20-forum-anti-spam-behavior-signals/tasks.md)，现行 spec 已同步；本地 `ForumBehaviorSignalTests` **17/17**、自包含反垃圾/限流相关 **53/53**、CI 等效 Model **266/266**、User.Api **48/48**、Report.Api **42/42**、前端 **82/82** + `vue-tsc` + build、解决方案构建 0 警告 0 错误、Compose 配置校验通过；Issue #28 已 closed，父 #24 仍 open（待 #29） |

| **屏蔽词运营化（#24 change-E / Issue #29）**：Mongo `forum_blocked_words` 注册表、admin/全局 moderator CRUD、启用词 TTL 快照热刷新、启动静态词迁移、治理台管理页 | [forum-blocked-words-registry](../../../openspec/specs/forum-blocked-words-registry/spec.md) | [AdminBlockedWordsController.cs](../../../backend/src/JIssWeb.Model.Api/Controllers/AdminBlockedWordsController.cs)、[RequireForumGlobalModeratorAttribute.cs](../../../backend/src/JIssWeb.Model.Api/Authorization/RequireForumGlobalModeratorAttribute.cs)、[ForumBlockedWordFilter.cs](../../../backend/src/JIssWeb.Model.Api/Services/ForumBlockedWordFilter.cs)、[ForumMongoSetup.cs](../../../backend/src/JIssWeb.Model.Api/Mongo/ForumMongoSetup.cs)、[ForumBlockedWordRecord.cs](../../../backend/src/JIssWeb.Model.Api/Models/ForumBlockedWordRecord.cs)、[AdminBlockedWordsView.vue](../../../frontend/src/views/AdminBlockedWordsView.vue)、[useAdminBlockedWords.ts](../../../frontend/src/composables/useAdminBlockedWords.ts)、[clients.ts](../../../frontend/src/api/clients.ts) | PR [#59](https://github.com/harrickheng02/jIssWeb/pull/59) 合并 `4316cd5`（实现 `955309e`、文档 `3de26cb`）；CI run `50620627078` 的 Backend、Frontend、Workflow docs 全绿（2026-12-20）；归档 [2026-12-20-forum-blocked-words-operational](../../../openspec/changes/archive/2026-12-20-forum-blocked-words-operational/tasks.md)，现行 spec 已同步。本地 `ForumBlockedWordsAdminTests` **10/10**、相关屏蔽词/限流 **63/63**、CI 等效 Model **276/276**、User.Api **48/48**、Report.Api **42/42**、前端 **20 files / 88 tests** + `vue-tsc` + build、解决方案构建 0 警告 0 错误；`docker compose config` exit0；Issue #29 与父 #24 均 closed，pm-plan 与里程碑已同步。安全复核后权限为 admin 或 scope 覆盖全部板块的全局 moderator；迁移 marker 防删除复活 |
| 普通排序回退与趋势热榜 | [forum-content-api](../../../openspec/specs/forum-content-api/spec.md) | [ForumTrendingQuery.cs](../../../backend/src/JIssWeb.Model.Api/Mongo/ForumTrendingQuery.cs) | [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，[归档](../../../openspec/changes/archive/2026-12-27-add-forum-trending-ranking/tasks.md)，关联测试 55/55，隔离 HTTP 22/22。 |
| 论坛写入测试隔离 | [forum-content-api](../../../openspec/specs/forum-content-api/spec.md) | `TestUserSanctionClient` | [PR #64](https://github.com/harrickheng02/jIssWeb/pull/64) 合并 `38a8fe7`，CI 3/3，Model 542/542，见更新记录 |
| 板块热榜查询索引 | [forum-content-api](../../../openspec/specs/forum-content-api/spec.md) | `ForumMongoSetup` | [PR #65](https://github.com/harrickheng02/jIssWeb/pull/65) 合并 `b97cf5f`，CI 3/3，[基准与超时回归](./trending-benchmark.md) |
| 复审权限、并发裁决和中断恢复 | [forum-ai-moderator](../../../openspec/specs/forum-ai-moderator/spec.md) | `ForumReviewDecisionService` | [PR #77](https://github.com/harrickheng02/jIssWeb/pull/77) 合并 `573e9a7`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-serialize-review-decisions/tasks.md) |
| 按版本编辑、复审入队与公开回复计数 | [forum-ai-moderator](../../../openspec/specs/forum-ai-moderator/spec.md)、[forum-soft-delete](../../../openspec/specs/forum-soft-delete/spec.md) | `ContentModerationGate`、`ForumModerationDeleteService` | [PR #78](https://github.com/harrickheng02/jIssWeb/pull/78) 合并 `e42decd`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-guard-edits-and-reply-counts/tasks.md) |
| 私有内容隔离、举报范围与证据 | [forum-report-api](../../../openspec/specs/forum-report-api/spec.md)、[forum-ai-moderator](../../../openspec/specs/forum-ai-moderator/spec.md) | `ForumReportsController`、`ModReportsController` | [PR #79](https://github.com/harrickheng02/jIssWeb/pull/79) 合并 `a5fffab`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-keep-unreleased-content-private/tasks.md) |

### V1.0 冻结范围

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本模块入口包括 `ForumEngagementService`、`ForumNotificationWriter`、`ForumReportsController` 和 `DiscussionReminderDelivery`。Model 共 1,121 项通过。个人列表、提醒、通知等关联套件 104 项通过。完整命令和升级验证见[交付清单](../../development/V1-RELEASE.md)。以下各条保留阶段性测试记录。

- [publish-arena-weekly-recaps](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) · [规范](../../../openspec/specs/arena-recap-announcement/spec.md) 首页公告按现有排序合入最新已公布周，补发与重复读取不产生额外公告。WeeklyRecapAnnouncementTests 及奖章回归共 24 项通过，浏览器实测自白下架和返回周报。
- [open-agent-and-research-access](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) · [规范](../../../openspec/specs/external-agent-access/spec.md) 只在两个创建动作接受外部 Agent 凭证，复用既有发布限制。未发布父帖拒绝新回复。Model 全量通过，隔离栈核对发帖、回复、点赞拒绝及指认零写入。
- [add-moderation-warnings](../../../openspec/changes/archive/2026-12-29-add-moderation-warnings/tasks.md) · [规范](../../../openspec/specs/forum-discussion-reminders/spec.md) AI 版主阶段二的分类、私下提醒、反馈、分板块复核和撤销已完成本地验证。专项 56 项、后端 1,280 项及三套隔离浏览器流程通过。开关默认关闭。
- [track-my-forum-reports](../../../openspec/changes/archive/2026-12-29-track-my-forum-reports/tasks.md) · [规范](../../../openspec/specs/forum-report-api/spec.md) 本人查询、重复回执、通知关联和治理操作过期保护已在本地验收。后端聚焦回归 198 项通过。
- [improve-personal-forum-lists](../../../openspec/changes/archive/2026-12-29-improve-personal-forum-lists/tasks.md) · [规范](../../../openspec/specs/forum-personal-center/spec.md) 本人状态筛选、楼层定位、收藏可见性与互动计数已在本地验收，113 项定向测试和五项目 1,131 项全量测试通过。
- [organize-notification-center](../../../openspec/changes/archive/2026-12-29-organize-notification-center/tasks.md) · [规范](../../../openspec/specs/in-app-notifications/spec.md) 已实现分类未读统计、按类已读、审批后投递及失效链接处理。237 项关联测试和五项目 1,093 项全量回归通过，双账号本地验收通过。
- [add-inquiry-inbox](../../../openspec/changes/archive/2026-12-29-add-inquiry-inbox/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 已验证首次公开后计时、审核中断恢复及按时回复认定。收件人专属提示和通知已读状态经双账号验证。
- [complete-detective-skills](../../../openspec/changes/archive/2026-12-29-complete-detective-skills/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 质询复用发帖治理。仅收件人可见期限及回应状态，审核重复放行只提醒一次，旧版质询也可回应。通过 HTTP 和双账号浏览器验收。

## 进行中

无。

## 缺口与风险

- 永久删除和补投并发时，若清理先移除来源，未读提醒可能保留为无链接的处理记录。已受理的复核仍须保留。
- 交流提醒默认关闭。分类联测使用回环地址的受控模型响应，未测线上误判率。配置回退及历史记录的兼容读取见[设计](./design.md)。
- 时效热榜已完成本地 1 万及 10 万帖串行基准和数据库超时注入。全站仍需对公开候选集计算排名，未覆盖生产并发、冷缓存或线上数据分布。

- **验证覆盖边界**：CI 运行完整 Model.Api 项目，十万帖基准单独启用。测试中的处罚客户端替身用于验证论坛写入逻辑，无法验证 User.Api 的网络连接或服务间鉴权。服务不可用时拒绝写入的 503 路径由 ForumUserSanctionsTests 单独断言。
- **产品边界**：#6 和 #9 的验收范围已覆盖，#9 采用可配置趋势排名，不做个人画像。#18 为长期治理轨道，本次审计修复见 [前端账本](../frontend/ledger.md)。
- **#28 已披露残余风险**：重复检查与记录非原子（并发相同正文可能同时通过，有界竞态）；Redis 未配置/异常时重复信号 fail-open（启用前确认 Redis 正常）；无盐 SHA-256 指纹不能抵抗猜测常见短回复；可信来源仅支持单层代理且依赖 model-api 回环绑定，拓扑变化需复审。[PR #60 验证记录](../../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)已记录真实 Redis 下的重复发帖冒烟；前端只补错误映射单测，未人工浏览器验收发帖 UI（接口冒烟已另做）。
- **规格/归档漂移**：旧归档中部分 `tasks.md` 仍有未勾选项或缺少 `.openspec.yaml`（本轮流程校验仅对现行流程必需项硬失败，历史只登记不改写历史事实）。

## 更新记录

- 2026-12-20：首次建档；按现行 spec、归档记录、CI 配置与 2026-12-20 的 GitHub 开放 Issue 清单回填。确认 AI 版主阶段一已在 master，未把 open 的 M3 增强算作已交付。
- 2026-12-20（续）：为 Issue #28 创建 `forum-anti-spam-behavior-signals` 提案并登记为进行中；清理旧的 registration active 文案（该 change 已归档，现行为以 account 相关账本为准）。尚未实现，不计已交付。
- 2026-12-20（续二）：#28 实现与测试完成（见进行中行）；仍为进行中，待 review/PR/合并/归档。验证边界：未执行真实浏览器（本变更无前端）与 Redis 实例下的行为信号冒烟；新增回归已纳入 CI 筛选，使用进程内后端覆盖窗口过期与键行为。
- 2026-12-20（续三）：bugbot/security 复核完成；修复安全高风险（Model.Api 客户端 IP 不再直接采信 XFF 第一段，默认不信任可信代理头，显式开启只取最右一跳，Compose model-api 回环绑定）与 bugbot 前端 429 展示缺口，并补回归。最新本地证据见上行与 active tasks；仍未合并归档，不计已交付；保留并发检查-记账竞态和 Redis 异常 fail-open 已披露风险。
- 2026-12-20（交付）：PR #58 合并 `fc21252`，CI `50618796795` 三项全绿；归档 `2026-12-20-forum-anti-spam-behavior-signals`，现行 `forum-behavior-signals` 生效；Issue #28 closed、#24 保持 open 并更新进度；移入已交付。
- 2026-12-20（#29 提案）：创建 `forum-blocked-words-operational`（Issue #29 change-E）并登记为进行中；方案为 Mongo 注册表 + 默认 UseRegistry + TTL 快照缓存 + 本实例失效 + 启动静态词迁移 + 治理台管理页。尚未实现，不计已交付。
- 2026-12-20（#29 实现）：按提案完成数据层/启动迁移/过滤器/管理端 CRUD/前端管理页并补 7 条后端注册表集成测试、4 条前端 API 单测；相关静态 `UseRegistry=false` 回归全通过。仍为进行中，待复核/PR/合并归档；前端仅客户端/类型/构建验证，未做真实浏览器人工黄金路径。
- 2026-12-20（#29 复核）：security-review 指出两项阻断——板区限定版主可改全站词表、迁移用 count 判断且吞异常可静默漏词——均已修：新增全局 moderator scope 校验；迁移改 per-word `$setOnInsert` + marker，异常不再吞并已验证删除不复活/部分迁移补齐。Bugbot 指出客户端错误映射不可达（已改四函数 catch 映射并补 2 条失败响应测试）及缓存失败退避时间/更新后失效顺序（均已改）。最新本地证据 **10/10、63/63、276/276、88/88**；仍不计已交付。残余：Mongo 读取故障陈旧快照/静态回退、多实例 TTL 窗口、硬删无审计；未做真实浏览器黄金路径。
- 2026-12-20（#29 交付）：PR #59 合并 `4316cd5`，CI `50620627078` 三项全绿；归档 `2026-12-20-forum-blocked-words-operational`，现行 `forum-blocked-words-registry` 生效；Issue #29 与父 #24 closed，pm-plan 关闭两项并更新里程碑描述（已逐字核对）；本行与上一条中仍称进行中的文字由本交付记录取代。
- 2026-12-27：补录 #28 的隔离 Redis 验证。首次发帖返回 200，空白变体返回 429 和 `DUPLICATE_CONTENT_REJECTED`，未创建重复帖子。
- 2026-12-27：登记 #6 排序与 #9 热榜 API 提案，前端与报表分开推进。
- 2026-12-27：Model.Api 新增 `sort=trending` 和 `Forum:Trending` 配置。新测试 [ForumPostsTrendingTests](../../../backend/tests/JIssWeb.Model.Api.Tests/ForumPostsTrendingTests.cs) 覆盖排序、筛选、分页、配置和错误，详见进行中任务。
- 2026-12-27：[PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，同步普通排序回退与趋势热榜。验证命令、范围与限制见上方归档。
- 2026-12-27 论坛写入测试隔离。关闭独立 User.Api 时，七个测试类共 27 例因处罚查询不可用或后续取值失败。ForumMe 与 ForumNotifications 复用 TestUserSanctionClient，通知套件显式设置测试 JWT。未修改生产代码或断言。连续两次执行 `dotnet test backend/tests/JIssWeb.Model.Api.Tests --no-restore` 均为 542/542，含禁言与服务不可用时返回 503 的断言。
- 2026-12-27：在 [ForumPostsTrendingTests](../../../backend/tests/JIssWeb.Model.Api.Tests/ForumPostsTrendingTests.cs) 先加入索引检查与两个超时用例，索引检查失败，两个数据库故障注入通过。加索引后定向 21/21、含搜索及精选等关联测试 58/58，解决方案构建 0 警告、0 错误。10 万帖分板计数和排名合计读取的文档由 184,614 降到 18,461，全站查询计划不变。[本地基准](./trending-benchmark.md)记录了复测命令、执行计划和写入成本。
- 2026-12-27（未揭露内容隔离，本地验证）按状态隔离私有目标及关联治理记录，举报回执只返回编号并保留待审举报。五项目全量含十万帖基准 991/991，Model 780 项。原待审举报用例曾提示兼容性回归，修正后连同新增用例复测通过。
- 2026-12-29：补录 #64、#65 的回归与索引，归档 #77–#79。#76 的版主授权范围见[身份账本](../identity/ledger.md)。单节点 MongoDB 跨集合写入中断仍可能需要对账，未做私有批次的生产并发压测。
- 2026-12-29 [接口回归](../../../backend/tests/JIssWeb.Model.Api.Tests/ArenaSkillHttpTests.cs)覆盖待审、通知失败补送、第三人和管理员的可见范围、到期前回应及旧版任务。未放行的奖励不可提前标为已读。
- 2026-12-29 [审核和回应回归](../../../backend/tests/JIssWeb.Model.Api.Tests/ArenaSkillHttpTests.cs)覆盖审核前后中断、重审、普通讨论和截止前后 1 毫秒的回复。历史任务沿用原期限。完整命令与结果见[本地验收](../../../openspec/changes/archive/2026-12-29-add-inquiry-inbox/tasks.md)。
- 2026-12-29 [通知分类与范围](../../../backend/tests/JIssWeb.Model.Api.Tests/NotificationCategoryTests.cs)和[回复审批](../../../backend/tests/JIssWeb.Model.Api.Tests/ReviewedReplyNotificationTests.cs)新增 27 项测试。按收件人和放行状态核对未读总数、无效分类、分类操作、原帖及回复可见性。模拟通知写入失败后继续原审批，计数、提醒和首读时间均未重复变更。完整结果见[验收记录](../../../openspec/changes/archive/2026-12-29-organize-notification-center/tasks.md)。
- 2026-12-29 [个人中心与互动](../../../backend/tests/JIssWeb.Model.Api.Tests/PersonalForumListTests.cs)新增 38 项测试，关联回归 113 项通过。核对作者和原帖可见性、收藏排序索引、服务端分页、隐藏后恢复、跨连接交错写入与计数写入失败后的重试。完整命令和覆盖边界见[本地验收](../../../openspec/changes/archive/2026-12-29-improve-personal-forum-lists/tasks.md)。
- 2026-12-29 [举报进度与处理](../../../backend/tests/JIssWeb.Model.Api.Tests/MyReportProgressTests.cs)新增 53 项测试，覆盖本人隔离、同号内容、未揭露数据、重复回执、通知失败、跨连接交错操作及旧标签冲突。后端全量 1,184 项通过，0 跳过。详见[本地验收](../../../openspec/changes/archive/2026-12-29-track-my-forum-reports/tasks.md)。
- 2026-12-29 [交流提醒验收](../../../openspec/changes/archive/2026-12-29-add-moderation-warnings/tasks.md)专项 56 项通过。五个后端项目 1,280 项通过，无跳过。隔离浏览器验证本人反馈、申请复核、并发撤销、失效原文、正常回复通知与账号处罚隔离。尚未合并。
- 2026-12-29 [外部 Agent 与研究授权](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) 在隔离浏览器栈用 Node 示例真实发帖、轮换后回复。点赞返回 401，指认统一 200 且零指认入库。写入范围、身份绑定、禁言、限流、锁帖和待审路径有回归覆盖。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 登记提案，尚未实现。公告列表按现有排序合入最新已公开周链接，不改奖章公告或按人投递的通知。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 已本地验证，待提交与评审。首页公告按现有排序合入最新已公布周，补发与重复读取不产生额外公告。WeeklyRecapAnnouncementTests 及奖章回归共 24 项通过，浏览器实测自白下架和返回周报。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 交付评审修正。交错互动、永久删除和提醒补发、历史通知、举报回执相关定向回归 148 项通过。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 复审回归。下架回滚时按真实关系重算，清理普通通知时保护已受理的私下复核。个人列表、通知、互动及提醒等相关测试 104 项通过。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80)（`cf121b9`）所涉变更已归档，[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)均通过。Model 共 1,121 项通过。个人列表、提醒、通知等关联套件 104 项通过。
