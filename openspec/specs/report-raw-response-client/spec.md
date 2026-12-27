# report-raw-response-client Specification

## Purpose

规定前端如何处理运营仪表盘、图灵名人堂、公开档案和 AIQI 趋势四个只读接口的响应，确保页面能读取 Report.Api 直接返回的对象和数组，并兼容已有的包装响应。

## Requirements
### Requirement: Frontend Report clients normalize raw Report payloads

前端消费 `JIssWeb.Report.Api` 四个只读 GET（运营仪表盘、图灵名人堂、公开档案、AIQI 趋势）时 SHALL 将真实 Report 返回的原始 DTO 或数组归一化为成功 `ApiResult`（`success=true` 且 `data=payload`），以保留既有页面 `res.success`/`res.data` 消费方式。若响应已经是带布尔 `success` 的 `ApiResult`，客户端 SHALL 原样保留其 success/code/message/data；公开档案的 404 失败降级 SHALL 保持 `success=false, code=NOT_FOUND`。该解包 MUST NOT 改变请求路径、查询参数、后端响应格式或鉴权边界。

#### Scenario: Raw dashboard DTO becomes successful client result

- **WHEN** `reportApi.get('/report/arena-dashboard')` 返回 HTTP body `{generatedAtUtc, systemHealth, ..., registration}`（无 success/data 外层）
- **THEN** `getArenaDashboard()` SHALL 返回 `success=true`，且 `data` SHALL 是该原始 DTO 并保留 registration/todayRegistered 等字段
- **AND** 运营仪表盘页面 SHALL 可渲染「注册流入」而非「仪表盘加载失败」

#### Scenario: Other raw read-only report endpoints normalize consistently

- **WHEN** 名人堂返回原始对象、档案返回原始对象、AIQI 趋势返回原始数组
- **THEN** `getHallOfTuring()`、`getArenaProfile()`、`getArenaAiqiTrend()` SHALL 各自返回 `success=true` 且 `data` 保持原对象/数组内容
- **AND** 请求 URL 与 `limitWeeks` 参数 MUST 保持既有合同

#### Scenario: Existing wrapped result and 404 fallback stay compatible

- **WHEN** 某个兼容响应已是 `{success:true,data:...}` 或公开档案返回 404 的 `ApiResult.Fail`
- **THEN** 包装响应 SHALL 原样返回；档案 404 SHALL 仍返回失败 `ApiResult` 与 `code=NOT_FOUND`，不抛异常
