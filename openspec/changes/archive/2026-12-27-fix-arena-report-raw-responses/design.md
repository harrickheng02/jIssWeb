# 设计：Report 只读客户端响应归一化

## 上下文与根因

`Report.Api`：
- `GET /api/report/arena-dashboard` → `Ok(ArenaDashboardViewModel)` 原始 DTO；
- `GET /api/report/arena/hall-of-turing` → 原始 `HallOfTuringViewModel`；
- `GET /api/report/arena/profile/{personaId}` → 原始 `ArenaProfileViewModel`，仅 404 为 `ApiResult.Fail`；
- `GET /api/report/arena/aiqi-trend` → 原始数组。

`frontend/src/api/clients.ts` 中四个函数使用 `reportApi.get<ApiResult<T>>` 并直接 `return data`。真实 HTTP 200 的 `data.success` 为 `undefined`，`AdminArenaDashboardView.load()` 设置 `error='仪表盘加载失败'`；其余三个只读页面同样会无数据。现有测试 helper `ok(payload)` 人为 mock `{data:{success:true,data:payload}}`，导致单元测试全绿但真实浏览器失败。

## 决策

- 新增内部 `normalizeReportResponse<T>(payload: T | ApiResult<T>): ApiResult<T>`：
  - 当 `payload` 为对象且具有布尔 `success`（`ApiResult` 判别字段）时原样返回（保留 error code/message/data）；
  - 否则（原始 DTO 或数组）返回 `{success:true, data:payload}`。
- 四个 Report GET 客户端改为接收 `T | ApiResult<T>` 并经过 helper；不改变请求路径、参数、默认值、404 catch 分支或返回类型。
- 不修改后端返回格式：后端现有现行规范与真实响应均明确为原始 DTO。也不批量改变其他网关端点（它们真实返回 `ApiResult`）。
- 测试策略：主路径 mock 原始 DTO/数组并断言归一化 `success:true/data`；增加已包装响应兼容断言；保留 404 测试；真实 Chrome 作为端到端补充而非替代自动化回归。
- 交付流程：这是存量缺陷修复，按 WORKFLOW 紧急 bug 路径建 change（无 GitHub Issue，可后补），同样补回归、账本、PR/CI/归档。
