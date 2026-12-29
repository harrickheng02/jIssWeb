# identity 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；本轮已合并 PR #56 `588a725`（最终 head `be31233`）、流程重构 PR #57 `dab00d8`；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：认证/资料/注册验证基线已在主线；V0.3 最后一项「小范围开放注册」已经复核修复、合并并归档到现行规范；无 active change。
- **已交付基线**：JWT 生命周期与身份一致性、邮箱注册/验证、密码重置、资料、CAPTCHA、`accountType` 签发以及注册护栏（总闸、两级日上限、状态端点、可信代理来源）。
- **进行中**：无。
- **主要缺口**：功能已闭环；并发超限与跨存储非原子属于已记录残余风险（见下）。隔离 Compose 冒烟和无头 Chrome 注册路径均有验证记录，真实邮件与 CAPTCHA 未覆盖。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、已合并提交与归档记录。历史条目不是本轮重新测试；本轮实测见注册护栏证据行。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 账户、JWT 登录/刷新/撤销与受保护路由 | [user-service](../../../openspec/specs/user-service/spec.md)、[token-identity-consistency](../../../openspec/specs/token-identity-consistency/spec.md) | [AuthController.cs](../../../backend/src/JIssWeb.User.Api/Controllers/AuthController.cs) | 归档 `2026-04-08-multi-service-skeleton`、`2026-04-08-jwt-sub-userid-consistency`、`2026-04-12-m2-user-sub-query-consistency`；现行 spec 已同步 |
| 邮箱注册、验证链接与验证后直接登录 | [email-verification-registration](../../../openspec/specs/email-verification-registration/spec.md) | `backend/src/JIssWeb.User.Api/Services/VerificationEmailSender.cs`、AuthController | 归档 `2026-04-08-email-verification-direct-login`、`2026-04-08-email-verification-profile-auth` |
| 密码重置邮件闭环 | [password-reset-email](../../../openspec/specs/password-reset-email/spec.md) | AuthController 与共享应用/基础设施 | 归档 `2026-04-11-password-reset-email-flow`；现行 spec 已同步 |
| 用户资料记录与读取/更新 | [user-profile-record](../../../openspec/specs/user-profile-record/spec.md) | AuthController / 共享应用服务 | 归档 `2026-04-08-email-verification-profile-auth` 等邮件/资料链路记录；现行 spec 已同步 |
| 注册图形验证（Turnstile，可配置） | [registration-captcha](../../../openspec/specs/registration-captcha/spec.md) | `backend/src/JIssWeb.User.Api/Services/CaptchaVerifier.cs` | 归档 `2026-06-21-forum-anti-spam-captcha`；User.Api 自包含测试已纳入 CI |
| 账号类型 `accountType` 的 JWT 签发（`human` / `agent`） | [agent-account-protocol](../../../openspec/specs/agent-account-protocol/spec.md) | AuthController / 令牌签发服务 | 归档 `2026-07-12-turing-arena-agent-account-protocol`；跨模块消费见 `turing-arena` |
| **注册护栏（V0.3）**：默认关闭的总闸、全局/单 IP 日上限、可信代理来源、匿名状态、建号成功才计数、运营注册面板口径 | [registration-gate](../../../openspec/specs/registration-gate/spec.md) | [RegistrationGate.cs](../../../backend/src/JIssWeb.User.Api/Services/RegistrationGate.cs)、[RegistrationSettings.cs](../../../backend/src/JIssWeb.User.Api/Options/RegistrationSettings.cs)、[AuthController.cs](../../../backend/src/JIssWeb.User.Api/Controllers/AuthController.cs)、[Program.cs](../../../backend/src/JIssWeb.User.Api/Program.cs) | PR #56 合并 `588a725`（最终 head `be31233`，含复核修复）；归档 [2026-12-20-registration-rollout-gate](../../../openspec/changes/archive/2026-12-20-registration-rollout-gate/tasks.md)；CI `50608718377` Backend/Frontend SUCCESS；本地实测 User.Api **46/46**、Report.Api **42/42**、前端 `vue-tsc` + **79/79** Vitest + 构建、解决方案构建 0 警告 0 错误、`docker compose config` 通过 |
| 版主范围签发、续期与治理授权来源 | [token-identity-consistency](../../../openspec/specs/token-identity-consistency/spec.md) | `AuthController`、`ForumModerationAccessService` | [PR #76](https://github.com/harrickheng02/jIssWeb/pull/76) 合并 `75d0316`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-enforce-moderator-board-scope/tasks.md) |

## 进行中

无。

## 缺口与风险

- **已接受/残余风险**：D4 的预检/递增竞态（见 [design D4](../../../openspec/changes/archive/2026-12-20-registration-rollout-gate/design.md)）仍然存在——多 IP 并发时超出量随并发数放大，不是严格原子上限；建号后立即记账缩小窗口，但 Mongo 与 Redis 非原子，Redis 失败仍可能少计；Report 的余量按 Mongo 人类账号推导，极端并发/计数器重置时可能与实时 Redis 有偏差。
- **可信代理边界**：`Registration:TrustForwardedHeaders` 默认 false；仅 Compose 显式开启并取最右一跳，且 user-api 宿主端口仅绑定 `127.0.0.1`。`ForwardLimit=1` 仅覆盖单层可信网关；多层代理或其他部署须另立 change 扩展白名单/跳数并补防伪造测试。未显式启用时不得读取任意 `X-Forwarded-For`。
- **验证边界**：2026-12-20 已在隔离 `jissweb-smoke` Compose 栈 + 网关完成注册护栏运行时冒烟并清理（两独立真实来源 IP 各有 CAPTCHA 关闭/每日每人发上限4/每IP上限2 配置下的 2 次成功，第 3 次 429 `REGISTRATION_DAILY_CAP_REACHED` 且带 Retry-After；A 用满后 B 仍成功 2 次，第 5 次全局 429；状态 remaining 4→0；Report 投影 todayRegistered=4/pendingVerification=4/remainingToday=0），详见 [platform 账本](../platform/ledger.md)。[PR #60 验证记录](../../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)另记录无头 Chrome 注册后进入待验证页，剩余名额从 4 降至 3。测试账号在隔离库中完成验证及管理员授权。该次验证使用当时的自包含筛选，历史环境性用例不包含在本次通过口径。
- **产品计划**：V0.3 描述已同步为全部交付；registration 未单列 GitHub Issue（原计划只在里程碑中列出），在账本与里程碑中留痕。

## 更新记录

- 2026-12-20：首次建档，按现行 specs、归档目录、git 分支与 GitHub PR #56/CI 记录回填；登记注册护栏为进行中，纠正其任务勾选口径。
- 2026-12-20（续一）：PR #56 经复核修复（`be31233`）后合并为 `588a725`；据实更新为「已合并待归档」，记录本地验证与残余风险。
- 2026-12-20（续二）：`/opsx:archive registration-rollout-gate --yes` 完成，现行 [registration-gate](../../../openspec/specs/registration-gate/spec.md) 生效；本项移入「已交付」，补齐归档、PR、CI 与本地实测证据。
- 2026-12-27：补录 PR #60 的注册及管理员登录证据。未改变身份认证逻辑。
- 2026-12-29：归档 #76。签发和续期使用同一角色来源，非空板块范围优先。配置变动后须刷新令牌。
