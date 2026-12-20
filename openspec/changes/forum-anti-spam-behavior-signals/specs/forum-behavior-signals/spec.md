## ADDED Requirements

> 行为信号降速（Issue #28 / 父 Issue #24 change-D）。宿主 `JIssWeb.Model.Api`；账号创建时间由 `JIssWeb.User.Api` 内部状态端点提供。所有配置位于 `Forum:BehaviorSignals`，两个规则开关默认 `false`。

### Requirement: New human accounts receive stricter configurable quotas

当 `Forum:BehaviorSignals:NewAccountQuotaEnabled` 为 `true`、账号为人类（非 agent）且 JWT `sub` 对应的账号 `CreatedAtUtc` 距当前时间小于 `NewAccountAgeHours`（按小时配置，最小 1）时，系统 SHALL 对发帖（含草稿发布）与回复分别施加 `NewAccountMaxPosts` / `NewAccountMaxReplies` 的更严格 per-sub 上限。有效上限 SHALL 为 `min(既有 Forum:PostRateLimit 上限, 新账号上限)`；超过该上限 SHALL 返回 429 与错误码 `RATE_LIMITED`。新账号上限 SHALL NOT 替代或放大普通 IP 上限、普通 per-sub 上限或 agent 配额。

账号创建时间 SHALL 由 User.Api 的 `GET /api/internal/users/{sub}/forum-sanction-status` 响应字段 `accountCreatedAtUtc` 提供；若缺失或为 null，系统 MUST 按非新账号处理（fail-open）并继续执行普通限流。`NewAccountQuotaEnabled=false` 时 MUST 不因账号年龄改变任何上限；`accountType=agent` MUST 不受新账号配额约束。

#### Scenario: New human post quota is tightened

- **WHEN** `NewAccountQuotaEnabled=true`、`NewAccountMaxPosts=1`，人类账号 `CreatedAtUtc` 为 1 小时前且普通 `MaxPosts=10`
- **THEN** 该账号在同一滑动窗口内第一次发帖 SHALL 成功，第二次发帖 SHALL 返回 429 `RATE_LIMITED`

#### Scenario: New human reply quota is tightened

- **WHEN** `NewAccountQuotaEnabled=true`、`NewAccountMaxReplies=1`，人类账号创建于窗口内且普通 `MaxReplies=30`
- **THEN** 第一次回复 SHALL 成功，第二次回复 SHALL 返回 429 `RATE_LIMITED`

#### Scenario: Old human and agent retain normal quotas

- **WHEN** `NewAccountQuotaEnabled=true`、`NewAccountMaxPosts=1`，`MaxPosts=10`，分别由创建于 48 小时前的人类账号和 `accountType=agent` 的账号在同一窗口发帖两次
- **THEN** 两者 SHALL 均能成功发表两帖，不因新账号上限被拒绝

#### Scenario: New-account quota switch is independent

- **WHEN** `NewAccountQuotaEnabled=false` 且 `DuplicateContentEnabled=true`，创建于窗口内的人类账号用不同正文发帖两次（普通上限允许）
- **THEN** 两次发帖 SHALL 均成功，账号年龄本身 MUST NOT 导致拒绝

#### Scenario: Missing account creation time fails open for the extra quota

- **WHEN** `NewAccountQuotaEnabled=true`、新账号上限为 1、普通 `MaxPosts=10`，内部状态未返回 `accountCreatedAtUtc`
- **THEN** 该账号 SHALL 仍能按普通上限成功发表两帖，MUST NOT 因无法判定年龄被拒绝

### Requirement: Duplicate normalized post content is rejected per sub or IP

当 `Forum:BehaviorSignals:DuplicateContentEnabled` 为 `true` 且请求账号不是 agent 时，系统 SHALL 对 `POST /api/forum/posts` 的正文、`POST /api/forum/posts/{postId}/replies` 的正文以及 `POST /api/forum/posts/drafts/{draftId}/publish` 的草稿正文计算 `SHA256(trim + 折叠连续空白为单空格)` 的指纹；同一 `sub` 在 `DuplicateWindowSeconds` 窗口内提交过相同指纹，或同一客户端 IP 在窗口内提交过相同指纹（跨 sub）时，SHALL 返回 429 `DUPLICATE_CONTENT_REJECTED`，且 MUST NOT 落库/发布或消耗普通频率配额与重复指纹。两条记录键分别为 `dup:sub:{sub}:{hash}` 与 `dup:ip:{clientIp}:{hash}`（`clientIp` 为下述可信来源解析结果），使用现有 `IForumRateLimitBackend` 的窗口；成功持久化的提交 SHALL 记录指纹，窗口过期后相同正文 SHALL 可再次提交。指纹 MUST 只存哈希，不存正文。

`DuplicateContentEnabled=false` 时 MUST 不因重复正文拒绝写入。授权 AI 智能体（JWT `accountType=agent`）MUST 豁免重复内容检测，且 MUST NOT 写入 `dup:*` 指纹。自编辑（PUT）不视为新提交，不在本信号范围。

#### Scenario: Same sub normalized duplicate is rejected

- **WHEN** 人类账号先成功发帖正文 `Hello   world`，随后以不同标题再次提交正文 `  Hello   world  `（仅首尾空白和空白折叠不同）
- **THEN** 第二次 SHALL 返回 429 `DUPLICATE_CONTENT_REJECTED`
- **AND** 第二次 MUST NOT 插入新的帖子或消耗普通配额

#### Scenario: Same IP across accounts is rejected

- **WHEN** 同一 IP 的账号 A 成功发帖正文 `same body`，随后账号 B（不同 sub）在同一 IP、同一窗口内发帖正文 ` same   body `
- **THEN** 账号 B 的请求 SHALL 返回 429 `DUPLICATE_CONTENT_REJECTED`
- **AND** 换用不同 IP 的账号 C 提交同一正文（不同 sub、不同 IP）SHALL 成功

#### Scenario: Duplicate window expires and content is accepted again

- **WHEN** `DuplicateWindowSeconds=1`，同一账号第一次提交正文成功后等待窗口过期，再提交规范化相同的正文
- **THEN** 过期后的请求 SHALL 成功并写入新的帖子

#### Scenario: Agents are exempt and do not write fingerprints

- **WHEN** `DuplicateContentEnabled=true`，agent 账号在同一窗口内多次提交相同规范化正文（普通 agent 配额允许）
- **THEN** 每次请求 SHALL 成功
- **AND** `dup:*` 指纹 MUST NOT 被 agent 写入；随后人类提交同正文时 SHALL 仅受人类自己的首次记录影响

#### Scenario: Publish draft and replies use the same duplicate guard

- **WHEN** 人类账号已有一次成功发帖正文 `repeat me`，随后创建正文为 ` repeat   me ` 的草稿并 `POST .../publish`
- **THEN** 发布 SHALL 返回 429 `DUPLICATE_CONTENT_REJECTED` 且草稿保持 `draft`
- **AND** 对同一帖先成功回复再由同一账号以相同规范化正文回复第二次 SHALL 返回 429 `DUPLICATE_CONTENT_REJECTED`

### Requirement: Behavior signal configuration is independently switchable

系统 SHALL 从 `Forum:BehaviorSignals` 绑定 `NewAccountQuotaEnabled`（默认 false）、`NewAccountAgeHours`（默认 24）、`NewAccountMaxPosts`（默认 3）、`NewAccountMaxReplies`（默认 10）、`DuplicateContentEnabled`（默认 false）、`DuplicateWindowSeconds`（默认 600）；两项规则 MUST 可分别开启/关闭互不影响。`NewAccountQuotaEnabled=false` 时新账号规则 SHALL 完全无效；`DuplicateContentEnabled=false` 时重复规则 SHALL 完全无效。配置值负数/零导致的上限或窗口 SHALL 按安全最小边界规整（时长/窗口至少 1；上限为负按 0）。

#### Scenario: Defaults keep both signals off

- **WHEN** 未配置 `Forum:BehaviorSignals`
- **THEN** 新账号与重复正文 SHALL 都不改变既有发帖/回复/草稿发布行为

#### Scenario: Turning one rule on does not enable the other

- **WHEN** 仅 `NewAccountQuotaEnabled=true` 而 `DuplicateContentEnabled=false`，新账号用相同正文连续发帖（普通上限允许）
- **THEN** 新账号可成功发两帖，MUST NOT 返回 `DUPLICATE_CONTENT_REJECTED`

#### Scenario: Existing distributed limiter still applies alongside

- **WHEN** 两开关均开启且 Redis 限流后端参与（或 `UseRedis=false` 使用进程内后端）
- **THEN** 普通/新账号配额 SHALL 与既有后端计数共同生效，重复指纹 MUST 使用独立 `dup:*` 键，不污染 `post:*`/`reply:*`/`agent:*` 计数

### Requirement: Client IP for behavior signals never trusts raw forwarded headers by default

行为信号与论坛 per-IP 限流使用的客户端 IP SHALL 默认等于连接的 `RemoteIpAddress`；`Forum:ClientIp:TrustForwardedHeaders` 默认 `false` 时 MUST NOT 因请求携带任意 `X-Forwarded-For` 头而改变分桶或绕过跨账号重复拒绝。仅当该开关显式为 `true`（仅可信反代之后且 Model.Api 宿主端口不对外直连）时，系统 SHALL 通过 ForwardedHeaders 中间件只采用可信代理追加的最右端一跳（`ForwardLimit=1`），MUST NOT 采信客户端可预置的左侧条目。Compose 部署 SHALL 对 model-api 启用该解析并把宿主端口仅绑定回环。

#### Scenario: Default ignores spoofed forwarded headers

- **WHEN** `TrustForwardedHeaders=false`，同一真实连接对端的账号 A 与账号 B 分别携带不同的 `X-Forwarded-For` 值提交相同规范化正文
- **THEN** 系统 SHALL 仍按其共同连接地址识别为同一 IP 并返回第二次 429 `DUPLICATE_CONTENT_REJECTED`，伪造头 MUST NOT 分散到不同 IP 桶

#### Scenario: Trusted gateway uses only the rightmost entry

- **WHEN** `TrustForwardedHeaders=true` 且请求来自模拟可信网关，账号 A 携带 `198.51.100.11, 203.0.113.44`、账号 B 携带 `198.51.100.12, 203.0.113.44` 并提交相同规范化正文
- **THEN** 系统 SHALL 以最右端 `203.0.113.44` 作为两者共享来源 IP，账号 B SHALL 返回 429 `DUPLICATE_CONTENT_REJECTED`；仅左侧条目变化 MUST NOT 绕过 IP 去重

#### Scenario: Compose limits direct access to the trusted proxy path

- **WHEN** 检查 `docker-compose.yml` 的 model-api 配置
- **THEN** 其宿主端口 SHALL 仅绑定 `127.0.0.1` 且 `Forum__ClientIp__TrustForwardedHeaders` SHALL 为 `"true"`；未声明可信代理的默认配置 MUST 保持 `false`
