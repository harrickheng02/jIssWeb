# 任务：行为信号降速（forum-anti-spam-behavior-signals）

## 1. 规格、配置与接口

- [x] 1.1 新增 `Options/ForumBehaviorSignalsOptions.cs`（独立开关、新账号窗口/配额、重复窗口）并接入 `appsettings.json`、`appsettings.Local.example.json`
- [x] 1.2 `User.Api` 内部 `forum-sanction-status` DTO 补 `accountCreatedAtUtc`（读取 `users.CreatedAtUtc`），Model.Api 客户端/结果映射并补 User.Api 测试
- [x] 1.3 新增 `IForumBehaviorSignalService` / `ForumBehaviorSignalService`（账号年龄判定、规范化正文 SHA-256、sub/IP 指纹检查与记录、agent 豁免）

## 2. 写入口接入（TDD）

- [x] 2.1 先写失败测试：新账号发帖/回复收紧、老账号与 agent 正常、开关独立、missing createdAt fail-open（`ForumBehaviorSignalTests` 最终 17 条）
- [x] 2.2 先写失败测试：同 sub 规范化重复、跨 sub 同 IP 重复、不同 IP 正常、窗口过期恢复、agent 豁免且不记指纹、草稿发布保持 draft
- [x] 2.3 `ForumPostRateLimitService` 支持新账号 per-sub 有效上限（只收紧 sub，不收紧 IP/agent），保持 Record 语义
- [x] 2.4 `ForumPostsController.Create/CreateReply` 与 `ForumDraftsController.PublishDraft` 接入重复检查与成功记录，返回 429 `DUPLICATE_CONTENT_REJECTED`
- [x] 2.5 `TestUserSanctionClient` 补账号创建时间控制，相关回归测试全部通过；`.github/workflows/ci.yml` Model 自包含筛选纳入 `ForumBehaviorSignal`
- [x] 2.6 安全复核阻断项修复：`Forum:ClientIp:TrustForwardedHeaders` 默认 false；`GetClientIp` 只读 `RemoteIpAddress`；可信时 ForwardLimit=1 取最右端；Compose model-api 开启并仅绑定 `127.0.0.1`；补默认忽略伪造 XFF 与可信右端一跳两条回归
- [x] 2.7 Bugbot 复核修复：`createForumPost`/`createForumReply`/`publishDraft` 将 429 `DUPLICATE_CONTENT_REJECTED` 映射为带服务端 message 的失败 `ApiResult`（不再抛 Axios 异常），新增前端 3 条错误展示测试

## 3. 文档、验证与交付

- [x] 3.1 更新 `docs/modules/forum/design.md`、`docs/modules/forum/ledger.md`（进行中，登记实现证据）；仅实测通过的条目勾选
- [x] 3.2 运行受影响的 targeted tests、Model.Api/User.Api 测试项目或自包含套件、解决方案构建、`openspec validate forum-anti-spam-behavior-signals --strict`、`npm run workflow:check`、`git diff --check`
- [x] 3.3 代码审查：bugbot + security 复核完成，安全高风险（XFF 来源伪造）与 bugbot 列出的前端展示缺口已修复并补回归；其余残余风险写入 design/ledger
- [x] 3.4 提交 `575f97a`、推送 `feat/forum-behavior-signals` 并开 PR #58（2026-12-20，待 CI）
- [x] 3.5 PR #58 CI run `50618796795` 的 Backend、Frontend、Workflow docs 全绿后合并 `fc21252`；已归档为 `openspec/changes/archive/2026-12-20-forum-anti-spam-behavior-signals` 并同步现行 [forum-behavior-signals](../../../../openspec/specs/forum-behavior-signals/spec.md)；forum 账本移入已交付，`pm-plan` 与 Issue #28 closed、父 #24 open 进度更新并 `pm:push`

## 4. 验证结果记录

### 2026-12-20 实测

- 先红：新 `ForumBehaviorSignalTests` 引用的 `ForumSanctionStatusResult.AccountCreatedAtUtc`、User.Api 测试引用的 `ForumSanctionStatusDto.AccountCreatedAtUtc` 未实现时编译失败（CS1061）；随后实现 DTO 字段、行为信号服务与写路径接入。
- `dotnet test backend/tests/JIssWeb.Model.Api.Tests/JIssWeb.Model.Api.Tests.csproj --no-build --filter "FullyQualifiedName~ForumBehaviorSignalTests"` → **17/17 passed**（含可信/不可信来源、不消耗普通配额、草稿成功发布记录指纹）。
- `dotnet test backend/tests/JIssWeb.User.Api.Tests/JIssWeb.User.Api.Tests.csproj --no-build` → **48/48 passed**（含内部状态 DTO 新字段与缺记录 null 测试）。
- 自包含反垃圾/限流相关筛选 `ForumBehaviorSignal|ForumPostRateLimitTests|ForumSearchRateLimitTests|ForumBlockedWord|ForumAntiSpam|AgentBlockedWordExemptionTests` → **53/53 passed**。
- CI 等效 Model 筛选（含新增 `ForumBehaviorSignal`）→ **266/266 passed**；Report.Api suite → **42/42 passed**；`dotnet build backend/src/JIssWeb.sln` → **0 warnings / 0 errors**。
- 前端：`npx vitest run` → **19 files / 82 tests passed**；`npx vue-tsc --noEmit -p tsconfig.json` exit 0；`npm run build` 成功（仅既有 >500k chunk 提示）。
- `openspec validate forum-anti-spam-behavior-signals --strict` → valid；`npm run workflow:check` → 6 模块成对、1 active change、303 条链接；`docker compose config --quiet` exit 0，渲染确认 model-api `host_ip=127.0.0.1`、`Forum__ClientIp__TrustForwardedHeaders=true`；`git diff --check` exit 0。
- 旧 `ForumDraftTests`/`ForumDraftPublishTests` 在未替换外部 User.Api 客户端的旧夹具下会因连接拒绝返回 503；它们不属于 CI 自包含筛选，不是本次变更引入的回归，不能宣称这些环境性测试全绿。前端改动仅错误映射与新增测试，已在本轮实际运行上述全量 Vitest、类型检查与构建。
- 复核记录（2026-12-20）：Bugbot 未发现阻塞性后端正确性缺陷；指出前端 429 展示缺口与边界断言缺口，前端已修并补“拒绝不消耗普通配额/成功草稿发布记录指纹/可信代理”断言。Security Review 报告 1 项启用前应修复高风险（原始 XFF 第一段可伪造 IP 去重），已按 D7 修复并补两条回归；保留并发 check-then-act 有界竞态与 Redis 异常 fail-open 为已披露残余风险。未做真实 Redis 实例下行为信号冒烟、未在浏览器做人工发帖验收。
