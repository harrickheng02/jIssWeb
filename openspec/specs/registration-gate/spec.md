# registration-gate Specification

## Purpose
定义注册准入护栏：默认关闭的总闸、全局/单 IP 日上限（可信代理来源 IP 解析）、匿名注册状态、仅人类账号的只读注册流入面板口径，以及建号成功才计数的配额语义（V0.3 小范围开放注册）。
## Requirements
### Requirement: Registration master switch is closed by default

系统 SHALL 通过配置段 `Registration` 控制注册准入，字段至少含 `Enabled`（默认 `false`）、`DailyCap`、`PerIpDailyCap`、`TimeZoneId`。当 `Enabled` 为 `false` 时，`POST /api/auth/register` SHALL 返回 403 与错误码 `REGISTRATION_CLOSED`，SHALL NOT 创建账号、SHALL NOT 写入任何日计数、SHALL NOT 发送验证邮件。

总闸 SHALL NOT 拦截 `POST /api/auth/resend-verification`——该端点是既有未验证用户的恢复路径，保留自身的冷却与日上限约束。

#### Scenario: Closed switch rejects new registration

- **WHEN** `Registration:Enabled` 为 `false` 且请求 `POST /api/auth/register` 携带合法邮箱与强密码
- **THEN** 响应 SHALL 为 403 且错误码为 `REGISTRATION_CLOSED`
- **AND** `users` 集合 SHALL 不新增文档
- **AND** SHALL NOT 调用验证邮件发送器

#### Scenario: Invalid payload still reports precise validation error

- **WHEN** `Registration:Enabled` 为 `false` 且请求密码不满足强度要求
- **THEN** 响应 SHALL 为 400 且错误码为 `WEAK_PASSWORD`
- **AND** SHALL NOT 返回 `REGISTRATION_CLOSED`

#### Scenario: Resend path for an existing unverified account is also closed

- **WHEN** `Registration:Enabled` 为 `false` 且请求邮箱对应一个已存在但未验证的账号
- **THEN** 响应 SHALL 为 403 且错误码为 `REGISTRATION_CLOSED`
- **AND** SHALL NOT 发送验证邮件

### Requirement: Daily caps bound total and per-IP registrations

系统 SHALL 在总闸开启时施加两级日上限：全局 `DailyCap` 与单 IP `PerIpDailyCap`。上限 SHALL 按 `TimeZoneId` 的本地日期分桶，并在跨过本地零点后自动重置。任一上限达到时，`POST /api/auth/register` SHALL 返回 429 与错误码 `REGISTRATION_DAILY_CAP_REACHED`，并 SHALL 在 `Retry-After` 响应头返回距下一个本地零点的秒数。

`DailyCap` 或 `PerIpDailyCap` 为 `0` SHALL 表示该维度不限制。配置值为负数 SHALL 被规整为 `0`。`TimeZoneId` 无法解析时 SHALL 回落到 UTC，且 SHALL NOT 使注册端点失败。

客户端来源 IP SHALL 默认取连接对端地址，且 MUST NOT 默认信任 `X-Forwarded-For`。仅当 `Registration:TrustForwardedHeaders` 显式为 `true`（部署在可信反向代理之后且 User.Api 不可被外部直连）时，系统 SHALL 采用可信代理追加在最右端的 `X-Forwarded-For` 地址作为真实来源，MUST NOT 采信客户端可自行填充的左侧条目。Compose 部署 SHALL 对 User.Api 启用该受信代理解析，并 SHALL NOT 将 User.Api 端口暴露到回环以外的直连接口。

#### Scenario: Global daily cap reached

- **WHEN** 总闸开启且今日全局成功注册数已达到 `DailyCap`
- **THEN** 后续注册请求 SHALL 返回 429 与错误码 `REGISTRATION_DAILY_CAP_REACHED`
- **AND** `Retry-After` SHALL 为正整数秒

#### Scenario: Per-IP daily cap reached

- **WHEN** 总闸开启且同一 IP 今日成功注册数已达到 `PerIpDailyCap`，但全局配额仍有剩余
- **THEN** 该 IP 的注册请求 SHALL 返回 429 与错误码 `REGISTRATION_DAILY_CAP_REACHED`
- **AND** 其他 IP 的注册请求 SHALL 不受影响

#### Scenario: Zero disables the corresponding cap

- **WHEN** `DailyCap` 为 `0`
- **THEN** 系统 SHALL NOT 因全局日上限拒绝注册

#### Scenario: Counters reset at local midnight

- **WHEN** 本地日期从 `D` 跨到 `D+1`
- **THEN** 全局与各 IP 的当日计数 SHALL 归零

#### Scenario: Clients behind the trusted gateway have independent per-IP quotas

- **WHEN** `PerIpDailyCap` 为 1，两个不同真实来源 IP 的请求经同一个可信网关到达 User.Api
- **THEN** 两个来源 SHALL 分别拥有独立的单 IP 配额，第二个来源 MUST NOT 因网关地址相同而被拒绝

#### Scenario: Spoofed leftmost forwarded entries are ignored

- **WHEN** 某客户端请求携带 `X-Forwarded-For: 198.51.100.7, 203.0.113.10`，其中 `203.0.113.10` 是可信网关追加的最右端真实来源
- **THEN** 系统 SHALL 按 `203.0.113.10` 计数，MUST NOT 采信左侧可伪造的 `198.51.100.7`
- **AND** 未显式启用 `Registration:TrustForwardedHeaders` 时，系统 MUST NOT 因任意 `X-Forwarded-For` 值改变来源 IP 计数

### Requirement: Daily quota is consumed only by successful account creation

日计数 SHALL 仅在账号成功创建之后递增。请求在参数校验、总闸检查、每分钟限流、日上限预检、CAPTCHA 校验、昵称查重任一环节失败时，SHALL NOT 消耗全局或 IP 日配额。

#### Scenario: Validation failure does not consume quota

- **WHEN** 总闸开启且 `DailyCap` 尚有剩余，请求因密码强度不足被拒绝
- **THEN** 全局与 IP 的当日计数 SHALL 保持不变

#### Scenario: Duplicate nickname does not consume quota

- **WHEN** 总闸开启且请求因昵称已被占用被拒绝
- **THEN** 全局与 IP 的当日计数 SHALL 保持不变

#### Scenario: Successful creation consumes both counters

- **WHEN** 账号创建成功
- **THEN** 全局当日计数 SHALL 加 1
- **AND** 该请求来源 IP 的当日计数 SHALL 加 1

### Requirement: Anonymous registration status endpoint

系统 SHALL 提供匿名可访问的 `GET /api/auth/registration-status`，返回 `{ enabled: boolean, remainingToday: number }`。当总闸关闭时 `remainingToday` SHALL 为 `0`。响应 SHALL NOT 包含 `DailyCap`、`PerIpDailyCap` 等配置原值，SHALL NOT 包含任何用户或 IP 维度信息。当 `DailyCap` 为 `0`（不限制）时 `remainingToday` SHALL 为 `-1`，避免与「名额用尽」的 `0` 混淆。

#### Scenario: Status reflects closed switch

- **WHEN** `Registration:Enabled` 为 `false` 且未携带任何凭据
- **THEN** 响应 SHALL 为 200，`enabled` 为 `false`，`remainingToday` 为 `0`

#### Scenario: Status reflects remaining quota

- **WHEN** `Registration:Enabled` 为 `true` 且今日已成功注册 `k` 个账号
- **THEN** `remainingToday` SHALL 为 `max(DailyCap - k, 0)`

#### Scenario: Unlimited cap is distinguishable from exhausted quota

- **WHEN** `Registration:Enabled` 为 `true` 且 `DailyCap` 为 `0`
- **THEN** `remainingToday` SHALL 为 `-1`
- **AND** 前端 SHALL 将 `-1` 展示为「不限」而非「0 个名额」

#### Scenario: Status does not leak configuration

- **WHEN** 调用 `GET /api/auth/registration-status`
- **THEN** 响应体 SHALL NOT 出现 `DailyCap` 或 `PerIpDailyCap` 字段

### Requirement: Dashboard projects registration inflow read-only

运营仪表盘 SHALL 展示注册流入面板，至少含 `enabled`、`available`、`todayRegistered`（本地今日新建人类账号数）、`todayVerified`（其中已完成邮箱验证的数量）、`pendingVerification`（全库未验证人类账号数）、`dailyCap` 与 `remainingToday`。统计 SHALL 仅包含非智能体账号（排除 `IsAgentAccount=true`），且 MUST 由 Mongo 服务端计数查询完成，MUST NOT 将全量用户文档（含密码相关字段）载入 Report.Api 内存。

该面板 SHALL 由 `JIssWeb.Report.Api` 以 Mongo 只读投影实现，SHALL NOT 引用 `JIssWeb.User.Api` 程序集，SHALL NOT 发起服务间 HTTP 调用。用户库名 SHALL 由 `Mongo:UserDatabaseName` 配置提供，默认值与 `JIssWeb.User.Api` 的 `Mongo:DatabaseName` 对齐。

`enabled` SHALL 对应 `Registration:Enabled`；总闸关闭时 `remainingToday` SHALL 为 `0`，不得显示为完整容量可用。用户库缺失或投影查询失败时 `available` SHALL 为 `false` 且 `remainingToday` SHALL 为 `0`，MUST NOT 把降级零值或满配额误报为真实可用数据。`Registration:Enabled` / `DailyCap` / `TimeZoneId` 在 User.Api 与 Report.Api 间 SHALL 由同一组环境配置透传，Compose 部署 MUST 映射这些配置并映射 `Mongo__UserDatabaseName`。

#### Scenario: Dashboard reports today's inflow

- **WHEN** 用户库中存在 3 个 `CreatedAtUtc` 落在本地今日的账号，其中 2 个已验证
- **THEN** `todayRegistered` SHALL 为 3，`todayVerified` SHALL 为 2

#### Scenario: Agent accounts do not consume human registration metrics

- **WHEN** 今日新增 1 个人类未验证账号与 2 个智能体账号，且全局日上限为 5
- **THEN** `todayRegistered` SHALL 为 1、`todayVerified` SHALL 为 0、`pendingVerification` SHALL 为 1、`remainingToday` SHALL 为 4
- **AND** `available` SHALL 为 `true`

#### Scenario: Closed gate is not shown as available capacity

- **WHEN** `Registration:Enabled` 为 `false` 且今日已注册 1 个人类账号
- **THEN** 面板 SHALL 返回 `enabled=false`、`available=true`、`todayRegistered=1`、`remainingToday=0`

#### Scenario: Unavailable user projection is explicit

- **WHEN** Report.Api 没有可用的用户库投影（缺配置或查询失败）
- **THEN** 面板 SHALL 返回 `available=false` 与 `remainingToday=0`
- **AND** 前端 SHALL 展示「注册数据暂不可用」，MUST NOT 将默认零值展示为完整容量

#### Scenario: Dashboard does not require User.Api availability

- **WHEN** `JIssWeb.User.Api` 不可达
- **THEN** 仪表盘注册面板 SHALL 仍能返回数据

### Requirement: Registration page reports known global quota

注册页 SHALL 按匿名状态显示全站注册余量。未知状态 MUST NOT 视为不限或名额耗尽。实际注册结果仍由服务端决定。

#### Scenario: Positive or unlimited quota

- **WHEN** 注册开放并且接口返回正整数或 -1
- **THEN** 注册页 SHALL 分别显示当日全站剩余名额或不限，不得用名额提示遮盖具体提交错误

#### Scenario: Closed, exhausted or unavailable

- **WHEN** 注册关闭、全站名额用尽或尚未取得有效状态
- **THEN** 关闭或用尽时页面 SHALL 分别提示原因并禁用提交，未知时 MUST NOT 显示虚构的余量
