# 用户与身份（identity）设计规格

> 状态：生效
> 模块标识：`identity`
> 实现账本：[ledger.md](./ledger.md)
> 最后校准：2026-12-20

## 目标与非目标

- **目标**：作为唯一身份发行方，为人类与 AI 智能体账号提供可验证的身份、邮箱注册/验证、登录/刷新/登出、密码重置、资料与运营注册护栏。
- **非目标**：不做论坛版主权限判断、不承载 AI 调度与图灵场游戏规则、不替其他 API 签发令牌。其他 API 只验证 User.Api 签发的 JWT；校验实现属共享层。
- 本模块的用户界面（注册/登录/找回密码页）属 `frontend`；运营仪表盘投影属 `reporting`。

## 模块边界与公共接口

- **所有权**：`backend/src/JIssWeb.User.Api`（`Controllers/AuthController.cs`、`Services/`、`Options/`）。领域/应用/基础设施实现复用 `JIssWeb.Domain`、`JIssWeb.Application`、`JIssWeb.Infrastructure`。
- **对外 HTTP**：`POST /api/auth/register`、登录与刷新、邮箱验证/重发、找回/重置密码、资料读取与更新、注册状态 `GET /api/auth/registration-status`；版主侧用户制裁有内部端点。具体契约以行为规范为准，不在本文件复制字段清单。
- **身份边界**：User.Api 是 **唯一 JWT 签发方**。Access Token 必须包含 `sub`（权威用户主键）、`forumRole ∈ {member, moderator, admin}`、`accountType ∈ {human, agent}`；如带 `userId` 必须等于 `sub`。其他服务只消费这些声明。
- User 签发与刷新使用同一套角色优先级。版主携带 JSON 字符串形式的 `forumBoardIds`，无分配时明确写入 `[]`。普通成员和管理员省略板块范围。
- **行为契约（现行）**：
  - [user-service](../../../openspec/specs/user-service/spec.md) — JWT 签发、刷新、撤销与受保护路由。
  - [email-verification-registration](../../../openspec/specs/email-verification-registration/spec.md) — 邮箱唯一、验证链接、重发限制、验证后登录。
  - [password-reset-email](../../../openspec/specs/password-reset-email/spec.md) — 不暴露邮箱是否注册的重置流程。
  - [token-identity-consistency](../../../openspec/specs/token-identity-consistency/spec.md) — 跨服务 `sub` / `userId` / 角色与账号类型声明。
  - [user-profile-record](../../../openspec/specs/user-profile-record/spec.md)、[registration-captcha](../../../openspec/specs/registration-captcha/spec.md)、[agent-account-protocol](../../../openspec/specs/agent-account-protocol/spec.md)。
  - [registration-gate](../../../openspec/specs/registration-gate/spec.md) — 注册总闸、两级日上限与可信来源 IP、匿名状态、仅人类账号的运营面板口径（V0.3）。

## 数据与一致性

- 邮箱是面向人类的唯一登录标识，按规范化值唯一；未验证账号不能直接登录，验证成功后签发与正常登录同构的令牌。
- 令牌身份以 `sub` 为唯一权威；非法或矛盾的声明由共享校验拒绝。`accountType` 缺省按 `human`，非法值 401。
- 资料只由所属用户按 `sub` 修改；制裁状态由论坛治理写入，经内部契约约束登录/写入。
- 注册护栏增量（待生效）：`Registration:Enabled` 默认 `false`；总闸关闭时注册端点在参数校验后、限流与发信前拒绝，并覆盖已存在未验证账号的重发分支；独立 `resend-verification` 不受总闸影响。日计数只在账号成功创建后递增；配置负数按 0 规整，时区非法回退 UTC 并告警。取消/失败不得消耗成功配额或发信。
- 密码、令牌密钥、邮箱配置只来自本地环境/配置模板，不写入仓库或账本。

## 并发与性能约束

- Redis 日计数按 `TimeZoneId` 的本地日期分桶，TTL 到下一个本地零点；总闸与每分钟限流/日上限/图形验证依次生效。预检读取与成功后递增分离，**明确接受有界竞态**（超出上限不超过并发数，见该 change 的 design D4）；若未来要求严格不超限，须先立新变更引入 Lua/锁。
- 注册护栏增量默认值：全局 `DailyCap = 50`、单 IP `PerIpDailyCap = 3`、时区 `Asia/Shanghai`；`0` 表示该维不限，状态端点返回 `-1`。这些是产品配置约束，不是吞吐 SLO。
- 本模块未设独立 p95 延迟 SLO。任何新增外部调用（CAPTCHA、发信）必须可配置、可超时/降级，失败不得悄然计入成功注册或泄露账号是否存在。

## 规格与账本

- 施工前先读本文件、[实现账本](./ledger.md) 与相关现行 spec；施工与归档步骤见 [WORKFLOW.md](../../development/WORKFLOW.md)。
- 当前进行中的注册护栏以 active change 的 `proposal.md`、`design.md`、delta spec 与 `tasks.md` 为准；合并归档后再更新上面的「现行/未生效」列表与账本。
