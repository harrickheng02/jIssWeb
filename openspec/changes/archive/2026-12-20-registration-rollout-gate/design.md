# 设计：注册护栏

## 上下文

`AuthController.Register` 当前顺序：邮箱/密码校验 → 密码强度 → 每分钟限流（邮箱 + IP）→ CAPTCHA → 资料解析与昵称查重 → 已存在账号分支（重发验证邮件）→ 建号 → 发信。

限流实现 `IsRateLimitedAsync(bucket, email, limitPerMinute)` 对邮箱哈希与 IP 哈希各做一次 `IsRateLimitedWindowAsync`（Redis `INCR` + `KeyExpire`，窗口 1 分钟）。既有日级限流先例是 `GetResendDailyLimitKey(email)` + `ResendPerDayLimit`，窗口 `TimeSpan.FromDays(1)`。

## 决策

### D1 总闸默认关闭，且拦截重发分支

`Registration:Enabled` 默认 `false`。关闭时 `POST /auth/register` 在**参数校验之后、限流之前**返回 `403 REGISTRATION_CLOSED`。

放在参数校验之后是为了让非法请求仍然得到 `INVALID_INPUT` / `WEAK_PASSWORD` 这类精确错误，而不是被总闸掩盖——调试与前端提示都更准确。

**重发分支一并拦截**：若只拦新建、放行「已存在未验证账号」的重发，该分支就成为一条不需要总闸许可的发信通道，可被用于对既有邮箱做验证邮件轰炸。既有未验证用户的恢复路径是独立的 `POST /auth/resend-verification`（有自己的冷却与日上限），不受总闸影响。

### D2 日上限按本地日期分桶，时区显式配置

计数 key 形如 `register:day:global:{yyyy-MM-dd}` 与 `register:day:ip:{sha256(ip)}:{yyyy-MM-dd}`，TTL 设为「到下一个本地零点的秒数」。

**不用服务器本地时间**：容器默认 UTC，「今天」的分界会落在北京时间早上 8 点，运营者看到的「今日注册数」会在上午突然归零。改为 `Registration:TimeZoneId`（默认 `Asia/Shanghai`），与 `ArenaReveal:TimeZoneId` 同一套显式时区策略。时区 ID 非法时回落到 UTC 并记 warning，不让注册端点因为一个配置笔误而 500。

### D3 只在建号成功后计数，IP 计数同样延后

全局与 IP 计数都在账号**成功写入之后**递增。

若在入口计数，任何一次失败尝试（密码强度不足、昵称重复、CAPTCHA 失败）都会吃掉配额。小范围开放时日上限可能只有几十，几次失败就足以让运营者看到「上限用尽」却一个号都没建成——这是最容易被误判为故障的失效模式。

代价：`remainingToday` 的语义是「还能成功建几个」，而不是「还能尝试几次」。这正是运营者关心的口径。

### D4 预检与计数分离，接受有界竞态

流程拆成两步：入口处**读**计数做预检（超限即 429），建号成功后**写**计数。

并发请求可能同时通过预检，导致实际注册数略微超过 `DailyCap`，超出量不超过并发数。要做到严格不超限需要 Lua 脚本或分布式锁，为一个默认关闭、小范围开放的开关引入这类复杂度不值得。**明确接受该竞态并在此记录**，避免后续被当成 bug 反复调查。

### D5 状态端点匿名且只暴露必要信息

`GET /auth/registration-status` → `{ enabled: bool, remainingToday: int }`。

- 匿名可访问：注册页在未登录状态就要渲染该状态
- `remainingToday` 在总闸关闭时返回 0，不返回上限本身，避免把运营参数暴露给外部
- 不返回 IP 维度的剩余量（那会把 IP 计数变成可探测的侧信道）

### D6 Report.Api 通过 Mongo 投影读取用户库，不引服务间依赖

Report.Api 的既有边界是「只读投影、不引用其他服务程序集、无 HttpClient」。为注册指标引入 `IUserServiceClient` 会破坏这条边界，还会把仪表盘可用性绑到 User.Api 上。

改为新增 `Mongo:UserDatabaseName`（默认 `jissweb_user`），只读投影 `users` 的 `CreatedAtUtc` / `EmailVerifiedAtUtc` / `IsAgentAccount`。与它读 `jissweb_model` 同构。

指标口径：
- `todayRegistered`：`CreatedAtUtc` 落在本地今日的**非智能体**账号数
- `todayVerified`：其中 `EmailVerifiedAtUtc` 非空的数量
- `pendingVerification`：全库 `EmailVerifiedAtUtc` 为空且非智能体的账号数（不限于今日，用于发现「注册了但从不验证」的异常）
- `enabled`：对应 `Registration:Enabled`；关闭时 `remainingToday` 固定 0，不把关闭态误报为还有 50 个名额
- `available`：用户库投影是否成功；缺库或查询异常时为 false（前端展示「注册数据暂不可用」），余量保持 0，不用零值/默认容量伪装完整数据
- `remainingToday`：总闸开启且 `DailyCap > 0` 时为 `max(DailyCap - todayRegistered, 0)`，`DailyCap = 0` 时为 `-1`（不限）

`DailyCap` 与 `remainingToday` 一并返回，供前端画水位条。指标查询必须用 Mongo 服务端 `CountDocumentsAsync`（人类账号基础过滤 + 今日/已验证/未验证条件）完成，**不得** `Find(Empty).ToListAsync()` 把含密码哈希的全量用户文档载入 Report.Api 内存。`IsAgentAccount=true` 的账号由内部 Agent 协议创建、不经过注册总闸，不能计入人类注册流入或消耗人类名额。Report.Api 的 `Registration:Enabled/DailyCap/TimeZoneId` 与 User.Api 同组配置透传（Compose 用同一组 `REGISTRATION_*`），`Mongo:UserDatabaseName` 也在 Compose 显式映射。

### D7 配置集中在 `Registration` 段，不与 `EmailVerification` 混放

`EmailVerification:RegisterPerMinuteLimit` 已有，但语义是「发信频率」；`Registration` 段承载的是「是否允许进人」。两者失效时的处置动作不同（一个调限流，一个关总闸），混在一起会让运营者在紧急时找错开关。

```
Registration:
  Enabled: false
  DailyCap: 50
  PerIpDailyCap: 3
  TimeZoneId: Asia/Shanghai
```

`PostConfigure` 兜底：`DailyCap < 0` → 0（0 表示不限制，与 `DailyLlmCallCap` 语义一致）；`PerIpDailyCap < 0` → 0；空时区 → `Asia/Shanghai`。

### D8 单向可信代理解析真实客户端 IP，避免单 IP 配额坍缩

初版 `GetClientIp()` 只读 `HttpContext.Connection.RemoteIpAddress`。Compose/网关部署中 User.Api 看到的对端是 YARP 网关容器，所有用户共享同一 IP，`PerIpDailyCap=3` 会变成全站每天 3 人。修复：

- `Registration:TrustForwardedHeaders` 默认 `false`。此时不注册 ForwardedHeaders 中间件、不信任任何客户端自带的 `X-Forwarded-For`。
- 仅显式启用时（Compose 设 `Registration__TrustForwardedHeaders=true`），使用 ASP.NET Core `ForwardedHeadersMiddleware`，只处理 `X-Forwarded-For`、`ForwardLimit=1`，取可信网关追加在**最右端**的真实客户端 IP；左侧客户端可伪造条目被忽略。
- 防伪造前提：Compose 把 `user-api` 的宿主端口仅绑定 `127.0.0.1`，外部无法绕过网关直连 User.Api；网关容器内部仍经服务名访问。只有部署能保证「入口必经可信代理且 User.Api 不可外部直连」时才可开启，否则保持 false。
- 端到端回归测试通过 `IStartupFilter` 设置测试连接对端 IP 模拟网关：同一网关、不同最右端转发 IP 各自享有独立配额；最右端相同而左侧不同的伪造请求仍被同一配额拦截。

### D9 Compose 显式映射注册配置，且失败/关闭口径与准入一致

Compose 的 `user-api` 与 `report-api` 都从根 `.env` 的 `REGISTRATION_ENABLED=false`（默认）、`REGISTRATION_DAILY_CAP=50`、`REGISTRATION_PER_IP_DAILY_CAP=3`、`REGISTRATION_TIME_ZONE_ID=Asia/Shanghai` 映射 `Registration__*`；Report 另显式映射 `Mongo__UserDatabaseName=jissweb_user`。`appsettings.Local.example.json` 的 `Enabled` 改为 false，以免按模板复制即默认开闸。建号成功后立即记账（在 profile upsert 之前）缩小「账号已建但未计配额」的窗口；若 Mongo 已写入后 Redis 记账失败，仍可能少计，作为已知残余风险记录，不宣称为跨存储原子事务。

## 数据流

```
POST /auth/register
  ├─ 参数校验（INVALID_INPUT / WEAK_PASSWORD）
  ├─ 总闸检查 ──关闭──> 403 REGISTRATION_CLOSED
  ├─ 每分钟限流（邮箱 + IP）──超限──> 429 RATE_LIMITED
  ├─ 日上限预检（全局 + IP）──超限──> 429 REGISTRATION_DAILY_CAP_REACHED + Retry-After
  ├─ CAPTCHA
  ├─ 昵称查重 / 已存在分支 ──已存在──> 409 EMAIL_EXISTS 或 VERIFICATION_EMAIL_SENT
  ├─ 建号 + 发信
  └─ 递增日计数（全局 + IP）
```

## 风险

| 风险 | 处置 |
| --- | --- |
| 升级后注册默认停止，运营者以为故障 | 发布说明明确提示；状态端点与前端未开放态给出清晰文案 |
| 并发导致轻微超限 | D4 已记录为可接受 |
| 代理后共享网关 IP 导致单 IP 配额坍缩 | D8：默认不信任 XFF；Compose 显式启用可信 ForwardedHeaders，仅取最右一跳，且 user-api 宿主端口仅绑定回环 |
| 仪表盘统计把智能体算作注册或把关闭态/降级态显示为有剩余名额 | D6/D9：Mongo 服务端仅计数人类账号，关闭态余量 0，投影失败 `available=false` 并展示不可用；Compose 两侧同源配置 |
| 建号成功但 profile 或 Redis 失败造成配额少计 | 建号后立即尝试记账缩小窗口；Redis/Mongo 非原子，剩余为已知残余风险，后续才可用 outbox/Lua 消除 |
| 时区配置错误导致日界漂移 | 非法 ID 回落 UTC + warning 日志 |
| 用户库名与 User.Api 不一致 | `Mongo:UserDatabaseName` 默认值与 User.Api `Mongo:DatabaseName` 对齐，并在 `appsettings.Local.example.json` 注明 |
