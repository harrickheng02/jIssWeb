# identity 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；`master` = `e16fb93`，当前检出 `feat/registration-rollout-gate` = `2fc352b`。

## 当前状态

- **阶段**：认证/资料/注册验证基线已在主线；V0.3 唯一剩余项「小范围开放注册」在 PR #56 待合并，尚未交付。
- **已交付基线**：JWT 生命周期与身份一致性、邮箱注册/验证、密码重置、资料、CAPTCHA、`accountType` 签发均在现行规范中。
- **进行中**：`registration-rollout-gate`（分支 `feat/registration-rollout-gate`，PR [#56](https://github.com/harrickheng02/jIssWeb/pull/56) OPEN）。
- **主要缺口**：PR #56 未合并、change 未归档；V0.3 因此不能宣布完成。合并归档后还需同步产品端里程碑描述。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、已合并提交与归档记录，不是本轮重新跑过的测试结果。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 账户、JWT 登录/刷新/撤销与受保护路由 | [user-service](../../../openspec/specs/user-service/spec.md)、[token-identity-consistency](../../../openspec/specs/token-identity-consistency/spec.md) | [AuthController.cs](../../../backend/src/JIssWeb.User.Api/Controllers/AuthController.cs) | 归档 `2026-04-08-multi-service-skeleton`、`2026-04-08-jwt-sub-userid-consistency`、`2026-04-12-m2-user-sub-query-consistency`；现行 spec 已同步 |
| 邮箱注册、验证链接与验证后直接登录 | [email-verification-registration](../../../openspec/specs/email-verification-registration/spec.md) | `backend/src/JIssWeb.User.Api/Services/VerificationEmailSender.cs`、AuthController | 归档 `2026-04-08-email-verification-direct-login`、`2026-04-08-email-verification-profile-auth` |
| 密码重置邮件闭环 | [password-reset-email](../../../openspec/specs/password-reset-email/spec.md) | AuthController 与共享应用/基础设施 | 归档 `2026-04-11-password-reset-email-flow`；现行 spec 已同步 |
| 用户资料记录与读取/更新 | [user-profile-record](../../../openspec/specs/user-profile-record/spec.md) | AuthController / 共享应用服务 | 归档 `2026-04-08-email-verification-profile-auth` 等邮件/资料链路记录；现行 spec 已同步 |
| 注册图形验证（Turnstile，可配置） | [registration-captcha](../../../openspec/specs/registration-captcha/spec.md) | `backend/src/JIssWeb.User.Api/Services/CaptchaVerifier.cs` | 归档 `2026-06-21-forum-anti-spam-captcha`；User.Api 自包含测试已纳入 CI |
| 账号类型 `accountType` 的 JWT 签发（`human` / `agent`） | [agent-account-protocol](../../../openspec/specs/agent-account-protocol/spec.md) | AuthController / 令牌签发服务 | 归档 `2026-07-12-turing-arena-agent-account-protocol`；跨模块消费见 `turing-arena` |

## 进行中

| change / 范围 | 当前事实（核对日期与来源） | 尚未完成 | 下一步 |
| --- | --- | --- | --- |
| [registration-rollout-gate](../../../openspec/changes/registration-rollout-gate/tasks.md)：注册总闸、全局/IP 日上限、匿名注册状态、仪表盘注册流入、相关前端 | **2026-12-20 核对**：`git log master..HEAD` 为 `bf515ca`、`2fc352b` 两提交；PR #56 OPEN、CLEAN/MERGEABLE；GitHub 当时两项 CI（Backend、Frontend）SUCCESS；`openspec validate registration-rollout-gate --strict` 通过、`openspec list` 显示 Complete；`master` 尚无这些提交。 | PR 未合并、change 未归档、未进现行 spec；预算/状态面板与身份实现均不计已交付；`tasks.md` 第 7 节原勾选不实，本轮已改为真实状态。 | 评审并合并 PR #56 → `/opsx:archive` → 账本移入「已交付」→ 同步 V0.3/Issue/`pm-plan.yaml` → 复跑校验。 |

## 缺口与风险

- **未交付不能计完成**：PR #56 只到「实现并当时 CI 绿」；在本轮盘点中未重新执行 User.Api 测试，也未做合并/归档。User.Api 自包含套件已在 CI 配置中；全仓库环境性用例的边界见 [platform 账本](../platform/ledger.md)。
- **产品计划漂移**：`scripts/github-sync/pm-plan.yaml` 的 V0.3 描述仍将「小范围开放注册」列为剩余，与 PR #56 进行中的事实不一致；需在合并后由负责人同步 `pm-plan.yaml` 并 `npm run pm:push`，本轮不替产品端改远端状态。
- **已接受限制**：注册护栏预检/递增的并发有界竞态（见 active change `design.md` D4）；未配置可信转发头时 `GetClientIp()` 可能取到反代 IP，为既有实现遗留。

## 更新记录

- 2026-12-20：首次建档，按现行 specs、归档目录、git 分支与 GitHub PR #56/CI 记录回填；登记注册护栏为进行中，纠正其任务勾选口径（详见 `tasks.md` 第 7 节）。
