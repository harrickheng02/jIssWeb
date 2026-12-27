# frontend 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；已合并 PR #56 `588a725`（注册护栏 UI）、PR #58 `fc21252`（行为信号错误映射）、PR #59 `4316cd5`（屏蔽词管理台）；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：Vue 3 SPA 外壳、认证/论坛/治理/图灵场页面与数据访问分层已在主线；注册护栏界面 PR #56、#28 行为信号拒绝错误展示、#29 治理台屏蔽词管理页已合并并归档；四个只读 Report 客户端的响应兼容修复已随 PR #60 合并并归档。
- **已交付基线**：路由与外壳、统一 HTTP 客户端/401 单飞刷新、认证/资料/论坛/治理/图灵场现有页面、注册 UI、论坛 UI 令牌约束、发帖/回复/草稿发布 429 错误映射、治理台屏蔽词管理 Tab 均已生效。
- **进行中**：举报队列状态同步和浏览器退出一致性。
- **主要缺口**：CI 缺少自动化浏览器 E2E 门禁。已验证注册、仪表盘和屏蔽词管理的主要路径，未覆盖全站路由及全部异常状态。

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

## 进行中

- [keep-unreleased-content-private](../../../openspec/changes/keep-unreleased-content-private/tasks.md) 详情页隐藏无效举报入口，隔离不同目标与会话的提交。

- [guard-edits-and-reply-counts](../../../openspec/changes/guard-edits-and-reply-counts/tasks.md) 待审回复与公开评论数、编辑冲突和会话切换。

- [serialize-review-decisions](../../../openspec/changes/serialize-review-decisions/tasks.md) 复审筛选与账号隔离、冲突刷新和中断重试提示。
- [isolate-author-content](../../../openspec/changes/isolate-author-content/tasks.md) 换号和退出时清理作者视图，阻止旧账号操作影响新会话。草稿行互斥、末页回退和板块重试。前端 274 项与双账号 Chromium 通过，待 CI。
- [connect-header-actions](../../../openspec/changes/connect-header-actions/tasks.md) 页头发帖、板块和热门，账号键盘与触屏操作，导航时取消延迟搜索，保存和发布互斥。慢导航与板块重试等 29 项定向场景、240 项全量前端测试及隔离 Chromium 通过，待 CI。
- [compact-forum-header](../../../openspec/changes/compact-forum-header/tasks.md) 窄屏页头与组件清单。登录页头 276→97 像素，首页 JS 和 CSS 分文件 gzip 合计 414279→297970 字节，Vitest 211 项与隔离 Chromium 通过，待 CI。
- [show-registration-quota-and-isolate-dashboard](../../../openspec/changes/show-registration-quota-and-isolate-dashboard/tasks.md) 注册余量与区间报表故障隔离。16 项组件测试、390 和 1370 像素宽 Chromium 验证通过，待 CI。
- [keep-governance-context](../../../openspec/changes/keep-governance-context/tasks.md) 修复 #18 详情切换、删除确认与举报末页收缩。30 项新增回归，前端 194 项、受控 Chromium 与双账号真实本地服务通过，待 CI 与合并。
- [unify-browser-logout](../../../openspec/changes/unify-browser-logout/tasks.md) 统一个人设置与头像退出，覆盖会话切换、重开受限链接、迟到响应和通知页离开。前端 164 项与[隔离浏览器回归](../../../scripts/e2e/README.md)通过，待 PR 与 CI。
- [fix-report-queue-consistency](../../../openspec/changes/fix-report-queue-consistency/tasks.md) 已在本地修复举报队列切换、刷新与同帖操作后状态漂移，待合并归档。

## 缺口与风险

- 匿名名额是页面加载时的全站快照。服务端仍会检查当前配额和来源 IP。仪表盘轮询可选，60 秒间隔、隐藏与卸载行为使用 Vitest 模拟时钟核验，未进行生产负载测量。

- #18 迟到的跨帖响应和 21→20 条举报的末页收缩使用受控 API 复测。实际后端验证仅用隔离库内合成账户。切换帖子或账号时不带走未提交输入，已发往服务器的操作无法在浏览器撤回。

- 归档 bff-activation 的 D8 与原始 bff-cookie-session 的纯内存约定存在差异。此轮沿用标签内 `sessionStorage` 中的 Access Token，未增加持久化凭据。Web Locks 不可用时只能在标签内串行请求。外部邮件、CAPTCHA、跨设备登录与生产 HTTPS 尚未验证。

- 举报队列本地浏览器回归使用受控 API 响应以固定请求完成顺序，未连接真实账号和治理数据。未验证跨设备同步或所有后端历史套件。
- #18 的无头 Chromium 验收使用受控 API 响应复现乱序，未连真实登录和服务端链路。审计接口另用 Mongo2Go 集成测试验证。后端 CI 只覆盖筛选套件，本次未执行所有历史测试。
- **浏览器覆盖**：[PR #60 验证记录](../../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)收录 2026-12-20 真实无头 Chrome 的 32 项断言，含注册、管理员登录、仪表盘和屏蔽词管理。本地受控响应已补测注册关闭态与仪表盘注册数据暂不可用态。真实邮件与 CAPTCHA 仍未验证。
- **UI 约束为规则与评审门禁**：forum-tokens/无硬编码等主要由 `.cursor/rules/forum-ui.mdc` 与 review 保证；本轮注册卡片沿用既有样式类，新增的「注册数据暂不可用」「注册通道已关闭」文案使用现有 `item-empty` 样式，无裸色/裸间距。
- **验证边界**：前端 CI 运行类型检查、Vitest 和生产构建。上述一次性浏览器验收未纳入 CI。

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
