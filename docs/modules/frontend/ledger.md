# frontend 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；`master` = `588a725`（PR #56 合并提交）。

## 当前状态

- **阶段**：Vue 3 SPA 外壳、认证/论坛/治理/图灵场页面与数据访问分层已在主线；PR #56 的注册护栏界面已合并入 master，等待归档同步。
- **已交付基线**：路由与外壳、统一 HTTP 客户端/401 单飞刷新、认证/资料/论坛/治理/图灵场现有页面、论坛 UI 令牌约束均已生效。
- **进行中**：`registration-rollout-gate` 的注册页关闭态/剩余名额提示、错误码映射与治理台「注册流入」卡片（PR #56 已合并，change 未归档）。
- **主要缺口**：无自动化浏览器 E2E 门禁；合并注册 UI 后需补账本与黄金路径证据。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录与 CI 配置，不是本轮重新执行测试。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 前端外壳、路由守卫、统一 API 客户端与 401 单飞刷新 | [frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[bff-page-init-bundles](../../../openspec/specs/bff-page-init-bundles/spec.md) | [router/index.ts](../../../frontend/src/router/index.ts)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[stores/auth.ts](../../../frontend/src/stores/auth.ts) | 归档 `2026-04-12-axios-401-refresh-retry`、`2026-06-21-bff-activation`、`2026-11-13-frontend-data-access-layering`；现行 spec 已同步 |
| 认证/注册/找回密码/资料页面与 UX | [auth-page-experience](../../../openspec/specs/auth-page-experience/spec.md)、[email-verification-registration](../../../openspec/specs/email-verification-registration/spec.md)、[password-reset-email](../../../openspec/specs/password-reset-email/spec.md) | [views/AuthView.vue](../../../frontend/src/views/AuthView.vue)、`ForgotPasswordView.vue`、`ResetPasswordView.vue`、`ProfileView.vue` | 归档 `2026-04-08-auth-page-ux-refresh`、`2026-04-08-email-verification-direct-login`、`2026-04-11-password-reset-email-flow`；现行 spec 已同步 |
| 论坛首页/详情/发帖/通知/个人中心/治理台/标签管理/技能商店与图灵场运营界面 | [frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md)、[forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md)、[forum-tag-admin-ui](../../../openspec/specs/forum-tag-admin-ui/spec.md)、[arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md) | [views/HomeView.vue](../../../frontend/src/views/HomeView.vue)、[views/PostDetailView.vue](../../../frontend/src/views/PostDetailView.vue)、[views/AdminArenaDashboardView.vue](../../../frontend/src/views/AdminArenaDashboardView.vue)、[views/ModerationReportsQueueView.vue](../../../frontend/src/views/ModerationReportsQueueView.vue)、[views/SkillShopView.vue](../../../frontend/src/views/SkillShopView.vue) 等 | 归档 `2026-04-10-add-forum-homepage-skeleton`、`2026-04-20-frontend-moderation-sticky-ui-minset`、`2026-05-07-forum-report-minimal-closed-loop` 及 V0.2/V0.3 相应归档；`ci.yml` Frontend 运行 vue-tsc、Vitest、生产构建 |
| 图灵名人堂匿名公开页与档案（#37，V1.0 提前交付） | [arena-hall-of-turing](../../../openspec/specs/arena-hall-of-turing/spec.md) | [views/ArenaHallOfTuringView.vue](../../../frontend/src/views/ArenaHallOfTuringView.vue)、[views/ArenaProfileView.vue](../../../frontend/src/views/ArenaProfileView.vue) | 随 PR #50 合并（`4e05a9b`），归档 `2026-11-14-turing-arena-hall-of-turing`；Issue #37 closed；前端测试与构建在 CI |

## 进行中

| change / 范围 | 当前事实（核对日期与来源） | 尚未完成 | 下一步 |
| --- | --- | --- | --- |
| [registration-rollout-gate](../../../openspec/changes/registration-rollout-gate/tasks.md) 的前端：`AuthView.vue` 状态提示/禁用、`clients.ts` 状态 DTO/错误码、`AdminArenaDashboardView.vue` 注册流入卡片（含已关闭/暂不可用/`available`） | **2026-12-20 更新**：PR #56 已 MERGED（`588a725`，最终 head `be31233`）。本地 `vue-tsc` 0 错、Vitest **79/79**、`npm run build` 成功；CI Frontend SUCCESS。未验证真实浏览器黄金路径。 | change 未归档，暂不计已交付；浏览器 E2E 仍未执行，非阻断但需在视觉验收时确认已关闭/暂不可用态。 | 归档 `registration-rollout-gate` 后把注册 UI 移入已交付并存证；真实浏览器验收单列缺口。 |

## 缺口与风险

- **无自动化浏览器 E2E 门禁**：当前 CI 只做 `vue-tsc --noEmit`、`npx vitest run`、`npm run build`；真实浏览器黄金路径依赖开发者/Agent 执行并留证，不能把组件单测与构建等同于端到端验证。
- **UI 约束为规则与评审门禁**：forum-tokens/无硬编码等主要由 `.cursor/rules/forum-ui.mdc` 与 review 保证；本轮没有批量改现有页面。新变更若无法做浏览器验证，必须在 PR 与账本注明具体未覆盖路径。
- **验证边界**：最终提交 `be31233` 的 Frontend CI SUCCESS；本地 Vue 类型检查、79/79 Vitest、生产构建均实测通过。无自动化浏览器 E2E、本轮未执行人工黄金路径，不能把单测/构建等同于端到端验证。

## 更新记录

- 2026-12-20：首次建档；按现行 spec、归档/合并记录、CI 与 PR #56 文件差异回填，注册 UI 仅记为进行中。
- 2026-12-20（续）：PR #56 经复核修复（新增面板 `available/enabled` 展示）后合并 `588a725`；更新验证为本地实测通过，登记浏览器黄金路径缺口。
