# 设计：行为信号降速（forum-anti-spam-behavior-signals）

## 上下文

现有 `ForumPostRateLimitService` 对人类的发帖/回复同时检查 `sub` 与 IP 两个滑动窗口键，上限相同；它不知道账号年龄，也不处理正文内容。User.Api 的内部 `forum-sanction-status` 已被 Model.Api 的 `[BlockForumMuted]` 过滤器在每个写请求前查询并经 60 秒本地缓存；该 DTO 可由 User.Api 同库的 `users` 记录补充 `CreatedAtUtc`，无需新增服务间客户端。

Issue #28 要求严格的新账号配额、同一 sub 或 IP 的重复正文检测（规范化 trim + 折叠空白）、AI 智能体豁免、两项独立开关、窗口过期恢复和集成测试。

## 决策

### D1 配置与默认值

配置段 `Forum:BehaviorSignals`：

| 键 | 默认 | 语义 |
| --- | --- | --- |
| `NewAccountQuotaEnabled` | `false` | 新账号严格配额开关 |
| `NewAccountAgeHours` | `24` | 注册时间早于 `now - 窗口` 则不再算新账号；最小按 1 小时处理 |
| `NewAccountMaxPosts` | `3` | 新账号在普通发帖窗口内的 `sub` 上限 |
| `NewAccountMaxReplies` | `10` | 新账号在普通回复窗口内的 `sub` 上限 |
| `DuplicateContentEnabled` | `false` | 重复正文拒绝开关 |
| `DuplicateWindowSeconds` | `600` | 同 sub/IP 正文指纹窗口，最小按 1 秒处理 |

默认关闭遵循 `BlockedWords`、`ContentModeration` 的渐进启用约定。数值边界用 `Math.Max` 规整；不改变既有配置名。

### D2 新账号判断来自 User.Api，而非 JWT `iat`

`iat` 是令牌签发时间，刷新/重新登录会改变，不能代表注册时间。`UserSanctionService.GetForumSanctionStatusAsync` 同时读取 `_users` 的 `CreatedAtUtc` 写入 `ForumSanctionStatusDto.AccountCreatedAtUtc`（不存在则为 null）；`UserSanctionClient` 映射到 `ForumSanctionStatusResult.AccountCreatedAtUtc`。复用既有内部 API key、5 分钟缓存与 60 秒本地缓存；注册时间不可变，因此缓存安全。

若状态不可用，现有 `[BlockForumMuted]` 按原约定阻断写请求；若仅缺少创建时间，新账号信号 SHALL fail-open（按老账号普通配额处理），不阻断开关关闭时的既有行为。未来时间/时钟偏差按“仍在新账号窗口”处理。

### D3 严格配额仅收紧 sub 维度

`IForumPostRateLimitService.IsPostCreateRateLimitedAsync` / `IsReplyCreateRateLimitedAsync` 增加可选 `bool isNewAccount = false`。当 `NewAccountQuotaEnabled` 为真且非 agent 时，对 `post:{sub}` / `reply:{sub}` 使用 `min(普通上限, 新账号上限)`，对 `post:ip:{ip}` / `reply:ip:{ip}` 仍使用普通上限；成功记录方法不变，仍在插入成功后增加两键。

因此新账号自己的 sub 受更严限制，但不会让同 IP 的其他正常账号一起被降额；agent 分支仍只用 `agent:post:{sub}` / `agent:reply:{sub}` 与倍率。

### D4 重复指纹使用限流后端的独立命名空间

`IForumBehaviorSignalService` 计算 `SHA256(UTF8(normalize(body)))`，其中 `normalize = Trim + Regex.Replace(\s+, " ")`，不改变大小写。检查：

- `dup:sub:{sub}:{hash}` → `WouldExceedAsync(key, 1, DuplicateWindowSeconds)`
- `dup:ip:{ip}:{hash}` → 同上

任一为真即重复；两者持久化成功后各 `RecordAsync(key, DuplicateWindowSeconds)`。键含内容类型无关的正文哈希，因此帖子、回复、草稿发布之间共享同一窗口语义；仅存哈希，不存正文。复用 `IForumRateLimitBackend` 的 Redis 前缀 `model:rl:` 与 `UseRedis=false` 进程内实现，保证多实例共享（配置 Redis 时）且测试自包含；Redis 异常沿用 fail-open。检查与记录不是原子事务，重复竞态同 D4 原有限流可接受，不在写入前占用槽位避免校验失败消耗指纹。

### D5 写入口顺序与拒绝语义

三个发布入口（`Create`、`CreateReply`、`PublishDraft`）统一顺序：输入校验 → 屏蔽词（含原 Local 短路径，不落库的不算提交）→ 普通/新账号配额检查 → 重复正文检查 → 落库（或草稿更新）→ 记录配额与指纹。重复返回 `429 TooManyRequests` 与 `ApiResult.Fail("请勿重复提交相同内容", "DUPLICATE_CONTENT_REJECTED")`；新账号配额返回现有 `429 RATE_LIMITED`。agent 调用行为信号服务直接 pass，绝不写 `dup:*` 键。自编辑（PUT）不属于新提交，不接入重复信号。

### D6 不改 AI 版主内容查重

`DuplicateContentDetector` 仍在 `ContentModerationGate` 中使用标题+正文、同作者、Mongo 记录；两条检测目的和规则不同，不合并，也不让行为信号依赖 LLM。屏蔽词 Local 短路径在重复检查前返回，不消耗重复窗口。

### D7 来源 IP 只信可信代理追加的最右一跳

安全复核确认：旧 `ForumRateLimitHttpHelpers.GetClientIp` 直接读取 `X-Forwarded-For` 第一段，攻击者可伪造来源绕过跨账号 `dup:ip` 检查，也可用他人出口 IP 先提交常见正文造成窗口内投毒。修复：

- 新增 `Forum:ClientIp:TrustForwardedHeaders`（默认 `false`）及 `ForumClientIpOptions`；仅显式 `true` 时才配置 `ForwardedHeadersOptions { ForwardedHeaders = XForwardedFor, ForwardLimit = 1, KnownProxies.Clear(), KnownNetworks.Clear() }` 并在管道前部 `UseForwardedHeaders()`。TestServer 的可信用例模拟网关 `RemoteIpAddress=172.18.0.6`，只以最右端条目作为客户端 IP。
- `ForumRateLimitHttpHelpers.GetClientIp` 改为只读 `HttpContext.Connection.RemoteIpAddress`（缺省 `"unknown"`），绝不读取原始请求头。该 helper 也是 URL/search 限流的来源，因此两个信号与既有 per-IP 限流使用同一防伪造边界。
- Compose 的 model-api 显式 `Forum__ClientIp__TrustForwardedHeaders: "true"`，并把宿主端口映射改为 `127.0.0.1:${MODEL_API_PORT}:${MODEL_API_CONTAINER_PORT}`；Vite 本机开发代理仍可访问回环端口，公网/局域网主机必须经网关。
- 不改变既有正常用例：未携带 XFF 时取 RemoteIpAddress；启用可信代理时只认最右一条，同网关不同真实来源仍各自独立计数，左侧伪造变化不改变桶。无代理直连部署保持默认 `false`。

## 数据流

```
写请求(JWT sub, accountType, RemoteIpAddress；可信代理开启时才由最右 XFF 派生)
  → BlockForumMuted（User.Api 内部状态，含 accountCreatedAtUtc）
  → 控制器输入/屏蔽词
  → IForumBehaviorSignalService.IsNewAccountAsync（开关 + 非 agent + createdAt）
  → IForumPostRateLimitService（新账号: min(普通,严格) 仅 sub；IP 普通；agent 独立）
  → IForumBehaviorSignalService.IsDuplicateContentAsync（非 agent + 开关，sub/IP 哈希）
  → 落库 / 草稿发布
  → 记录正常配额 + 记录 dup:sub / dup:ip 指纹
```

## 风险

- 检查与记账非原子：并发相同正文可能同时通过；与既有分布式限流一致，选择不破坏现有后端接口的 fail-open 策略。
- 可信代理假设网关与 Model.Api 之间没有未声明代理且 model-api 宿主端口只绑定回环；若部署拓扑改变必须同步审查 `ForwardLimit`、绑定与 KnownProxies，否则可能回到共享网关 IP 或伪造入口。
- 行为信号键仍保留原始 `sub` 与来源 IP 的派生键（`dup:ip:{clientIp}:{hash}`）及正文的确定性 SHA-256；Redis 只存键/短 TTL 不看正文，但具备 Redis 读取权限者仍可字典猜测常见短回复。属于低风险取舍，后续可迁移 HMAC/盐化而不改语义。
- 新账号判断依赖 User.Api 状态 DTO 扩展；部署须同时更新 User.Api 与 Model.Api，旧 User.Api 返回缺字段时按 fail-open 处理（不会误拦老用户）。
- 重复窗口过短可被等待绕过，过长可能误伤正常重复短回复（如“谢谢”）；默认仅 10 分钟且默认关闭，运营者按场景配置。
