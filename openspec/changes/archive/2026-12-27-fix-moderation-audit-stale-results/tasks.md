## 本地开发

- [x] 1.1 用 Vitest 覆盖全局与帖内审计乱序、失败、空态、关闭及换帖，记录修复前失败。
- [x] 1.2 实现独立查询状态保护，验证目标测试与现有审计客户端测试。
- [x] 1.3 完成类型检查、全量前端测试、生产构建和 Chromium 黄金路径。
- [x] 1.4 更新模块设计与账本，复核 delta、实现、测试及非目标。若发现规格偏差，同步修订本 change 的设计与 delta。
- [x] 1.5 校验 OpenSpec 与流程文档，记录验证命令、结果和风险。

## 审计授权回归

- [x] 3.1 新增仅依赖 JWT 版区声明的审计测试，验证旧辅助代码的错误。
- [x] 3.2 修正测试令牌重载选择及宿主配置，重跑两个审计集成测试类。

## 集成与交付

- [x] 2.1 提交本地变更。
- [x] 2.2 推送并创建 PR。
- [x] 2.3 确认必需 CI 与评审通过。
- [x] 2.4 合并 master。
- [x] 2.5 归档增量规范并同步模块账本。
- [x] 2.6 核对 pm-plan 与 Issue 同步范围，#18 保持开放。

## 验证记录

- 2026-12-27，frontend 目录下运行 `npx vitest run src/views/moderationAuditConcurrency.test.ts`，修复前 14 项均失败，覆盖旧记录覆盖、旧错误、加载提示提前消失、筛选回首页和抽屉重用。
- 在 `3d7ea32` 的前端源码副本上用最终回归文件复核，14 条均失败。在修复分支运行 `npx vitest run src/views/moderationAuditConcurrency.test.ts src/api/clients.moderation-audit*.test.ts src/constants/moderationAuditActions.test.ts`，4 文件 20/20 通过。独立组件乱序复现检查 6/6 通过。
- `cd frontend && npx vue-tsc --noEmit -p tsconfig.json && npm test && npm run build` 通过。Vitest 21 文件，104/104 通过，Vite 保留既有大包提示。
- Playwright 驱动无头 Chromium 156，使用本地 Vite、版主会话替身和受控 API 响应。分别在 `/moderation/audit` 和 `/posts/p1` 的操作记录中翻到第 2 页，再选置顶和加精。确认页码回到 1，加精先返回后再放行旧成功或旧失败，两处均保留加精行。核对 CSV 下载请求的筛选参数、帖子链接、帖内错误重试、关闭抽屉再打开后的旧响应处理。两个页面均无未捕获异常。未执行连接真实登录与后端的浏览器端到端测试。
- `dotnet test backend/tests/JIssWeb.Model.Api.Tests --filter "FullyQualifiedName~ForumModerationAuditFeedTests|FullyQualifiedName~ForumModerationAuditFilterTests"`。加上仅凭版区声明的版主回归后，旧签发器导致 4 项 401，15 项通过。修复测试辅助代码后，不额外设置 JWT 环境变量，19/19 通过，含管理员、版区限定、普通成员、过滤与 CSV。
- `dotnet build backend/src/JIssWeb.sln` 与单独构建 Report 测试项目通过。按 `.github/workflows/ci.yml` 的 `dotnet test --no-build` 运行 Model 筛选集 276/276、User 48/48、Report 42/42。未执行全部历史后端用例。
- 自查对照增量规范的三组场景，验证早到与晚到旧响应、错误、空结果、翻页和抽屉重开。未改生产接口、授权、CSV 或帖子治理动作。审计集成测试夹具的补充范围已在 proposal 与 design 中记录。
- 修复测试辅助代码后，以 CI 的 Model 过滤器追加 `FullyQualifiedName~ForumModerationAuditFeedTests|FullyQualifiedName~ForumModerationAuditFilterTests` 复跑，295/295 通过，含上述 19 项审计用例。
- `openspec validate fix-moderation-audit-stale-results --strict`、`npm run workflow:check`、`npm run workflow:test` 通过，6 个模块、1 个进行中变更、354 条链接，文档测试 7/7。

- 整合复核发现切换筛选时旧分页器仍可点击。先补两条分页断言，均失败。加载期间隐藏两处分页器后，审计组件 14/14 通过，Chromium 两条路径复验通过。

## 交付复核

- 2026-12-27 [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并至 master（`38c692c`）。[三项 CI](https://github.com/harrickheng02/jIssWeb/actions/runs/52049691354) 全部成功。整合后本地 Model 筛选 313、User 48、Report 55、Vitest 120、工作流 7 项通过。
- 归档后检查现行规范 72/72 通过。产品规划与远端核对完成，#6 和 #9 已关闭，#18 已登记审计修复并保持开放。
