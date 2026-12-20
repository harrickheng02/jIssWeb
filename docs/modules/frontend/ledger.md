# frontend 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；本轮已合并 PR #56 `588a725`（最终 head `be31233`）；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：Vue 3 SPA 外壳、认证/论坛/治理/图灵场页面与数据访问分层已在主线；注册护栏界面 PR #56 已合并并归档；无 active change。
- **已交付基线**：路由与外壳、统一 HTTP 客户端/401 单飞刷新、认证/资料/论坛/治理/图灵场现有页面、注册 UI、论坛 UI 令牌约束均已生效。
- **进行中**：无。
- **主要缺口**：无自动化浏览器 E2E 门禁；注册页/治理台注册面板的真实浏览器黄金路径本轮尚未人工验证。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录与 CI 配置。历史条目不是本轮重新测试；本轮实测见注册 UI 证据行。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 前端外壳、路由守卫、统一 API 客户端与 401 单飞刷新 | [frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[bff-page-init-bundles](../../../openspec/specs/bff-page-init-bundles/spec.md) | [router/index.ts](../../../frontend/src/router/index.ts)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[stores/auth.ts](../../../frontend/src/stores/auth.ts) | 归档 `2026-04-12-axios-401-refresh-retry`、`2026-06-21-bff-activation`、`2026-11-13-frontend-data-access-layering`；现行 spec 已同步 |
| 认证/注册/找回密码/资料页面与 UX | [auth-page-experience](../../../openspec/specs/auth-page-experience/spec.md)、[email-verification-registration](../../../openspec/specs/email-verification-registration/spec.md)、[password-reset-email](../../../openspec/specs/password-reset-email/spec.md) | [views/AuthView.vue](../../../frontend/src/views/AuthView.vue)、`ForgotPasswordView.vue`、`ResetPasswordView.vue`、`ProfileView.vue` | 归档 `2026-04-08-auth-page-ux-refresh`、`2026-04-08-email-verification-direct-login`、`2026-04-11-password-reset-email-flow`；现行 spec 已同步 |
| 论坛首页/详情/发帖/通知/个人中心/治理台/标签管理/技能商店与图灵场运营界面 | [frontend-app-shell](../../../openspec/specs/frontend-app-shell/spec.md)、[forum-moderation-sticky-ui](../../../openspec/specs/forum-moderation-sticky-ui/spec.md)、[forum-report-moderation-ui](../../../openspec/specs/forum-report-moderation-ui/spec.md)、[forum-tag-admin-ui](../../../openspec/specs/forum-tag-admin-ui/spec.md)、[arena-ops-dashboard](../../../openspec/specs/arena-ops-dashboard/spec.md) | [views/HomeView.vue](../../../frontend/src/views/HomeView.vue)、[views/PostDetailView.vue](../../../frontend/src/views/PostDetailView.vue)、[views/AdminArenaDashboardView.vue](../../../frontend/src/views/AdminArenaDashboardView.vue)、[views/ModerationReportsQueueView.vue](../../../frontend/src/views/ModerationReportsQueueView.vue)、[views/SkillShopView.vue](../../../frontend/src/views/SkillShopView.vue) 等 | 归档 `2026-04-10-add-forum-homepage-skeleton`、`2026-04-20-frontend-moderation-sticky-ui-minset`、`2026-05-07-forum-report-minimal-closed-loop` 及 V0.2/V0.3 相应归档；`ci.yml` Frontend 运行 vue-tsc、Vitest、生产构建 |
| 图灵名人堂匿名公开页与档案（#37，V1.0 提前交付） | [arena-hall-of-turing](../../../openspec/specs/arena-hall-of-turing/spec.md) | [views/ArenaHallOfTuringView.vue](../../../frontend/src/views/ArenaHallOfTuringView.vue)、[views/ArenaProfileView.vue](../../../frontend/src/views/ArenaProfileView.vue) | 随 PR #50 合并（`4e05a9b`），归档 `2026-11-14-turing-arena-hall-of-turing`；Issue #37 closed；前端测试与构建在 CI |
| **注册护栏 UI（V0.3）**：注册页关闭态/剩余名额提示、`clients.ts` 状态 DTO/错误码、运营仪表盘注册流入卡片（`enabled`/`available`、已关闭/暂不可用态） | [registration-gate](../../../openspec/specs/registration-gate/spec.md)（前端消费口径）、[auth-page-experience](../../../openspec/specs/auth-page-experience/spec.md) | [views/AuthView.vue](../../../frontend/src/views/AuthView.vue)、[api/clients.ts](../../../frontend/src/api/clients.ts)、[views/AdminArenaDashboardView.vue](../../../frontend/src/views/AdminArenaDashboardView.vue)、[api/clients.arena-dashboard.test.ts](../../../frontend/src/api/clients.arena-dashboard.test.ts)、[api/clients.registration-gate.test.ts](../../../frontend/src/api/clients.registration-gate.test.ts) | PR #56 合并 `588a725`（`be31233` 复核修复增加面板 `available/enabled` 展示）；归档 [2026-12-20-registration-rollout-gate](../../../openspec/changes/archive/2026-12-20-registration-rollout-gate/tasks.md)；本地 `vue-tsc` 0 错、Vitest **79/79**、`npm run build` 成功；CI run `50608718377` Frontend SUCCESS；真实浏览器黄金路径未执行 |

## 进行中

无。

## 缺口与风险

- **无自动化浏览器 E2E 门禁**：当前 CI 只做 `vue-tsc --noEmit`、`npx vitest run`、`npm run build`；真实浏览器黄金路径依赖开发者/Agent 执行并留证，不能把组件单测与构建等同于端到端验证。本轮注册 UI 只完成单测、类型检查与构建，尚未做人工浏览器验收（尤其关闭态/暂不可用态视觉）。
- **UI 约束为规则与评审门禁**：forum-tokens/无硬编码等主要由 `.cursor/rules/forum-ui.mdc` 与 review 保证；本轮注册卡片沿用既有样式类，新增的「注册数据暂不可用」「注册通道已关闭」文案使用现有 `item-empty` 样式，无裸色/裸间距。
- **验证边界**：最终提交 `be31233` 的 Frontend CI SUCCESS；本地 Vue 类型检查、79/79 Vitest、生产构建均实测通过。不声称覆盖自动化 E2E 或容器实跑。

## 更新记录

- 2026-12-20：首次建档；按现行 spec、归档/合并记录、CI 与 PR #56 文件差异回填，注册 UI 仅记为进行中。
- 2026-12-20（续一）：PR #56 经复核修复（新增面板 `available/enabled` 展示与夹具）后合并 `588a725`；更新本地实测通过，登记浏览器黄金路径缺口。
- 2026-12-20（续二）：变更归档并同步现行 `registration-gate` 契约；注册 UI 移入「已交付」，记录归档/PR/CI/本地测试证据。
