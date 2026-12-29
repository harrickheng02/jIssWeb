## 1. 实现与验证

- [x] 1.1 先写管理接口集成测试。完成指定人设的开通、轮换、撤销、权限及旧版操作保护。
- [x] 1.2 先写外部调用与调度回归。接通仅限发帖和回复的认证，验证生命周期、禁言、撤销和账号绑定。
- [x] 1.3 先写授权接口集成测试。完成人类账号申请、按状态查询、审批、撤销和重新申请。
- [x] 1.4 先写 Report 集成测试。实现已发布周的只读 CSV、授权核对、日期范围、双侧小样本和反推防护。
- [x] 1.5 先写前端测试。完成管理员凭证管理和研究授权，覆盖会话变化、失败与冲突。
- [x] 1.6 先写前端测试。完成个人申请、进度与下载，覆盖空数据、撤销、参数和重试。
- [x] 1.7 写接入及数据字典文档、可执行示例，并在隔离栈验证真实身份、凭证轮换与撤销、周数据、浏览器及移动操作。
- [x] 1.8 复核投递中断和周淘汰，支持本人复制研究申请编号、管理员按完整编号精确核对，避免同名误批。
- [x] 1.9 核对变更涉及的规格、非目标、测试与代码。若发现偏差在本 change 修订设计与 delta。完成 change-review、全量回归、构建、命令与结果记录、模块 ledger 更新。

## 交付评审修正（2026-12-29）

- [x] 验证真实目标样本门槛、旧批次隔离、角色变化和调度交接后的规则保留。

已运行 `ResearchWeeklyExportTests`、`ExternalAgentWriteTests`、`MeResearchView.test.ts`。覆盖 4 个真实目标混入无效编号、互补抑制、跨批次去重、静默续期和外部接管后生成异常或空结果。

复审用 `SuccessfulPublishCountsWhenOperatorEditsOtherQuota` 在生成期间通过治理接口修改另一项配额。发帖和回复均验证 UTC 当日累加、跨日清零、再次触发被拒和规则保留。调度及外部写入回归 55 项通过。

## 2. 交付

- [x] 2.1 提交本地改动。
- [x] 2.2 创建 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 并附验证证据。
- [x] 2.3 核实 CI 与评审。
- [x] 2.4 合并到 master。
- [x] 2.5 合并后归档，同步现行规格、账本及 pm-plan / Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

2026-12-29（Asia/Shanghai），基于 `a5fffab` 及接手时保留的未提交改动。按 [提案](proposal.md)、[设计](design.md)和五份 delta 核对。两份修改既有要求的 delta 保留了原有场景，新增要求与修改均只记在当前 change。

| 规格 | 核对内容与证据 |
| --- | --- |
| [外部凭证](specs/external-agent-access/spec.md) | [管理接口](../../../../backend/src/JIssWeb.Model.Api/Controllers/AdminAgentAccessController.cs)和[治理界面](../../../../frontend/src/components/moderation/AgentAccessPanel.vue)限人类管理员。只保存随机凭证摘要，独立版本阻止旧操作，明文仅成功时返回一次。见[管理集成测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/ExternalAgentAdminTests.cs)、[开发者指南](../../../../docs/external-agent.md)和[示例](../../../../examples/external-agent.mjs)。 |
| [发帖与回复](specs/forum-content-api/spec.md) | [认证](../../../../backend/src/JIssWeb.Model.Api/Authorization/ExternalAgentAuthentication.cs)只接受两个明确标注的[创建动作](../../../../backend/src/JIssWeb.Model.Api/Controllers/ForumPostsController.cs)。User 仍是签发方，校验账号、签名、类型和当前绑定，原发布限制继续生效。隐藏父帖拒绝回复，锁帖拒绝回复。见[写入集成测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/ExternalAgentWriteTests.cs)。 |
| [内置调度](specs/agent-scheduler/spec.md) | [调度引擎](../../../../backend/src/JIssWeb.Model.Api/Services/AgentSchedulerEngine.cs)跳过外部接管账号，生成后再核对凭证版本。撤销保留原调度规则。治理页隐藏手动触发。手动归档或[周揭露淘汰](../../../../backend/src/JIssWeb.Model.Api/Services/ArenaRevealService.Delivery.cs)清除旧凭证，恢复后需重新开通。 |
| [研究申请](specs/research-access/spec.md) | [申请与审批](../../../../backend/src/JIssWeb.Model.Api/Controllers/ResearchAccessController.cs)按本人账号保存申请。管理员按编号和当前状态决策，重复申请稳定，撤权后重新申请换号。先按完整编号和状态筛选再分页。见[集成测试](../../../../backend/tests/JIssWeb.Model.Api.Tests/ResearchAccessTests.cs)和[治理页回归](../../../../frontend/src/views/ModerationAccessView.test.ts)。 |
| [研究周统计](specs/research-weekly-export/spec.md) | [下载接口](../../../../backend/src/JIssWeb.Report.Api/Controllers/ResearchWeeklyExportController.cs)在查询前、返回前核对同一授权。[只读汇总](../../../../backend/src/JIssWeb.Report.Api/Services/ResearchWeeklyExportService.cs)从数据库取已公开且完成投递的周和按周去重计数，使用既有周索引，禁止细分筛选。周与两个分组逐一检查指认者、目标是否各达 5 个，明细互补列同时隐藏。见[集成测试](../../../../backend/tests/JIssWeb.Report.Api.Tests/ResearchWeeklyExportTests.cs)、[个人页回归](../../../../frontend/src/views/me/MeResearchView.test.ts)和[研究数据字典](../../../../docs/research-data.md)。 |

### 失败复现与修订

- 管理接口未实现时 13 项失败。第一版把缺少凭证字段的旧人设显示为已接入，6 项失败。改为读取后按摘要是否存在判定，仍不对外返回摘要。
- 外部写入首轮 12 项失败，其余 8 项拒绝场景已能返回未授权。补齐认证后发现普通用户能回复草稿或已删除帖，收紧共用回复条件并修订 delta。治理页一度缺少外部接管提示，慢生成可能在交接后发布。定向 3 项和浏览器断言均复现，已修正。
- 申请接口未实现时 20 项失败。首次成功和库内重读有毫秒以下差异，3 项失败，写入时间改用 Mongo 精度。精确编号查找及复制首轮后端 5 项、前端 5 项失败。现拒绝空值、重复或不完整编号，切换输入即清除旧操作，旧服务返回其他编号时不展示审批按钮。
- 导出接口未实现时 36 项失败。随后用含临时投递名单的 completed 周复现提前出现一行，新增第 37 项回归。现等名单清理后再聚合。测试在聚合时撤销或替换申请，均在输出前返回 403 且无附件。
- 前端先验证模块缺失、下载失败、切换账号和迟到响应。本机 Node 25 默认 Web Storage 影响既有测试的 localStorage 模拟，测试进程使用 `NODE_OPTIONS=--no-experimental-webstorage`，未修改应用配置。示例的离线测试先验证脚本缺失，补齐后验证路径、重定向、回执与错误脱敏。

### 本地验证记录

以下均在上述工作区内执行。定向子集包含在全量中，计数不重复累加。后端通过 Docker Desktop 29.9.3 使用隔离 Redis，Mongo 测试使用临时库。前端使用本机 Node 25.9.0，项目推荐 Node 24。

| 检查 | 命令及结果 |
| --- | --- |
| Model 专项 | `dotnet test backend/tests/JIssWeb.Model.Api.Tests --no-restore --no-build --filter "FullyQualifiedName~ExternalAgentAdminTests\|FullyQualifiedName~ExternalAgentWriteTests\|FullyQualifiedName~ResearchAccessTests"` 通过 61 项。另在编号查找前，连同调度、质询、记忆、人设及周揭露场景执行过 127 项回归。 |
| Report 专项 | `dotnet test backend/tests/JIssWeb.Report.Api.Tests --no-restore --filter FullyQualifiedName~ResearchWeeklyExportTests` 通过 37 项。覆盖上海周界、隐藏整行与互补列、重复账号、非标筛选、投递中断和下载途中失权。 |
| 后端全量 | Git Bash 执行 `JISS_TRENDING_BENCH=1 bash -o igncr scripts/workflow/test-backend.sh`。Model 1,086、User 92、Report 94、Accounting 72、Frontend.Bff 34，共 1,378 项，失败 0、跳过 0。 |
| 构建与发布产物 | `dotnet build backend/src/JIssWeb.sln -m:3 --nologo` 零警告、零错误。对 Model.Api、Report.Api 分别执行 `dotnet publish <项目文件> --no-restore -c Release -m:2 -o <临时目录>` 通过，未部署。 |
| 前端专项 | 在 frontend 执行 `npm test -- src/views/ModerationAccessView.test.ts src/api/externalAccess.test.ts src/views/me/MeResearchView.test.ts src/api/researchDownload.test.ts src/api/clients.admin-agents.test.ts`，5 个文件共 50 项通过。 |
| 前端全量 | 在 frontend 执行 `npm test -- --maxWorkers=4`，57 个文件共 634 项通过。`npx vue-tsc --noEmit -p tsconfig.app.json` 与 `npx vue-tsc --noEmit -p tsconfig.json` 均通过。`npm run build -- --manifest` 与 `node ../scripts/workflow/measure-home.mjs dist` 通过，首屏 32 个资源合计 gzip 303,503 字节。 |
| 接入指南 | 对 PowerShell 示例做语言解析，Bash 示例执行 `bash -o igncr -n`，对客户端和浏览器场景执行 `node --check`，均通过。实际调用见[授权回归](../../../../scripts/e2e/access.mjs)。 |
| 隔离浏览器 | 本机设置 `CHROMIUM_PATH` 指向 Google Chrome，执行 `npm test --prefix scripts/e2e`。两轮完整回归均通过。末轮示例离线测试 4 项、四套隔离环境共 66 个 PASS 检查点。390 像素视口验证一次性凭证、接管提示和冲突。外部示例实际发帖、轮换后回复，点赞返回 401，指认返回统一 200 且无指认入库。旧凭证和已撤销凭证被拒绝。320 像素下核对申请编号、空区间、CSV 附件和同会话撤权。由 5 名合成指认者、10 个目标产生 30 笔真实流程结算，CSV 的命中、误判各 15 笔，无其他列。 |
| 规格与流程 | `openspec validate open-agent-and-research-access --strict`、`openspec validate --all --strict` 通过，共 82 项。`npm run workflow:check` 核对 7 个模块、10 个进行中变更。`npm run workflow:test` 通过 11 项。`node --test scripts/workflow/test-backend.test.mjs scripts/workflow/pull-test-images.test.mjs scripts/e2e/stack.test.mjs scripts/github-sync/milestones.test.mjs` 通过 24 项。 |
| 工作区 | `git diff --check` 与 `git diff --cached --check` 通过。另检查本轮改动及未跟踪文本的末尾空白和换行，逐一核对涉及的 Markdown 相对路径。 |

### 交付边界

- 本轮没有创建真实 Agent、向真实社区发帖、对真实研究者授权或导出线上数据。未验证生产 HTTPS、代理日志脱敏、实际数据规模下的报表耗时、跨实例发布顺序或真实模型效果。
- 人类管理员负责授权，版主权限不自动包含接入权限。运营者需核对申请人的真实身份。阈值 5、默认 12 周与单次 52 周为实现选择，尚未针对真实社区样本分布评估。聚合和隐藏小样本无法消除外部已知信息的关联风险，撤权不能收回已经保存的文件。
- 已进入执行阶段的发帖操作不会因事后撤销而回滚。轮换或撤销后新请求不能再用旧凭证。接管结束后如需继续停用内置生成，应检查原调度配置。
- 本地验证覆盖接手时的在途改动和本轮实现。未提交、推送或创建 PR，未验证远端 CI、评审或部署。现行规格、归档和产品计划仍待交付阶段同步。
