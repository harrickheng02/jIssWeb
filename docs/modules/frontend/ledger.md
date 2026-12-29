# frontend 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；已合并 PR #56 `588a725`（注册护栏 UI）、PR #58 `fc21252`（行为信号错误映射）、PR #59 `4316cd5`（屏蔽词管理台）；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：Vue 3 SPA 外壳、认证/论坛/治理/图灵场页面与数据访问分层已在主线；注册护栏界面 PR #56、#28 行为信号拒绝错误展示、#29 治理台屏蔽词管理页已合并并归档；四个只读 Report 客户端的响应兼容修复已随 PR #60 合并并归档。
- **已交付基线**：路由与外壳、统一 HTTP 客户端/401 单飞刷新、认证/资料/论坛/治理/图灵场现有页面、注册 UI、论坛 UI 令牌约束、发帖/回复/草稿发布 429 错误映射、治理台屏蔽词管理 Tab 均已生效。
- **V1.0** 个人中心、技能、赛季、治理、接入授权和周报已归档。角色或管辖板块改变会使旧详情与证据响应失效。
- **进行中** 无。
- **主要缺口**：[隔离浏览器门禁](../../../scripts/e2e/README.md)覆盖注册、论坛、治理与退出。已验证注册、仪表盘和屏蔽词管理的主要路径，未覆盖全站路由及全部异常状态。

## 已交付

> 历史条目保留各自合并时的证据。2026-12-27 的复验范围见 PR #60。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 前端外壳、路由守卫、统一 API 客户端与 401 单飞刷新 | [frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[bff-page-init-bundles](../../../openspec/specs/bff-page-init-bundles/spec.md) | [router/index.ts](../../../frontend/src/router/index.ts)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[stores/auth.ts](../../../frontend/src/stores/auth.ts) | 归档 `2026-04-12-axios-401-refresh-retry`、`2026-06-21-bff-activation`、`2026-11-13-frontend-data-access-layering`；现行 spec 已同步 |
| 认证/注册/找回密码/资料页面与 UX | [auth-page-experience](../../../openspec/specs/auth-page-experience/spec.md)、[email-verification-registration](../../../openspec/specs/email-verification-registration/spec.md)、[password-reset-email](../../../openspec/specs/password-reset-email/spec.md) | [views/AuthView.vue](../../../frontend/src/views/AuthView.vue)、`ForgotPasswordView.vue`、`ResetPasswordView.vue`、`ProfileView.vue` | 归档 `2026-04-08-auth-page-ux-refresh`、`2026-04-08-email-verification-direct-login`、`2026-04-11-password-reset-email-flow`；现行 spec 已同步 |
| 论坛首页/详情/发帖/通知/个人中心/治理台/标签管理/技能商店与图灵场运营界面 | [frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md)、[forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md)、[forum-tag-admin-ui](../../../openspec/specs/forum-tag-admin-ui/spec.md)、[arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md) | [views/HomeView.vue](../../../frontend/src/views/HomeView.vue)、[views/PostDetailView.vue](../../../frontend/src/views/PostDetailView.vue)、[views/AdminArenaDashboardView.vue](../../../frontend/src/views/AdminArenaDashboardView.vue)、[views/ModerationReportsQueueView.vue](../../../frontend/src/views/ModerationReportsQueueView.vue)、[views/SkillShopView.vue](../../../frontend/src/views/SkillShopView.vue) 等 | 归档 `2026-04-10-add-forum-homepage-skeleton`、`2026-04-20-frontend-moderation-sticky-ui-minset`、`2026-05-07-forum-report-minimal-closed-loop` 及 V0.2/V0.3 相应归档；`ci.yml` Frontend 运行 vue-tsc、Vitest、生产构建 |
| 图灵名人堂匿名公开页与档案（#37，V1.0 提前交付） | [arena-hall-of-turing](../../../openspec/specs/arena-hall-of-turing/spec.md) | [views/ArenaHallOfTuringView.vue](../../../frontend/src/views/ArenaHallOfTuringView.vue)、[views/ArenaProfileView.vue](../../../frontend/src/views/ArenaProfileView.vue) | 随 PR #50 合并（`4e05a9b`），归档 `2026-11-14-turing-arena-hall-of-turing`；Issue #37 closed；前端测试与构建在 CI |
| **注册护栏 UI（V0.3）**：注册页关闭态/剩余名额提示、`clients.ts` 状态 DTO/错误码、运营仪表盘注册流入卡片（`enabled`/`available`、已关闭/暂不可用态） | [registration-gate](../../../openspec/specs/registration-gate/spec.md)（前端消费口径）、[auth-page-experience](../../../openspec/specs/auth-page-experience/spec.md) | [views/AuthView.vue](../../../frontend/src/views/AuthView.vue)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[views/AdminArenaDashboardView.vue](../../../frontend/src/views/AdminArenaDashboardView.vue)、[api/clients.arena-dashboard.test.ts](../../../frontend/src/api/clients.arena-dashboard.test.ts)、[api/clients.registration-gate.test.ts](../../../frontend/src/api/clients.registration-gate.test.ts) | PR #56 合并 `588a725`（`be31233` 复核修复增加面板 `available/enabled` 展示）；归档 [2026-12-20-registration-rollout-gate](../../../openspec/changes/archive/2026-12-20-registration-rollout-gate/tasks.md)；本地 `vue-tsc` 0 错、Vitest **79/79**、`npm run build` 成功；CI run `50608718377` Frontend SUCCESS；后续注册与仪表盘验收见 PR #60 |
| **行为信号 429 错误映射（#28）**：发帖/回复/草稿发布均把 `DUPLICATE_CONTENT_REJECTED` 映射为带服务端文案的失败 `ApiResult`，不抛裸 Axios 异常 | [forum-behavior-signals](../../../openspec/specs/forum-behavior-signals/spec.md) | [api/clients.ts](../../../frontend/src/api/clients.ts)、[api/clients.behavior-signals.test.ts](../../../frontend/src/api/clients.behavior-signals.test.ts) | PR #58 合并 `fc21252`；CI run `50618796795` Frontend SUCCESS；新增 3 条错误展示测试，当时 Vitest **82/82**；未真实浏览器发帖验收 |
| **治理台屏蔽词管理（#29）**：路由 `moderation-blocked-words`、Hub「屏蔽词管理」Tab、列表/搜索/状态筛选/分页、新增/编辑/启用停用/删除确认、400/404/409 中文错误反馈 | [forum-blocked-words-registry](../../../openspec/specs/forum-blocked-words-registry/spec.md) | [views/AdminBlockedWordsView.vue](../../../frontend/src/views/AdminBlockedWordsView.vue)、[composables/useAdminBlockedWords.ts](../../../frontend/src/composables/useAdminBlockedWords.ts)、[components/moderation/ModerationHubTabs.vue](../../../frontend/src/components/moderation/ModerationHubTabs.vue)、[router/index.ts](../../../frontend/src/router/index.ts)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[api/clients.blocked-words.test.ts](../../../frontend/src/api/clients.blocked-words.test.ts) | PR #59 合并 `4316cd5`；CI run `50620627078` Frontend SUCCESS；最终本地 `vue-tsc` exit0、Vitest **20 files / 88 tests**（新增 6 条 blocked-words API 成功/失败映射测试）、`npm run build` 成功（仅既有 chunk 提示）；令牌布局与模板静态自查；后续管理页验收见 PR #60 |
| **Report 只读响应兼容**，覆盖仪表盘、名人堂、公开档案与 AIQI 趋势 | [report-raw-response-client](../../../openspec/specs/report-raw-response-client/spec.md) | [clients.ts](../../../frontend/src/api/clients.ts)、[仪表盘测试](../../../frontend/src/api/clients.arena-dashboard.test.ts)、[名人堂测试](../../../frontend/src/api/clients.arena-hall-of-turing.test.ts) | PR #60 合并 `cdaf212`，[PR #60 验证记录](../../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)。定向 10/10，全量 Vitest 90/90，类型检查及构建通过。 |
| 首页趋势筛选 | [forum-homepage-shell](../../../openspec/specs/forum-homepage-shell/spec.md) | [useForumHomeFeed.ts](../../../frontend/src/composables/useForumHomeFeed.ts) | [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，[归档](../../../openspec/changes/archive/2026-12-27-show-trending-feed/tasks.md)，9 项回归，桌面与窄屏排序通过。 |
| 管理员区间发帖面板 | [arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md) | [CommunityPeriodReport.vue](../../../frontend/src/components/reporting/CommunityPeriodReport.vue) | [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，[归档](../../../openspec/changes/archive/2026-12-27-show-community-period-report/tasks.md)，7 项回归，Chromium 验证发帖分类、空集、时间边界与可见性。 |
| 治理台与帖内审计的并发查询 | [forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md) | [moderationAuditConcurrency.test.ts](../../../frontend/src/views/moderationAuditConcurrency.test.ts) | [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，[归档](../../../openspec/changes/archive/2026-12-27-fix-moderation-audit-stale-results/tasks.md)，14 项组件回归和两条 Chromium 受控响应路径通过。 |
| 举报队列筛选与同帖治理状态 | [forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md) | `useModerationReportsQueue.ts` | [PR #66](https://github.com/harrickheng02/jIssWeb/pull/66) 合并 `8be5b09`，CI 3/3，[归档与验证](../../../openspec/changes/archive/2026-12-29-fix-report-queue-consistency/tasks.md) |
| 详情切换与处置后末页回退 | [forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md)、[forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md) | `PostDetailView.vue`、`ModerationReportsQueueView.vue` | [PR #70](https://github.com/harrickheng02/jIssWeb/pull/70) 合并 `5e42b6b`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-keep-governance-context/tasks.md) |
| 注册余量与仪表盘独立刷新 | [registration-gate](../../../openspec/specs/registration-gate/spec.md)、[arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md) | `AuthView.vue`、`AdminArenaDashboardView.vue` | [PR #71](https://github.com/harrickheng02/jIssWeb/pull/71) 合并 `54465ca`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-show-registration-quota-and-isolate-dashboard/tasks.md) |
| 窄屏页头和按需加载组件 | [forum-homepage-shell](../../../openspec/specs/forum-homepage-shell/spec.md) | `AppHeader.vue`、`element.ts` | [PR #73](https://github.com/harrickheng02/jIssWeb/pull/73) 合并 `dbf713e`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-compact-forum-header/tasks.md) |
| 发帖、板块、热门与键盘和触屏操作 | [forum-homepage-shell](../../../openspec/specs/forum-homepage-shell/spec.md) | `AppHeader.vue`、`HeaderUserMenu.vue` | [PR #74](https://github.com/harrickheng02/jIssWeb/pull/74) 合并 `4001443`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-connect-header-actions/tasks.md) |
| 作者私有内容与草稿会话隔离 | [forum-draft-lifecycle](../../../openspec/specs/forum-draft-lifecycle/spec.md)、[forum-blocked-word-local-only](../../../openspec/specs/forum-blocked-word-local-only/spec.md) | `useMeDrafts.ts`、`draftUi.ts` | [PR #75](https://github.com/harrickheng02/jIssWeb/pull/75) 合并 `8a86857`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-isolate-author-content/tasks.md) |
| 复审筛选、冲突刷新和重试提示 | [forum-ai-moderator](../../../openspec/specs/forum-ai-moderator/spec.md) | `ModerationReviewQueueView.vue` | [PR #77](https://github.com/harrickheng02/jIssWeb/pull/77) 合并 `573e9a7`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-serialize-review-decisions/tasks.md) |
| 编辑冲突保留输入、待审回复展示 | [forum-ai-moderator](../../../openspec/specs/forum-ai-moderator/spec.md) | `PostDetailView.vue` | [PR #78](https://github.com/harrickheng02/jIssWeb/pull/78) 合并 `e42decd`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-guard-edits-and-reply-counts/tasks.md) |
| 举报弹窗按会话与目标隔离 | [forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md) | `PostDetailView.vue` | [PR #79](https://github.com/harrickheng02/jIssWeb/pull/79) 合并 `a5fffab`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-keep-unreleased-content-private/tasks.md) |

### V1.0 冻结范围

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本模块入口包括 `PostDetailView`、`useModerationReportsQueue`、`useReminderQueue` 和 `MeResearchView`。两份类型检查、61 个文件共 718 项测试和生产构建通过，浏览器覆盖 320 与 390 像素视口。完整命令和升级验证见[交付清单](../../development/V1-RELEASE.md)。以下各条保留阶段性测试记录。

- [publish-arena-weekly-recaps](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) · [规范](../../../openspec/specs/arena-weekly-recap/spec.md) 首页、名人堂、赛季、登录及原帖支持周报导航和回跳。兼容旧服务，清除过期成绩与名单，验证窄屏、换号与撤帖。前端 706 项、两套类型检查及构建通过。
- [open-agent-and-research-access](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) · [规范](../../../openspec/specs/external-agent-access/spec.md) 已接通凭证管理、调度接管提示、研究编号复制与查找、审批和个人周数据下载。50 项定向、634 项全量、类型检查、构建及 320/390 像素隔离浏览器检查通过。
- [add-moderation-warnings](../../../openspec/changes/archive/2026-12-29-add-moderation-warnings/tasks.md) · [规范](../../../openspec/specs/forum-discussion-reminders/spec.md) 作者端反馈、复核和结果通知及治理台分板块处置、审计筛选完成本地验证。授权范围变更后丢弃旧列表。前端 592 项及生产构建通过。
- [add-arena-seasons](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md) · [规范](../../../openspec/specs/arena-seasons/spec.md) 个人中心与积分页已接入月赛季和季度战绩。新季度未计分显示 0 分且无名次。Vitest 575 项、双配置类型检查、生产构建和浏览器 51 个检查点通过。
- [track-my-forum-reports](../../../openspec/changes/archive/2026-12-29-track-my-forum-reports/tasks.md) · [规范](../../../openspec/specs/forum-report-moderation-ui/spec.md) 我的举报、提交与通知入口、治理队列冲突刷新已在本地验收。前端聚焦回归 173 项和 45 个双账号浏览器检查点通过。
- [improve-personal-forum-lists](../../../openspec/changes/archive/2026-12-29-improve-personal-forum-lists/tasks.md) · [规范](../../../openspec/specs/forum-personal-center/spec.md) 个人列表、原楼层定位和详情互动已在本地验收，96 项定向测试、504 项全量测试、类型检查、生产构建及双账号回归通过。
- [organize-notification-center](../../../openspec/changes/archive/2026-12-29-organize-notification-center/tasks.md) · [规范](../../../openspec/specs/in-app-notifications/spec.md) 已实现分类筛选、显式已读、快速返回、手动刷新与无效分类提示。36 项关联测试、468 项前端全量测试、类型检查、生产构建和双账号浏览器验收通过。
- [recover-detective-orders](../../../openspec/changes/archive/2026-12-29-recover-detective-orders/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 已实现原单重试、待发核对和本人购买记录。双账号验证通过。
- [add-inquiry-inbox](../../../openspec/changes/archive/2026-12-29-add-inquiry-inbox/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 已实现个人质询列表、分类、按时待审提示和直达回复。相关 79 项测试及双账号验证通过。
- [complete-detective-skills](../../../openspec/changes/archive/2026-12-29-complete-detective-skills/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 已实现账号入口、商店、按作者使用、质询回复与分页明细。验证范围和命令见任务记录。

## 进行中

无。

## 缺口与风险

- 匿名名额是页面加载时的全站快照。服务端仍会检查当前配额和来源 IP。仪表盘轮询可选，60 秒间隔、隐藏与卸载行为使用 Vitest 模拟时钟核验，未进行生产负载测量。

- #18 迟到的跨帖响应和 21→20 条举报的末页收缩使用受控 API 复测。实际后端验证仅用隔离库内合成账户。切换帖子或账号时不带走未提交输入，已发往服务器的操作无法在浏览器撤回。

- 归档 bff-activation 的 D8 与原始 bff-cookie-session 的纯内存约定存在差异。此轮沿用标签内 `sessionStorage` 中的 Access Token，未增加持久化凭据。Web Locks 不可用时只能在标签内串行请求。外部邮件、CAPTCHA、跨设备登录与生产 HTTPS 尚未验证。

- 举报队列本地浏览器回归使用受控 API 响应以固定请求完成顺序，未连接真实账号和治理数据。未验证跨设备同步或所有后端历史套件。
- #18 的无头 Chromium 验收使用受控 API 响应复现乱序，未连真实登录和服务端链路。审计接口另用 Mongo2Go 集成测试验证。该次验证使用当时的后端筛选套件。
- **浏览器覆盖**：[PR #60 验证记录](../../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)收录 2026-12-20 真实无头 Chrome 的 32 项断言，含注册、管理员登录、仪表盘和屏蔽词管理。本地受控响应已补测注册关闭态与仪表盘注册数据暂不可用态。真实邮件与 CAPTCHA 仍未验证。
- **UI 约束为规则与评审门禁**：forum-tokens/无硬编码等主要由 `.cursor/rules/forum-ui.mdc` 与 review 保证；本轮注册卡片沿用既有样式类，新增的「注册数据暂不可用」「注册通道已关闭」文案使用现有 `item-empty` 样式，无裸色/裸间距。
- **验证边界**：前端 CI 运行类型检查、Vitest 和生产构建。CI 另跑隔离双账号流程，未囊括上述全部一次性验收。

## 更新记录

- 2026-12-20：首次建档；按现行 spec、归档/合并记录、CI 与 PR #56 文件差异回填，注册 UI 仅记为进行中。
- 2026-12-20（续一）：PR #56 经复核修复（新增面板 `available/enabled` 展示与夹具）后合并 `588a725`；更新本地实测通过，登记浏览器黄金路径缺口。
- 2026-12-20（续二）：变更归档并同步现行 `registration-gate` 契约；注册 UI 移入「已交付」，记录归档/PR/CI/本地测试证据。
- 2026-12-20（续三）：#28 PR #58 合并 `fc21252`，三条行为信号错误映射测试随归档交付；#29 PR #59 合并 `4316cd5`，新增屏蔽词管理页/客户端/路由/Tab，6 条客户端测试覆盖成功与 409/400/404 服务端错误映射；最终本地 20 files/88 tests、类型检查、build 通过。真实浏览器人工黄金路径仍未执行，登记为缺口。
- 2026-12-27：归档 PR #60 并同步 [report-raw-response-client](../../../openspec/specs/report-raw-response-client/spec.md)。此前的“仪表盘加载失败”已修复，真实 Chrome 记录显示注册流入为今日注册 1、已验证 1、待验证 0、剩余 3。
- 2026-12-27：登记 #9 首页趋势提案，热门侧栏保留现有契约。
- 2026-12-27：#6 与 #9 界面已完成本地验证。真实浏览器使用临时 JWT 和会话替身，业务数据来自隔离 MongoDB。详见两份任务记录。
- 2026-12-27（#18 提案）登记审计查询乱序修复，范围仅为两个前端查询视图。
- 2026-12-27（#18 回归）新增 `moderationAuditConcurrency.test.ts`，修复前 14 项均失败。
- 2026-12-27（#18 本地验证）两个组件使用独立请求序号，抽屉关闭或切换帖子时废弃旧查询。审计相关 Vitest 20/20，前端全量 104/104，类型检查与生产构建通过。Chromium 受控响应验证两条路径。修正 Model.Api.Tests 的测试令牌参数和宿主设置后，审计集成测试 19/19 通过，生产权限代码未变。
- 2026-12-27：[PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，同步首页趋势筛选、管理员区间发帖面板、治理台与帖内审计的并发查询。验证命令、范围与限制见上方归档。
- 2026-12-27（#18 举报队列提案）Chromium 复现重复查询、旧回包覆盖筛选和重开工单后置顶状态丢失。
- 2026-12-27（举报队列回归）新增 `useModerationReportsQueue.test.ts`，修复前 9 条用例全部失败。
- 2026-12-27（举报队列本地验证）`useModerationReportsQueue` 按最新请求更新列表与预览；`ForumPostGovernancePanel` 在成功后通知对应主帖的工单。Chromium 受控响应覆盖筛选、分页、空态、CSV、跨行与跨帖操作、受理和处置。前端目标 33/33、全量 133/133，类型检查及生产构建通过。验证命令与结果见进行中变更。
- 2026-12-27（未揭露内容隔离，本地验证）详情举报防止重复提交与迟到回包覆盖新目标。8 个新增测试中 7 项先失败。详情用例 40/40，Vitest 358/358，vue-tsc 和生产构建通过。已发出的请求仍可在服务器完成。
- 2026-12-29：归档举报队列、页头、草稿与治理交互。#69 的会话撤销和双账号浏览器回归见[平台账本](../platform/ledger.md)。
- 2026-12-29 [技能与积分](../../../frontend/src/views/skillShop.test.ts)、[匿名标记](../../../frontend/src/components/forum/ArenaAccuseButton.test.ts)、[作者选择与回应](../../../frontend/src/views/postDetailNavigation.test.ts)已覆盖跨账号、跨帖子、失败重试、待审与到期。[双账号验收](../../../scripts/e2e/skills.mjs)使用临时真实服务。
- 2026-12-29 Vitest 400/400，类型检查、带 manifest 的生产构建和双账号 Chromium 验收通过。首次进入的积分与商店入口从头像菜单直接打开。
- 2026-12-29 [商店回归](../../../frontend/src/views/skillShop.test.ts)覆盖丢失回执、重新打开、同款多订单、补发、历史分页和故障重试。[会话核对](../../../frontend/src/stores/auth.test.ts)覆盖同一人续期和静默切换身份。[隔离服务验收](../../../scripts/e2e/skills.mjs)覆盖购买前后中断、原单重发、后台补发和 320 像素订单展开。Vitest 418 项、两套类型检查和生产构建通过。
- 2026-12-29 [列表测试](../../../frontend/src/views/me/MeInquiriesView.test.ts)和[原帖测试](../../../frontend/src/views/postDetailNavigation.test.ts)核对会话隔离、游标失效、截止提醒和回复框焦点。[真实双账号流程](../../../scripts/e2e/skills.mjs)覆盖 320 像素视口、独立已读状态及已回应历史。完整命令与结果见[本地验收](../../../openspec/changes/archive/2026-12-29-add-inquiry-inbox/tasks.md)。
- 2026-12-29 [通知页](../../../frontend/src/views/NotificationsView.test.ts)和[页头未读数](../../../frontend/src/composables/useNotificationBadge.test.ts)覆盖晚到响应、请求失败、快速返回、账号隔离和末页回退。离开页面不再自动批量已读。[双账号回归](../../../scripts/e2e/notifications.mjs)覆盖原帖定位、失效楼层、320 像素下的键盘和触屏操作及按类已读。详见[验收记录](../../../openspec/changes/archive/2026-12-29-organize-notification-center/tasks.md)。
- 2026-12-29 [个人列表](../../../frontend/src/views/me/personalContent.test.ts)、[接口](../../../frontend/src/api/personalContent.test.ts)与[详情导航](../../../frontend/src/views/postDetailNavigation.test.ts)共 96 项通过。验证状态和页码恢复、本机时间顺序、原楼层定位、互动确认、失败恢复与跨会话隔离。[双账号浏览器回归](../../../scripts/e2e/personal.mjs)覆盖管理员身份和 320 像素下的操作。详见[本地验收](../../../openspec/changes/archive/2026-12-29-improve-personal-forum-lists/tasks.md)。
- 2026-12-29 [举报进度](../../../frontend/src/views/me/MeReportsView.test.ts)、[接口](../../../frontend/src/api/myReports.test.ts)、[帖子](../../../frontend/src/views/postDetailNavigation.test.ts)、[通知](../../../frontend/src/views/NotificationsView.test.ts)及[治理队列](../../../frontend/src/composables/useModerationReportsQueue.test.ts)共 173 项通过。全量 565 项通过。[双账号浏览器回归](../../../scripts/e2e/reports.mjs)核对断线后原说明保留、跨标签冲突、未读隔离与窄屏操作。详见[本地验收](../../../openspec/changes/archive/2026-12-29-track-my-forum-reports/tasks.md)。
- 2026-12-29 [侦探赛季](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md)登记月赛季、匿名同分榜和季度回看的个人入口。
- 2026-12-29 [侦探赛季验收](../../../openspec/changes/archive/2026-12-29-add-arena-seasons/tasks.md)覆盖选月、季度明细、切换账号、跨年自动更新和往季固定链接。赛季与技能 42 项、前端 575 项通过。浏览器在 320 像素下回看归档，在 390 像素下验证真实周揭露后本季从零开始。
- 2026-12-29 在 [交流提醒](../../../openspec/changes/archive/2026-12-29-add-moderation-warnings/tasks.md) 中接入通知中心和治理工作台。复核和撤销依赖当前状态，账号或授权范围变化后不沿用旧结果。`npm test -- --maxWorkers=4` 通过 53 个文件共 592 项，类型检查和生产构建通过。隔离联测核对移动端触控、键盘、跨标签冲突和原文更新。
- 2026-12-29 [外部 Agent 与研究授权](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) 接入和研究页面新增 42 项测试。管理编号筛选不展示旧查询或错配结果。身份切换后不展示迟到的明文或保存迟到的文件。57 个测试文件、634 项回归及生产构建通过。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 登记提案，尚未实现。首页、名人堂和个人赛季链接到公开战报，支持按周回看自白和仅本人可见的命中、误判汇总。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 已本地验证，待提交与评审。首页、名人堂、赛季、登录及原帖支持周报导航和回跳。兼容旧服务，清除过期成绩与名单，验证窄屏、换号与撤帖。前端 706 项、两套类型检查及构建通过。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 交付评审修正。前端 714 项、两份 TypeScript 配置与生产构建通过，包含缩权、换号后旧证据包失效及撤销交错。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 复审回归。详情页缩权后重新取数，授权顺序变化保留输入。详情、登出、举报队列及提醒 130 项和全量 718 项通过。两份类型检查与生产构建通过。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80)（`cf121b9`）所涉变更已归档，[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)均通过。两份类型检查、61 个文件共 718 项测试和生产构建通过，浏览器覆盖 320 与 390 像素视口。
