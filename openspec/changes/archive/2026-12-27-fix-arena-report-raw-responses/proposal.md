# 修复前端消费 Report 原始只读响应

## Why

2026-12-20 在真实 Chrome 中执行注册护栏与运营仪表盘黄金路径时，浏览器登录管理员后 `/admin/arena-dashboard` 实际显示「仪表盘加载失败」。Report.Api 的 `AdminArenaDashboardController`（以及 `ArenaHallOfTuringController`）按现行规范返回原始 DTO / 原始数组，HTTP 200 响应并无 `ApiResult` 外层；前端四个只读 Report 客户端却把响应声明为 `ApiResult<T>` 并原样返回，页面检查 `res.success` 永远为假。既有 Vitest mock 了错误的 `{ success: true, data: ... }` 外层，锁定了与真实 Report 响应不一致的假设。这是已交付 V0.3 与图灵名人堂只读页面的存量契约缺陷，不是 #28/#29 新引入行为。

## What Changes

- 前端 `clients.ts` 增加统一的 Report 响应兼容解包：
  - 原始 DTO/数组 → `{ success: true, data: payload }`；
  - 已是 `{ success: boolean, ... }` 的 `ApiResult`（例如 404 失败包装或兼容代理）→ 原样保留；
  - 不改后端任何响应形状、不改路由、不改鉴权、不改 404 抛错降级。
- `getArenaDashboard`、`getHallOfTuring`、`getArenaProfile`、`getArenaAiqiTrend` 四个只读 Report 客户端统一使用解包。写入 API、BFF 与其余网关接口不受影响。
- 重写两份现有前端契约测试 mock 为真实原始响应，并补一层“旧 ApiResult 包装仍兼容”的回归；随后用真实 Chrome + 真实 Report.Api 容器重新验收运营仪表盘注册流入卡，确认显示今日注册 1 / 剩余名额 3。

## 影响

- **frontend**：仅 API 边界响应归一化与测试，无 UI 结构/CSS 变化。
- **reporting / turing-arena / identity**：恢复既有已交付只读页面正常请求；不修改后端与数据。
- **兼容性**：由于真实 Report 均返回原始 DTO，正常页面由失败恢复；如某些测试/代理仍返回 `ApiResult` 包装则保持兼容。
