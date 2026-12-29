## 开发与验证

- [x] 1.1 复现举报队列乱序和重开预览状态漂移，新增先失败的 Vitest 回归。
- [x] 1.2 修复列表、预览及同帖治理状态，验证目标测试。若规格不符，回修本变更设计、提案及 delta。
- [x] 1.3 Chromium 复测举报队列切换、审计列表和帖内操作、分页、空态及 CSV 导出。
- [x] 1.4 运行类型检查、前端测试、生产构建，记录命令与证据。
- [x] 1.5 更新 frontend 设计和账本，逐条审查需求、测试与非目标，运行 OpenSpec 和流程文档校验。

## 集成与归档

- [x] 2.1 提交本地变更。
- [x] 2.2 推送并开 PR。
- [x] 2.3 核对必需 CI 结果。
- [ ] 2.3a 核对独立评审通过记录。
- [x] 2.4 合并到 master。
- [x] 2.5 归档并同步现行规范与账本。
- [x] 2.6 核对 pm-plan 与 Issue 同步范围，长期 #18 保持开放。

## 验证记录

- 2026-12-27，基线 `38a8fe7`，Chromium 156 连接本地 Vite 并拦截测试请求。从第 2 页切到已驳回时发起两次相同的第 1 页请求，随后切已处置并先返回该结果，再放行旧响应，筛选仍为已处置却显示旧驳回工单。主帖置顶成功后折叠重开，按钮又显示置顶。
- 在 frontend 运行 `npx vitest run src/composables/useModerationReportsQueue.test.ts`，修复前 9 项全部失败。
- 在基线前端源码副本上运行新增队列测试和更新的审计组件测试，27 项中 12 项失败，15 项通过。另用受控响应检查面板卸载后成功回写和失败不回写。
- Chromium 156 + Playwright，连接本地 Vite，使用隔离版主会话和受控 API 响应，不调用真实治理写接口。举报队列第 2 页切已驳回仅发一次第一页查询，随后选择已处置并放行旧响应仍显示新工单。成功置顶后折叠重开显示取消置顶。切到同帖其他举报再完成加精，两条工单均保持加精；切到另一主题后再完成锁帖，仅原帖显示解除禁回。失败的置顶不回写。受理刷新保留展开项，处置后离开当前列表则移除展开项。切全部状态省略 status，空列表正确提示。
- Chromium 对照检查治理台全局审计与帖子详情的操作记录。两处均验证第 2 页切换筛选回第 1 页，旧成功或旧错误不会覆盖新结果，空集隐藏分页。版区与动作筛选下导出 CSV，核对下载内容和筛选参数，不含分页。详情页确认置顶标记，验证抽屉出错重试、关闭与重新打开。三段脚本均无页面异常。
- `cd frontend && npx vitest run src/composables/useModerationReportsQueue.test.ts src/views/moderationAuditConcurrency.test.ts src/api/clients.moderation-audit*.test.ts src/constants/moderationAuditActions.test.ts` 通过，5 个文件共 33/33。
- 自查 delta 的三组场景，对照队列状态、治理面板与回归测试，未变更生产 API、权限、CSV、举报处置或处罚语义，无规格偏差。`openspec validate fix-report-queue-consistency --strict`、`npm run workflow:check` 和 `npm run workflow:test` 通过，6 个模块、1 个进行中变更、380 条链接、7 项文档测试。
- 前端目录运行 `npx vue-tsc --noEmit -p tsconfig.json`、`npx vue-tsc --noEmit -p tsconfig.app.json`、`npm test` 和 `npm run build` 通过。24 个文件 133/133 项通过，Vite 有既有分包体积提示。
- `dotnet build backend/src/JIssWeb.sln` 和 `dotnet build backend/tests/JIssWeb.Report.Api.Tests` 通过。按基线 CI 执行 `dotnet test --no-build`，Model 筛选 371/371、User 48/48、Report 55/55，均无跳过。未运行全部历史套件。

## 2026-12-29 归档核对

[PR #66](https://github.com/harrickheng02/jIssWeb/pull/66) 已合并至 `master`（`8be5b09`），GitHub 检查通过 3/3。未查到独立评审通过记录，保留该项待核实。已补录本地规划，[长期事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18) 保持开放，未推送远端。
