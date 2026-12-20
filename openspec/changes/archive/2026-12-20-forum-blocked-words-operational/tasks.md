# 任务：屏蔽词运营化（forum-blocked-words-operational）

## 1. 数据层、配置与迁移

- [x] 1.1 新增 `Models/ForumBlockedWordRecord.cs`（BSON 字段 `word/createdBy/createdAtUtc/isEnabled` 等）；`ForumMongoSetup` 增集合名与唯一索引 `uniq_blocked_word`
- [x] 1.2 `ForumBlockedWordsOptions` 增 `UseRegistry`（默认 true）/`CacheTtlSeconds`（默认 30）；`appsettings.json` 与 Local example 同步并注明迁移/回退语义
- [x] 1.3 `ForumMongoSetup.SeedBlockedWordsFromConfigAsync` + Program 启动调用：迁移 marker + 逐词 `$setOnInsert`，失败阻止启动可重试；运营删除后不复活（安全复核修订）

## 2. 过滤器热刷新与 CRUD API

- [x] 2.1 `ForumBlockedWordFilter` 注册表模式：TTL 快照+刷新锁+失效后重载、仅 enabled 词、Mongo 失败 stale/静态回退；保留 UseRegistry=false/单参数静态兼容
- [x] 2.2 新增 `AdminBlockedWordsController`（admin 或 scope 覆盖全部板块的全局 moderator；部分板块 moderator 403）：分页/搜索/状态、POST 规范化校验/409、PATCH word/isEnabled/404/400/409、DELETE/404；写后立即 InvalidateCache
- [x] 2.3 既有静态屏蔽词测试显式 UseRegistry=false；新增注册表集成测试 `ForumBlockedWordsAdminTests` 最终 10 条覆盖 CRUD 权限/board-scope 403/校验/冲突、热刷新、停用/删除、publish/PUT/reply 路径（含 agent 豁免）、TTL 外部刷新、迁移幂等/删除不复活/部分迁移补齐/不覆盖运营状态、总开关关闭、UseRegistry=false 不 seed
- [x] 2.4 复核修复（security 高危）：新增 `RequireForumGlobalModeratorAttribute`，禁止仅管理单个板块的 moderator 操作全站注册表；迁移改逐词 `$setOnInsert` + `forum_migrations` marker，非并发重复键异常不再吞；Bugbot：Mongo 失败短退避改用失败后的 UtcNow，更新成功立即失效缓存再回读

## 3. 前端管理页与测试

- [x] 3.1 `clients.ts` 新增 BlockedWord DTO、list/create/update/delete 客户端函数及类型；四函数 catch 并映射服务端错误为失败 `ApiResult`；新增 API 客户端单测 6 条（成功 + 409/400/404 可展示错误）
- [x] 3.2 新增 `useAdminBlockedWords.ts`、`AdminBlockedWordsView.vue`；路由 `/admin/blocked-words`（name `moderation-blocked-words`）、`/admin/blocked-words` 旧跳转、治理 Hub「屏蔽词管理」Tab；使用 tokens 无裸样式
- [x] 3.3 前端验证：`vue-tsc` exit 0、`vitest run` 20 files/88 tests passed、`npm run build` 成功；新增表单 whitespace 规则；无真实浏览器人工黄金路径（未操作真实页面），只登记客户端/类型/构建证据

## 4. 文档、审查与交付

- [x] 4.1 更新 forum design/ledger（进行中→实际实现证据）、模块地图；更新规范校验
- [x] 4.2 运行 Model/User/Report 自包含与受影响测试、解决方案构建、前端全量验证、`openspec validate --strict`、`workflow:check`、`compose config`、`git diff --check`
- [x] 4.3 复核：security 高/中阻断项与 bugbot 中风险项均已修复并补回归；残余风险（Mongo 读取失败陈旧快照/静态回退、跨实例 TTL 窗口、硬删无审计）已在 design/ledger 记录
- [x] 4.4 提交 `955309e`、推送 `feat/forum-blocked-words` 并开 PR #59（2026-12-20，待 CI）
- [x] 4.5 PR #59 CI run `50620627078` 的 Backend、Frontend、Workflow docs 全绿（2026-12-20）后合并 master `4316cd5`
- [x] 4.6 归档为 `openspec/changes/archive/2026-12-20-forum-blocked-words-operational`，现行 [forum-blocked-words-registry](../../../../openspec/specs/forum-blocked-words-registry/spec.md) 生效；forum/platform ledger 与模块地图更新；Issue #29 与父 #24 closed、pm-plan 与里程碑描述同步（`pm:push`），最终文档提交与 master CI 复核见平台账本

## 5. 验证结果记录

### 2026-12-20 实测（实现与前端验证完成，待 PR/CI）

- 先红：新 `ForumBlockedWordsAdminTests` 编译时报 `ForumBlockedWordRecord` 缺失；实现模型/索引/迁移/过滤器/控制器后增量通过。
- `dotnet test backend/tests/JIssWeb.Model.Api.Tests/JIssWeb.Model.Api.Tests.csproj --nologo --filter "FullyQualifiedName~ForumBlockedWordsAdminTests"` → **10/10 passed**；相关屏蔽词/限流回归（`ForumBlockedWord|AgentBlockedWordExemptionTests|ForumAntiSpamWritePathTests|ForumAntiSpamReviewFixTests|ForumBehaviorSignalTests|ForumPostRateLimitTests|ForumSearchRateLimitTests`）→ **63/63 passed**。
- CI 等效 Model 筛选（包含新增 `ForumBlockedWordsAdmin`）→ **276/276 passed**；User.Api全量 **48/48**；Report.Api **42/42**；`dotnet build backend/src/JIssWeb.sln` → **0 warnings / 0 errors**。
- 前端：`npx vitest run` → **20 files / 88 tests passed**（新增 blocked-words API 6 条）；`npx vue-tsc --noEmit -p tsconfig.json` exit 0；`npm run build` 成功（仅既有 >500k chunk 提示）。
- `openspec validate forum-blocked-words-operational --strict` → valid；`npm run workflow:check` → 6 模块成对、1 active change、316 条链接；Model appsettings JSON OK；`docker compose config --quiet` exit 0；`git diff --check` exit 0。
- 未验证：没有执行真实浏览器/未人工打开管理页完成点击黄金路径；前端只有客户端错误映射/成功调用单测、类型检查、生产构建与模板静态自查，不能声称端到端通过。后端不依赖 Redis；Mongo2Go 集成夹具覆盖缓存/TTL/迁移语义，未在真实 Compose 栈再跑 #29。
