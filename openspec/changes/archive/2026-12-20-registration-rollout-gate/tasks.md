# 任务：注册护栏

## 1. 配置与选项

- [x] 1.1 新增 `Options/RegistrationSettings.cs`：`SectionName = "Registration"`、`Enabled = false`、`DailyCap = 50`、`PerIpDailyCap = 3`、`TimeZoneId = "Asia/Shanghai"`
- [x] 1.2 `User.Api/Program.cs` 绑定配置段，并加 `PostConfigure` 兜底（负值归零、空时区回落 `Asia/Shanghai`）
- [x] 1.3 `appsettings.json` 新增 `Registration` 段（默认关闭）
- [x] 1.4 `appsettings.Local.example.json` 新增 `Registration` 段并注明与 `Mongo:UserDatabaseName` 的对应关系

## 2. 日计数与时间边界

- [x] 2.1 新增 `Services/RegistrationDailyCounter.cs`：`GetLocalDate(TimeZoneId)`、`SecondsUntilNextLocalMidnight(TimeZoneId)`、`ReadAsync(scope, key)`、`IncrementAsync(scope, key)`
- [x] 2.2 时区非法时回落 UTC 并记 warning，不抛异常
- [x] 2.3 单元测试：跨零点秒数计算、时区非法回落、零上限语义

## 3. 注册端点接入

- [x] 3.1 `AuthController.Register` 在参数校验后插入总闸检查（403 `REGISTRATION_CLOSED`），覆盖「已存在未验证账号」重发分支
- [x] 3.2 在每分钟限流之后插入日上限预检（全局 + IP），超限返回 429 `REGISTRATION_DAILY_CAP_REACHED` 并带 `Retry-After`
- [x] 3.3 建号成功后递增全局与 IP 日计数（失败路径一律不递增）
- [x] 3.4 `GET /api/auth/registration-status`（匿名）返回 `{ enabled, remainingToday }`
- [x] 3.5 测试：总闸关闭拒绝 / 精确校验错误不被掩盖 / 重发分支被拦 / 全局上限 / IP 上限隔离 / 零上限 / 校验失败不扣配额 / 成功建号双计数 / 状态端点三场景

## 4. Report.Api 注册面板

- [x] 4.1 `appsettings.json` 新增 `Mongo:UserDatabaseName`（默认 `jissweb_user`）
- [x] 4.2 新增用户库投影 DTO 与 `DashboardCollectionNames.Users`
- [x] 4.3 `ArenaDashboardService` 新增注册面板聚合（`todayRegistered` / `todayVerified` / `pendingVerification` / `dailyCap` / `remainingToday`）
- [x] 4.4 时区与 `Registration:TimeZoneId` 对齐（Report.Api 侧独立配置，默认同值）
- [x] 4.5 测试：今日流入计数、未验证统计、User.Api 不可达不影响（仅 Mongo 依赖）

## 5. 前端

- [x] 5.1 `clients.ts` 新增 `RegistrationStatusDto` 与 `getRegistrationStatus()`
- [x] 5.2 `clients.ts` 错误码映射补充 `REGISTRATION_CLOSED`、`REGISTRATION_DAILY_CAP_REACHED`
- [x] 5.3 `AuthView.vue` 挂载时查询状态：关闭态禁用注册表单并展示说明文案；剩余名额为 0 时提示
- [x] 5.4 `AdminArenaDashboardView.vue` 新增注册流入卡片（今日注册/已验证/待验证 + 上限水位条）
- [x] 5.5 前端测试：状态查询与错误码映射

## 6. 全量验证

- [x] 6.1 `dotnet build backend/src/JIssWeb.sln` 0 错 0 警
- [x] 6.2 新增测试全绿；`User.Api.Tests` 与 `Report.Api.Tests` 全量通过
- [x] 6.3 前端 `vitest` + `vue-tsc -b` + `vite build` 通过
- [x] 6.4 `openspec validate registration-rollout-gate --strict`
- [x] 6.5 change-review：逐条比对 spec 与实现，确认无遗漏 Requirement / Scenario

## 7. 提交与收尾

- [x] 7.1 提交（Conventional Commits 中文）、推送分支 `feat/registration-rollout-gate`、开 PR #56；CI 的 Backend 与 Frontend 两 job 通过（GitHub 运行 44134041023，2026-11-17 完成）
- [x] 7.2 复核阻塞项修复（`be31233`）推送后 GitHub CI 的 Backend、Frontend 两项通过（run `50608718377`，2026-12-20）；PR #56 已合并到 master，merge commit `588a725`
- [x] 7.3 2026-12-20 PR 合并后已归档为 `openspec/changes/archive/2026-12-20-registration-rollout-gate`，同步现行 [registration-gate](../../../../openspec/specs/registration-gate/spec.md)；identity/reporting/frontend 账本移入已交付，V0.3 里程碑与 pm-plan 同步并推送归档提交

## 8. 合并前复核阻塞项修复（2026-12-20）

- [x] 8.1 可信代理来源：`Registration:TrustForwardedHeaders` 默认 false；仅显式启用时 `UseForwardedHeaders`，只取最右端一跳；Compose 开启并把 `user-api` 宿主端口限为回环；新增经网关 HTTP 级测试（同网关不同客户端独立配额、左侧伪造忽略）
- [x] 8.2 仪表盘口径：仅统计非智能体账号；`CountDocumentsAsync` 服务端计数，不拉全量用户文档；新增 `enabled`/`available`，关闭态余量 0、缺库/失败不可用；前端显示已关闭/暂不可用；补空库/关闭/智能体排除测试
- [x] 8.3 部署配置：Compose 为 user-api/report-api 映射同一组 `REGISTRATION_*`，Report 显式映射 `Mongo__UserDatabaseName`；`.env.example` 补键与默认值；`appsettings`/Local 示例默认 `Enabled=false`
- [x] 8.4 建号后立即记账（profile upsert 之前），并在 design 记录 Redis/Mongo 非原子的残余风险；D4 有界竞态保持已知限制
- [x] 8.5 规格/设计反向校正：delta spec 与 design 更新代理 IP、面板口径、配置同源；proposal 与任务同步
- [x] 8.6 修复验证：User.Api 46/46、Report.Api 42/42、前端 `vue-tsc` 0 错、Vitest 79/79、`npm run build` 成功、后端解决方案构建 0 警告 0 错误、`openspec validate --strict` 通过、`docker compose config --quiet` 通过并确认回环端口及两侧注册配置渲染（Docker daemon 未运行，未做容器实跑）
