# identity 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；`master` = `588a725`（PR #56 合并提交）。

## 当前状态

- **阶段**：认证/资料/注册验证基线已在主线；「小范围开放注册」PR #56 已合并入 master，等待归档同步后移入「已交付」。
- **已交付基线**：JWT 生命周期与身份一致性、邮箱注册/验证、密码重置、资料、CAPTCHA、`accountType` 签发均在现行规范中。
- **进行中**：`registration-rollout-gate`（PR [#56](https://github.com/harrickheng02/jIssWeb/pull/56) 已 MERGED，merge commit `588a725`；change 未归档，暂按规则仍列进行中）。
- **主要缺口**：归档同步与 pm-plan/里程碑描述尚未完成；D4 有界竞态与 Redis/Mongo 非原子的残余风险见下。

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
| [registration-rollout-gate](../../../openspec/changes/registration-rollout-gate/tasks.md)：注册总闸、全局/IP 日上限、匿名注册状态、仪表盘注册流入、相关前端 | **2026-12-20 更新**：PR #56 已 MERGED，merge commit `588a725`，最终 head `be31233`（含复核修复）。CI run `50608718377` 的 Backend（含 User.Api/Report.Api 自包含套件）与 Frontend 均 SUCCESS；本地重跑 User.Api **46/46**、Report.Api **42/42**、前端 **79/79**、`vue-tsc`、Vite 构建、解决方案构建 0 警告 0 错误、`docker compose config` 通过。 | change 尚未归档、未进现行 spec；按「已合并 + 现行 spec 已同步」口径暂列进行中。Docker daemon 未运行，未做容器实跑；浏览器黄金路径未人工验证。 | 执行 `/opsx:archive registration-rollout-gate --yes` → 现行 spec 同步完成即移入「已交付」→ 同步 V0.3/Issue/`pm-plan.yaml` → 复跑 `workflow:check`。 |

## 缺口与风险

- **已复核修复（随 `be31233` 合入）**：`Registration:TrustForwardedHeaders` 默认 false；Compose 仅显式开启并取最右一跳、`user-api` 端口仅绑定 `127.0.0.1`，回归测试验证同网关不同客户端独立配额与左侧伪造无效。仪表盘改为 Mongo 服务端仅计数非智能体人类账号，关闭态余量 0，投影失败 `available=false` 并展示不可用；Compose 两侧映射同一组 `REGISTRATION_*` 与 `Mongo__UserDatabaseName`，本地示例 `Enabled=false`。
- **已接受/残余风险**：D4 预检/递增的并发有界竞态（`design.md` D4，多 IP 并发下超额可随并发量放大）；建号后立即记账但 Mongo 与 Redis 非原子，Redis 失败仍可能少计；Report 的剩余名额按 Mongo 人类账号推导，极端并发/计数器重置时可能与实时 Redis 略有偏差；`ForwardLimit=1` 仅支持单层可信网关，多层代理需另立变更扩展并做防伪造测试。
- **产品计划漂移**：`pm-plan.yaml` V0.3 描述与未单列的注册 Issue 仍待归档后同步；不能把本次合并当成归档或 pm-plan 已同步。
- **验证边界**：容器实跑与浏览器手工黄金路径未完成；User.Api 46/46、Report.Api 42/42、前端 79/79 均为 2026-12-20 本地实测，最终提交的远端 CI 亦通过。历史环境性测试不计入这次结果，见 [platform 账本](../platform/ledger.md)。

## 更新记录

- 2026-12-20：首次建档，按现行 specs、归档目录、git 分支与 GitHub PR #56/CI 记录回填；登记注册护栏为进行中，纠正其任务勾选口径（详见 `tasks.md` 第 7 节）。
- 2026-12-20（续）：PR #56 经复核修复（`be31233`）后合并为 `588a725`；据实更新为「已合并待归档」，记录本地验证与残余风险。
