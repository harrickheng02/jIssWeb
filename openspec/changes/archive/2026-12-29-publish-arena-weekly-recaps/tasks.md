## 1. 实现与验证

- [x] 1.1 登记边界及场景，先写 Report 集成测试，完成可公开周、相邻期、分页、内容可见性与授权隔离。
- [x] 1.2 先写本人战绩集成测试，完成仅限当前人类账号的结算汇总、异常与零战绩。
- [x] 1.3 先写 Model 公告集成测试，合入最新一期，验证置顶、上限、旧周补发与不产生重复公告。
- [x] 1.4 先写前端客户端、路由和页面测试，完成公开阅读、个人结果、入口与登录返回，覆盖切换账号和过期响应。
- [x] 1.5 扩充隔离浏览器路径，验证真实结算、首页公告、访客、本人、其他账号、窄屏、下架和旧链接。
- [x] 1.6 先验证旧接口泄露，再移除名人堂揭露者及其读取路径，确保公开档案与运营后台均无指认人或个人排名，游戏进展只返回汇总。
- [x] 1.7 先写新旧响应回归，再收紧 Vue 客户端与列表界面。核对名人堂卡片、档案和仪表盘的正常、空态和历史数据。
- [x] 1.8 在隔离浏览器中验证真实揭露和有指认样本时的名人堂、档案与运营汇总。
- [x] 1.9 完成 change-review。核对规格与非目标，必要时修订同一变更的设计和 delta，执行全量回归、构建和流程门禁，记录命令和结果并同步模块账本。

## 交付评审修正（2026-12-29）

- [x] 验证旧批次仍有待投递内容时不可见，滤除空白自白。

已运行 `ArenaWeeklyRecapTests`、`WeeklyRecapAnnouncementTests`、`ResearchWeeklyExportTests` 和 `ArenaRevealPipelineTests`。验证旧版投递中断、矛盾回执、正常空周、同作者异常自白及恢复后的访问。

## 2. 交付

- [x] 2.1 提交变更。
- [x] 2.2 创建 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 并附验证记录。
- [x] 2.3 核实 CI 和评审。
- [x] 2.4 合并至 master。
- [x] 2.5 合并后归档并同步现行规范、账本和 pm-plan / Issue。已同步 M3、V1.0 里程碑及[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)，后者保持开放。

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本批验证明细见[交付清单](../../../../docs/development/V1-RELEASE.md)。以下记录保留各轮验证时的范围。

## 本地 change-review

2026-12-29 在当前工作树核对[产品文档第 7.2 节](../../../../docs/PRD-turing-arena.md)、现行规格和本次新增或修改的五份规格。以下记录为本地自查，尚未进行 PR 评审。

| 范围 | 决定与验证位置 |
| --- | --- |
| [公开周报](specs/arena-weekly-recap/spec.md) | 只读已结束、已到公布时间、已完成投递的上海自然周。按归属周查找前后期和最新一期。只从当期挂接的帖子中核实已揭露 AI 和仍公开的正文，先去重再分页，每页最多 12 篇。撤回或无效内容不占页数。[周索引](../../../../backend/src/JIssWeb.Infrastructure/PublishedArenaWeeks.cs)、[周报查询](../../../../backend/src/JIssWeb.Report.Api/Services/ArenaWeeklyRecapService.cs)和[集成测试](../../../../backend/tests/JIssWeb.Report.Api.Tests/ArenaWeeklyRecapTests.cs)覆盖中断、补发、异常数据和空期。 |
| [静默指认](specs/arena-silent-accusation/spec.md) | 用户确认个人战绩只对本人开放，因此不发布最佳侦探。保留统一提交响应和原有奖励规则。仅通过已认证人类账号和一个完整的已公开周统计命中、误判。不接受指定账号或目标，不按钱包增减推断结果。没有逐条查询、待揭露提示或误判通知。研究导出复用有效判定条件，仍要求单独授权和小样本抑制。[接口](../../../../backend/src/JIssWeb.Report.Api/Controllers/ArenaWeeklyRecapController.cs)和[判定条件](../../../../backend/src/JIssWeb.Report.Api/Services/SettledArenaDecisions.cs)。 |
| [首页公告](specs/arena-recap-announcement/spec.md) | [公告接口](../../../../backend/src/JIssWeb.Model.Api/Controllers/ForumAnnouncementsController.cs)只读合入最新一期的站内链接，复用原置顶、排序、条数上限和公共缓存。补发旧周不会替换新周，查询失败时保留普通公告，不新增任务和逐人投递。见[公告回归](../../../../backend/tests/JIssWeb.Model.Api.Tests/WeeklyRecapAnnouncementTests.cs)。 |
| [名人堂与公开档案](specs/arena-hall-of-turing/spec.md) | 用户确认隐藏揭露者。移除 `discoveredBy`、旧代号解析器及其专用测试，公开查询不再读取判定事件。用[接口级隐私测试](../../../../backend/tests/JIssWeb.Report.Api.Tests/ArenaReadPrivacyTests.cs)比较不同人数和身份下的完整结果，覆盖损坏的历史事件。血统只解析已揭露的来源，未揭露或缺失统一为「来源未知」。原档案的「近危险时刻」仅保留未达阈值的匿名周合计。 |
| [运营游戏进展](specs/arena-ops-dashboard/spec.md) | 用户确认只保留汇总。[运营查询](../../../../backend/src/JIssWeb.Report.Api/Services/ArenaDashboardService.cs)直接计数。面板仅返回本周指认总次数、传说级猎物总数及下次揭露时间，不按人分组。删除前三名和逐个猎物的返回模型。仅授权角色可访问，其他处置队列和告警维持原有权限。名人堂、档案、游戏进展及两类周报响应均禁止缓存。 |
| 界面与会话 | [周报状态](../../../../frontend/src/composables/useWeeklyRecap.ts)隔离公开和本人请求。换周、换号、跨标签退出、历史恢复及续期失败均清理旧成绩。撤帖使末页变空时自动回到最后一页。登录和原帖只支持固定站内回跳。[展示字段](../../../../frontend/src/api/arenaPublicFields.ts)丢弃旧版身份名单及不可信的来源。缺失猎物总数时显示「—」。核对[阅读说明](../../../../docs/arena-weekly.md)及[隔离浏览器路径](../../../../scripts/e2e/weekly.mjs)。 |

### 先失败再修复

- 周报接口未实现时 38 项失败，首次周报与研究回归 75 项通过。再构造异常正文类型、缺失目标的事件，复现 2 项失败。收紧数据过滤后 77 项通过。首页公告最初 3 项失败，完成接入后公告与奖章回归 24 项通过。
- 周报前端从缺少模块到 44 项通过。导航初次回归有 7 项失败，补入撤帖回退场景后 8 个文件共 176 项通过。首次全量运行还发现[质询倒计时测试](../../../../frontend/src/views/me/MeInquiriesView.test.ts)跨过整分钟边界，固定该测试时钟后 9 项通过，未改质询业务逻辑。
- 追加隐私范围后，旧接口出现 5 项失败，涉及揭露者字段、未揭露来源、缓存及两种运营角色。执行 `dotnet test backend/tests/JIssWeb.Report.Api.Tests --no-restore --nologo --filter "FullyQualifiedName~ArenaReadPrivacyTests|FullyQualifiedName~ArenaWeeklyRecapTests|FullyQualifiedName~HallOfTuring|FullyQualifiedName~ArenaGeneration|FullyQualifiedName~ArenaDashboard"` 后 73 项通过。客户端在新旧混合响应下出现 17 项失败，修复后 5 个文件共 43 项通过。再补入会话失效，先复现 3 项失败，修复后 8 个文件共 68 项通过。

### 本地验证记录

以下为 2026-12-29 本地工作树的实际命令与结果，包括接手时尚未提交的其他在途功能。仅使用隔离数据，未操作线上账号或数据。

| 检查 | 命令和结果 |
| --- | --- |
| 后端构建 | `dotnet build backend/src/JIssWeb.sln -c Release -m:2 --nologo --no-restore` 通过，0 警告、0 错误。对 Model.Api 和 Report.Api 分别执行 `dotnet publish`，使用 `-c Release --no-restore -m:2` 输出到本地临时目录，均成功。 |
| 后端全量 | Docker 本地启用后设置 `JISS_TRENDING_BENCH=1`，用 Git Bash 执行 `bash -o igncr scripts/workflow/test-backend.sh`。Model 1,089、User 92、Report 137、Accounting 72、BFF 34，共 1,424 项通过，失败 0，跳过 0。 |
| 前端 | 在 frontend 执行 `npx vue-tsc --noEmit -p tsconfig.app.json` 和 `npx vue-tsc --noEmit -p tsconfig.json` 均通过。Node 25 本地设置 `NODE_OPTIONS=--no-experimental-webstorage`，运行 `npm test -- --maxWorkers=4`，61 个文件共 706 项通过。按 CI 端口设置运行 `npm run build -- --manifest` 和 `node ../scripts/workflow/measure-home.mjs dist`，首屏 32 个资源合计 gzip 304,545 字节。 |
| 浏览器 | 设置 `CHROMIUM_PATH` 指向本机 Chrome，执行 `npm test --prefix scripts/e2e`。末轮离线检查 4 项和四套隔离环境的 76 个 PASS 检查点均通过。另对 weekly.mjs、access.mjs、forum.mjs 执行 `node --check`。 |
| 规格与流程 | `openspec validate publish-arena-weekly-recaps --strict` 及 `openspec validate --all --strict` 均通过，共 83 项。`npm run workflow:check` 确认 7 个模块、11 个进行中变更。`npm run workflow:test` 通过 11 项。`node --test scripts/workflow/test-backend.test.mjs scripts/workflow/pull-test-images.test.mjs scripts/e2e/stack.test.mjs scripts/github-sync/milestones.test.mjs` 通过 24 项。 |
| 工作树 | `git diff --check` 和 `git diff --cached --check` 通过。另逐一检查本轮修改与新增文件的空白、换行、临时路径及 Markdown 相对链接。 |

### 浏览器验收与覆盖边界

- 通过本地 MongoDB、Redis、实际服务和合成账号恢复旧周。该周生成 13 篇自白，最新公告仍指向较新的周。访客打开原帖后返回第二页，登录后仍在第二页，本人看到 1 次命中、2 次误判、33.3%。另一运营账号只能看到自己的空战绩。撤去末页唯一可见的帖子后，旧地址回到第一页，公开数量降至 12，个人判定不变。
- 为本次恢复中有 3 次命中的 AI 补入奖章。320 像素下检查名人堂、档案的原始响应和页面，不含揭露者。另写入 4 条当周指认，390 像素下运营游戏进展只显示 4 次指认、1 位传说级猎物和下次揭露倒计时。核对跨标签退出、换号。模拟本人请求返回 401 并清除测试浏览器的刷新 Cookie，验证实际续期失败后停留在公开周报并清空战绩。
- 生产环境尚未验证。旧客户端依赖已移除的名单字段，需先更新前端并使旧缓存失效，再更新 Report 和 Model。旧服务更新前仍会向调用方发送旧字段，不能仅依赖界面隐藏。未验证实际数据量下的延迟、生产缓存更新、多实例发布或外部模型。此次不新增集合、不回填历史、不改变钱包或季度归档。
- 本记录仅为本地实现和验证。提交、PR、远端 CI、评审、合并、归档及产品计划同步仍待交付。
