# frontend 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；已合并 PR #56 `588a725`（注册护栏 UI）、PR #58 `fc21252`（行为信号错误映射）、PR #59 `4316cd5`（屏蔽词管理台）；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：Vue 3 SPA 外壳、认证/论坛/治理/图灵场页面与数据访问分层已在主线；注册护栏界面 PR #56、#28 行为信号拒绝错误展示、#29 治理台屏蔽词管理页已合并并归档；真实浏览器收尾验收发现 Report 客户端错误假设 `ApiResult` 外层（存量缺陷），修复 `fix-arena-report-raw-responses` 进行中。
- **已交付基线**：路由与外壳、统一 HTTP 客户端/401 单飞刷新、认证/资料/论坛/治理/图灵场现有页面、注册 UI、论坛 UI 令牌约束、发帖/回复/草稿发布 429 错误映射、治理台屏蔽词管理 Tab 均已生效。
- **进行中**：无。
- **主要缺口**：无自动化浏览器 E2E 门禁；注册页/治理台注册面板/屏蔽词管理页的真实浏览器视觉与点击黄金路径尚未人工验证；#29 管理页目前只有 API 客户端错误映射与成功调用单测、类型检查与构建证据，不等同端到端通过。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录与 CI 配置。历史条目不是本轮重新测试；本轮实测见注册 UI 证据行。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 前端外壳、路由守卫、统一 API 客户端与 401 单飞刷新 | [frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[bff-page-init-bundles](../../../openspec/specs/bff-page-init-bundles/spec.md) | [router/index.ts](../../../frontend/src/router/index.ts)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[stores/auth.ts](../../../frontend/src/stores/auth.ts) | 归档 `2026-04-12-axios-401-refresh-retry`、`2026-06-21-bff-activation`、`2026-11-13-frontend-data-access-layering`；现行 spec 已同步 |
| 认证/注册/找回密码/资料页面与 UX | [auth-page-experience](../../../openspec/specs/auth-page-experience/spec.md)、[email-verification-registration](../../../openspec/specs/email-verification-registration/spec.md)、[password-reset-email](../../../openspec/specs/password-reset-email/spec.md) | [views/AuthView.vue](../../../frontend/src/views/AuthView.vue)、`ForgotPasswordView.vue`、`ResetPasswordView.vue`、`ProfileView.vue` | 归档 `2026-04-08-auth-page-ux-refresh`、`2026-04-08-email-verification-direct-login`、`2026-04-11-password-reset-email-flow`；现行 spec 已同步 |
| 论坛首页/详情/发帖/通知/个人中心/治理台/标签管理/技能商店与图灵场运营界面 | [frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md)、[forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md)、[forum-tag-admin-ui](../../../openspec/specs/forum-tag-admin-ui/spec.md)、[arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md) | [views/HomeView.vue](../../../frontend/src/views/HomeView.vue)、[views/PostDetailView.vue](../../../frontend/src/views/PostDetailView.vue)、[views/AdminArenaDashboardView.vue](../../../frontend/src/views/AdminArenaDashboardView.vue)、[views/ModerationReportsQueueView.vue](../../../frontend/src/views/ModerationReportsQueueView.vue)、[views/SkillShopView.vue](../../../frontend/src/views/SkillShopView.vue) 等 | 归档 `2026-04-10-add-forum-homepage-skeleton`、`2026-04-20-frontend-moderation-sticky-ui-minset`、`2026-05-07-forum-report-minimal-closed-loop` 及 V0.2/V0.3 相应归档；`ci.yml` Frontend 运行 vue-tsc、Vitest、生产构建 |
| 图灵名人堂匿名公开页与档案（#37，V1.0 提前交付） | [arena-hall-of-turing](../../../openspec/specs/arena-hall-of-turing/spec.md) | [views/ArenaHallOfTuringView.vue](../../../frontend/src/views/ArenaHallOfTuringView.vue)、[views/ArenaProfileView.vue](../../../frontend/src/views/ArenaProfileView.vue) | 随 PR #50 合并（`4e05a9b`），归档 `2026-11-14-turing-arena-hall-of-turing`；Issue #37 closed；前端测试与构建在 CI |
| **注册护栏 UI（V0.3）**：注册页关闭态/剩余名额提示、`clients.ts` 状态 DTO/错误码、运营仪表盘注册流入卡片（`enabled`/`available`、已关闭/暂不可用态） | [registration-gate](../../../openspec/specs/registration-gate/spec.md)（前端消费口径）、[auth-page-experience](../../../openspec/specs/auth-page-experience/spec.md) | [views/AuthView.vue](../../../frontend/src/views/AuthView.vue)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[views/AdminArenaDashboardView.vue](../../../frontend/src/views/AdminArenaDashboardView.vue)、[api/clients.arena-dashboard.test.ts](../../../frontend/src/api/clients.arena-dashboard.test.ts)、[api/clients.registration-gate.test.ts](../../../frontend/src/api/clients.registration-gate.test.ts) | PR #56 合并 `588a725`（`be31233` 复核修复增加面板 `available/enabled` 展示）；归档 [2026-12-20-registration-rollout-gate](../../../openspec/changes/archive/2026-12-20-registration-rollout-gate/tasks.md)；本地 `vue-tsc` 0 错、Vitest **79/79**、`npm run build` 成功；CI run `50608718377` Frontend SUCCESS；真实浏览器黄金路径未执行 |
| **行为信号 429 错误映射（#28）**：发帖/回复/草稿发布均把 `DUPLICATE_CONTENT_REJECTED` 映射为带服务端文案的失败 `ApiResult`，不抛裸 Axios 异常 | [forum-behavior-signals](../../../openspec/specs/forum-behavior-signals/spec.md) | [api/clients.ts](../../../frontend/src/api/clients.ts)、[api/clients.behavior-signals.test.ts](../../../frontend/src/api/clients.behavior-signals.test.ts) | PR #58 合并 `fc21252`；CI run `50618796795` Frontend SUCCESS；新增 3 条错误展示测试，当时 Vitest **82/82**；未真实浏览器发帖验收 |
| **治理台屏蔽词管理（#29）**：路由 `moderation-blocked-words`、Hub「屏蔽词管理」Tab、列表/搜索/状态筛选/分页、新增/编辑/启用停用/删除确认、400/404/409 中文错误反馈 | [forum-blocked-words-registry](../../../openspec/specs/forum-blocked-words-registry/spec.md) | [views/AdminBlockedWordsView.vue](../../../frontend/src/views/AdminBlockedWordsView.vue)、[composables/useAdminBlockedWords.ts](../../../frontend/src/composables/useAdminBlockedWords.ts)、[components/moderation/ModerationHubTabs.vue](../../../frontend/src/components/moderation/ModerationHubTabs.vue)、[router/index.ts](../../../frontend/src/router/index.ts)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[api/clients.blocked-words.test.ts](../../../frontend/src/api/clients.blocked-words.test.ts) | PR #59 合并 `4316cd5`；CI run `50620627078` Frontend SUCCESS；最终本地 `vue-tsc` exit0、Vitest **20 files / 88 tests**（新增 6 条 blocked-words API 成功/失败映射测试）、`npm run build` 成功（仅既有 chunk 提示）；令牌布局与模板静态自查；**未执行真实浏览器人工黄金路径** |

## 进行中

| change / 范围 | 当前事实（核对日期与来源） | 尚未完成 | 下一步 |
| --- | --- | --- | --- |
| [fix-arena-report-raw-responses](../../../openspec/changes/fix-arena-report-raw-responses/tasks.md)：四个只读 Report 客户端归一化真实原始 DTO/数组，保持包装响应与 404 兼容 | **2026-12-20 实现+真实 Chrome 验证完成，待提交**：先改测试 mock 为原始 payload（7 failed / 3 passed）复现，再新增 `normalizeReportResponse` 并用于 dashboard/hall/profile/aiqi-trend；本地 targeted 10/10、前端全量 20 files/90 tests + vue-tsc + build；真实 Chrome 仪表盘注册流入加载（1/1/0/3），#29 管理页 CRUD 与真实 Redis 行为信号同时通过。 | 提交/PR/CI/合并/归档、更新账本与证据。 | 更新任务与账本 → commit/PR → CI → merge/archive。 |

## 缺口与风险

- **无自动化浏览器 E2E 门禁**：当前 CI 只做 `vue-tsc --noEmit`、`npx vitest run`、`npm run build`；真实浏览器黄金路径依赖开发者/Agent 执行并留证，不能把组件单测与构建等同于端到端验证。本轮注册 UI 只完成单测、类型检查与构建，尚未做人工浏览器验收（尤其关闭态/暂不可用态视觉）。
- **UI 约束为规则与评审门禁**：forum-tokens/无硬编码等主要由 `.cursor/rules/forum-ui.mdc` 与 review 保证；本轮注册卡片沿用既有样式类，新增的「注册数据暂不可用」「注册通道已关闭」文案使用现有 `item-empty` 样式，无裸色/裸间距。
- **验证边界**：最终提交 `be31233` 的 Frontend CI SUCCESS；本地 Vue 类型检查、79/79 Vitest、生产构建均实测通过。不声称覆盖自动化 E2E 或容器实跑。

## 更新记录

- 2026-12-20：首次建档；按现行 spec、归档/合并记录、CI 与 PR #56 文件差异回填，注册 UI 仅记为进行中。
- 2026-12-20（续一）：PR #56 经复核修复（新增面板 `available/enabled` 展示与夹具）后合并 `588a725`；更新本地实测通过，登记浏览器黄金路径缺口。
- 2026-12-20（续二）：变更归档并同步现行 `registration-gate` 契约；注册 UI 移入「已交付」，记录归档/PR/CI/本地测试证据。
- 2026-12-20（续三）：#28 PR #58 合并 `fc21252`，三条行为信号错误映射测试随归档交付；#29 PR #59 合并 `4316cd5`，新增屏蔽词管理页/客户端/路由/Tab，6 条客户端测试覆盖成功与 409/400/404 服务端错误映射；最终本地 20 files/88 tests、类型检查、build 通过。真实浏览器人工黄金路径仍未执行，登记为缺口。
