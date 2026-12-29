# platform 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；本轮已合并 PR #56 `588a725`、流程重构 PR #57 `dab00d8`；归档与账本同步随本次提交入库。

## 当前状态

- **阶段**：共享运行时、BFF/网关、容器本地依赖、CI、pm-sync 与文档驱动流程均已合并并纳入现行规范。
- **已交付基线**：共享核心、Gateway/BFF、Compose 本地栈、周边服务骨架、GitHub pm-sync、PR 模板与自包含 CI 门禁；文档驱动流程、模块账本与 CI 文档校验。
- **V1.0** 本批账本登记规则和隔离回归已归档。当前维护七个模块。
- **进行中** 无。
- **主要缺口**：完整后端回归依赖 Docker，历史规范/归档存在少量漂移；流程结构校验不能替代事实与语义 review。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录与 CI 配置。历史条目不是本轮重新测试；本轮实测见文档驱动流程证据行。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 共享 API 基础、DDD 分层与多服务启动约定 | [shared-foundation](../../../openspec/specs/shared-foundation/spec.md)、[model-service](../../../openspec/specs/model-service/spec.md)、[report-service](../../../openspec/specs/report-service/spec.md) | [backend/src/JIssWeb.sln](../../../backend/src/JIssWeb.sln)、`backend/src/JIssWeb.Common`、`Domain`、`Application`、`Infrastructure` | 归档 `2026-04-08-multi-service-skeleton`；现行 spec 已同步；CI 构建并测试各 API/套件 |
| Gateway 与 BFF：认证 Cookie 生命周期、页面级并发聚合 | [yarp-api-gateway](../../../openspec/specs/yarp-api-gateway/spec.md)、[frontend-bff-service](../../../openspec/specs/frontend-bff-service/spec.md)、[bff-cookie-session](../../../openspec/specs/bff-cookie-session/spec.md)、[bff-page-init-bundles](../../../openspec/specs/bff-page-init-bundles/spec.md) | [BffAuthController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffAuthController.cs)、[BffForumInitController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffForumInitController.cs)、[BffMeController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffMeController.cs) | 归档 `2026-04-08-yarp-gateway-bff-foundation`、`2026-06-21-bff-activation`；现行 spec 已同步 |
| 本地容器依赖与配置模板 | [docker-compose-project](../../../openspec/specs/docker-compose-project/spec.md)、[docker-local-dependencies](../../../openspec/specs/docker-local-dependencies/spec.md)、[docker-runtime-connectivity](../../../openspec/specs/docker-runtime-connectivity/spec.md) | [docker-compose.yml](../../../docker-compose.yml)、[.env.example](../../../.env.example) | 归档 `2026-04-08-docker-configuration`；现行 spec 已同步；`docker compose config` 通过；2026-12-20 启动 Docker Desktop 后在隔离项目 `jissweb-smoke` 实跑 mongo/redis/user-api/report-api/gateway-api（专用卷，结束后清理），完成注册护栏运行时冒烟（见更新记录） |
| 周边服务上下文骨架（客户/账务）与公开接口基础 | [customer-record-crud](../../../openspec/specs/customer-record-crud/spec.md)、[customer-profile-service](../../../openspec/specs/customer-profile-service/spec.md)、[accounting-service](../../../openspec/specs/accounting-service/spec.md) | `backend/src/JIssWeb.Customer.Api`、`backend/src/JIssWeb.Accounting.Api` | 归档 `2026-04-08-customer-domain-minimal-crud`、`2026-04-08-multi-service-skeleton`；这是骨架基线，不表示它们具备论坛级活跃度或已纳入当前账本模块 |
| GitHub 规划同步、PR 模板与 README 工作流说明 | [github-pm-sync](../../../openspec/specs/github-pm-sync/spec.md)、[repo-pr-merge-checklist](../../../openspec/specs/repo-pr-merge-checklist/spec.md)、[readme-workflow-section](../../../openspec/specs/readme-workflow-section/spec.md) | [scripts/github-sync](../../../scripts/github-sync/index.mjs)、[.github/pull_request_template.md](../../../.github/pull_request_template.md)、[README.md](../../../README.md) | 归档 `2026-04-11-gitee-pm-sync` 及后续 README/模板改动；现行 spec 与脚本存在；本轮更新了 README/PR 模板并实际用新模板创建 PR #57 |
| 历史 CI 基线与自包含回归套件（Model 筛选 / User.Api / Report.Api / Frontend） | [repo-pr-merge-checklist](../../../openspec/specs/repo-pr-merge-checklist/spec.md) 的 CI 自检约定 | [.github/workflows/ci.yml](../../../.github/workflows/ci.yml) | 2026-11 多次提交（`fef92dc`、`6b4770f`、`66eed99`）完善；PR #56 最终提交 `be31233` 的 Backend、Frontend 在 run `50608718377` SUCCESS；PR #57 的 run `50609425200` 三 job 全绿 |
| **文档驱动开发流程（工程效能）**：流程唯一权威、六模块 `design.md`+`ledger.md`、证据化进度、闭环同步、测试护栏、零依赖校验器与 CI 文档 job | [development-workflow](../../../openspec/specs/development-workflow/spec.md) | [WORKFLOW.md](../../development/WORKFLOW.md)、[模块地图](../README.md)、[module-design.md](../../development/templates/module-design.md)、[module-ledger.md](../../development/templates/module-ledger.md)、[check-docs.mjs](../../../scripts/workflow/check-docs.mjs)、[check-docs.test.mjs](../../../scripts/workflow/check-docs.test.mjs)、[ci.yml](../../../.github/workflows/ci.yml) | PR #57 合并 `dab00d8`（最终 head `6529e34`，含首版流程 `ef10ec8`、账本刷新 `1270245`、任务状态 `6529e34`）；CI run `50609425200` 的 Backend、Frontend、**Workflow docs (ledger + links)** 全绿；本地 `workflow:test` **7/7**、`workflow:check` 通过、`openspec validate --strict` 通过；归档 [2026-12-20-docs-driven-development-workflow](../../../openspec/changes/archive/2026-12-20-docs-driven-development-workflow/tasks.md) |
| **注册护栏的跨模块交付闭环**：PR #56 复核修复（可信代理来源、面板服务端计数/人工账号口径、Compose 映射）与归档同步 | [registration-gate](../../../openspec/specs/registration-gate/spec.md)、[development-workflow](../../../openspec/specs/development-workflow/spec.md) | [docker-compose.yml](../../../docker-compose.yml)、[.env.example](../../../.env.example)、[AuthController.cs](../../../backend/src/JIssWeb.User.Api/Controllers/AuthController.cs)、[ArenaDashboardService.cs](../../../backend/src/JIssWeb.Report.Api/Services/ArenaDashboardService.cs) | PR #56 合并 `588a725`（修复提交 `be31233`）；本地 User.Api 46/46、Report.Api 42/42、前端 79/79、构建与 Compose 静态校验；归档 [2026-12-20-registration-rollout-gate](../../../openspec/changes/archive/2026-12-20-registration-rollout-gate/tasks.md)；主责证据在各模块账本 |
| 论坛规范概述校准及审计、趋势 CI 覆盖 | [development-workflow](../../../openspec/specs/development-workflow/spec.md) | [ci.yml](../../../.github/workflows/ci.yml) | [PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，[归档](../../../openspec/changes/archive/2026-12-27-clarify-forum-spec-purposes/tasks.md)，规范严格校验 72/72，Model 筛选 313/313。 |
| 含 Redis 的五项目后端回归 | [development-workflow](../../../openspec/specs/development-workflow/spec.md) | `scripts/workflow/test-backend.sh` | [PR #67](https://github.com/harrickheng02/jIssWeb/pull/67) 合并 `bc753f4`，CI 3/3，[归档与验证](../../../openspec/changes/archive/2026-12-29-full-backend-regression/tasks.md) |
| GitHub 里程碑描述同步与 Gitee 兼容 | [github-pm-sync](../../../openspec/specs/github-pm-sync/spec.md) | `scripts/github-sync/index.mjs` | [PR #68](https://github.com/harrickheng02/jIssWeb/pull/68) 合并 `eb43c83`，CI 3/3，[归档与验证](../../../openspec/changes/archive/2026-12-29-sync-github-milestone-descriptions/tasks.md) |
| 浏览器退出、BFF 撤销与隔离浏览器门禁 | [bff-cookie-session](../../../openspec/specs/bff-cookie-session/spec.md) | `BffAuthController`、`scripts/e2e` | [PR #69](https://github.com/harrickheng02/jIssWeb/pull/69) 合并 `205029f`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-unify-browser-logout/tasks.md) |
| 容器镜像预取与临时故障重试 | [development-workflow](../../../openspec/specs/development-workflow/spec.md) | `scripts/workflow/pull-test-images.sh` | [PR #72](https://github.com/harrickheng02/jIssWeb/pull/72) 合并 `1b7d152`，CI 4/4，[归档与验证](../../../openspec/changes/archive/2026-12-29-retry-transient-test-image-pulls/tasks.md) |

### V1.0 冻结范围

[PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 已于 2026-12-29 合并至 `master`（`cf121b9`）。最终提交 `3fd43cb` 的[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)及独立代码复审均通过。本模块入口包括 `scripts/workflow/check-docs.mjs`、`scripts/e2e` 和 `PublishedArenaWeeks`。工作流 11 项、脚本 24 项、发布包 76 个浏览器检查点通过。完整命令和升级验证见[交付清单](../../development/V1-RELEASE.md)。以下各条保留阶段性测试记录。

- [publish-arena-weekly-recaps](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) · [规范](../../../openspec/specs/arena-weekly-recap/spec.md) Model 和 Report 共用公开周查询。实际 BFF 会话验证跨标签切换与续期失败。后端 1,424 项、四套隔离浏览器、构建、OpenSpec 和工作流检查通过。
- [open-agent-and-research-access](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) · [规范](../../../openspec/specs/external-agent-access/spec.md) 共享人类账号策略、独立 Agent 示例和四套隔离浏览器环境已就绪。后端 1,378 项、前端 634 项、示例 4 项和 66 个浏览器检查点通过。
- [complete-detective-skills](../../../openspec/changes/archive/2026-12-29-complete-detective-skills/tasks.md) · [规范](../../../openspec/specs/arena-skill-shop/spec.md) 为业务回归补齐 Windows 的离线 Bash 检查和高并发环境下的测试隔离，不修改线上限流配置。
- [check-active-ledger-entries](../../../openspec/changes/archive/2026-12-29-check-active-ledger-entries/tasks.md) · [规范](../../../openspec/specs/development-workflow/spec.md) 校验活动变更是否在账本“进行中”章节登记。本地工作流测试 11/11，已归档。

## 进行中

无。

## 缺口与风险

- [V1.0 交付](../../development/V1-RELEASE.md)使用隔离数据和本机回环服务。发布包以测试配置运行，未实测生产代理、HTTPS、日志脱敏、真实邮件或外部模型、多实例升级和真实数据规模。旧版客户端需要刷新资源，旧版 Report 仍会发送名单。启用对外接入前须核实全部实例已更新。
- **后端运行依赖**：完整门禁需要 Docker、Testcontainers 镜像以及 Linux x64 兼容库。上游包变更时需重新核对签名索引和摘要。仓库外若有从 CI 文件提取旧筛选条件的脚本，须改用统一入口。
- **容器与浏览器验证边界**：隔离 Compose 栈已验证注册 API 和仪表盘投影。[PR #60 验证记录](../../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)另记录注册、仪表盘和屏蔽词管理的 Chrome 验收以及真实 Redis 下的重复发帖拦截。PR #69 已将[隔离浏览器回归](../../../scripts/e2e/README.md)纳入 CI。原验证主机的临时栈清理结果未核实。
- **规范/历史漂移**：PR #68 已同步双后端契约。PR #66、#67 未查到独立评审通过记录，另有 5 个旧归档目录存在未勾选项（forum-report-governance-full、bounty-medal、hall-of-turing、experience-inheritance、fix-arena-report-raw-responses）；4 个旧归档缺少 `.openspec.yaml`（frontend-data-access-layering、bounty-medal、hall-of-turing、ops-dashboard）。这些不影响「以现行有效契约与 git 事实为准」，后续如清理应单开变更。
- **规范校验**：草稿、搜索、软删除三份 Purpose 已补全。逐字核对三份 Requirements 未改动，当时的 72 份规范严格校验全部通过。
- **流程落地风险**：规则/提示词不是强制力，必须靠 `npm run workflow:check` + CI 文档 job + reviewers 执行；校验器只验证结构/链接/active change 登记，不判断叙述真实性。历史归档/存量文档未全部按新模板重写。
- **规划推送验证边界** 2026-12-29 已在 GitHub 实际同步两项里程碑描述和一个开放事项。预览不读取远端差异，操作前须核对远端是否发生变动。未演练限流、并发编辑或 Gitee 同步。
- **历史工作区**：2026-12-20 盘点记录了当时未纳入提交的改动（`.claude/settings*.json` 修改、两个 `.claude/worktrees/agent-*` 删除记录、未跟踪 `.workbuddy*`/`graphify-out`），未纳入本轮任何提交；后续清理需单独确认。

## 更新记录

- 2026-12-20 旧版 `pm:push` 更新 18 个 Issue，已有里程碑未更新。V0.3/V1.0 描述本次已通过 GitHub API `PATCH` 核对同步；同时修正 `pm-plan.yaml` 中未引用块标量导致 ` #36` 起被当 YAML 注释截断的问题（改为 `>-` 折叠块，解析后 V0.3 204 字、V1.0 213 字与远端一致）。
- 2026-12-20：首次建档；回填平台基线并登记 `docs-driven-development-workflow` 为进行中，记录验证覆盖与历史文档漂移。本地校验：node:test 7 通过/0 失败；workflow:check 通过；OpenSpec strict 两个变更 valid。
- 2026-12-20（续一）：PR #56 经复核修复后合并 `588a725`；流程重构提交变基到新 master 为 `ef10ec8`，刷新各模块账本到「已合并待归档」，补充本地实测。
- 2026-12-20（续二）：PR #57 合并 `dab00d8`，CI `50609425200` 的 Backend、Frontend、Workflow docs 三项全绿；`docs-driven-development-workflow` 归档为 `2026-12-20-docs-driven-development-workflow`，现行 `development-workflow` 规范生效；本项移入「已交付」。
- 2026-12-20（续三）：`registration-rollout-gate` 已归档并同步现行 `registration-gate`，identity/reporting/frontend 账本移入已交付；`pm-plan.yaml` V0.3/V1.0 描述改为折叠块并同步全部交付进度（`npm run pm:push` 更新 18 个 Issue；已有里程碑 description 经 GitHub API PATCH 并与本地逐字核对一致，记录工具缺口）。`openspec list` 无 active change；`workflow:check` 通过（六模块成对、0 active change、链接全部可解析）。
- 2026-12-20（续四·运行时冒烟）：启动 Docker Desktop 后构建并启动隔离项目 `jissweb-smoke`（专用卷 `jissweb_smoke_*`；`REGISTRATION_ENABLED=true`、`DAILY_CAP=4`、`PER_IP_DAILY_CAP=2`，临时关闭 SMTP/CAPTCHA）。两个独立客户端容器（172.18.0.7/.8）经网关：状态初始 enabled=true/remaining=4；A 成功 2 个后第 3 个 429 `REGISTRATION_DAILY_CAP_REACHED` 且 `Retry-After:17723`；B 仍可成功 2 个，第 3 个因全局上限 429；状态 remaining=0。持管理员 JWT 读 Report 仪表盘 registration=`available:true,enabled:true,todayRegistered:4,todayVerified:0,pendingVerification:4,dailyCap:4,remainingToday:0`。证明不同来源 IP 独立配额、全局上限与面板口径在真实容器链路成立；已清理冒烟容器/网络/专用卷，未触碰既有 `jissweb_mongo_data`。浏览器视觉验收仍未做。
- 2026-12-20（续五）：#28 行为信号实现经安全复核加固来源 IP 后 PR #58 合并 `fc21252`，CI run `50618796795` 三项全绿；归档 `2026-12-20-forum-anti-spam-behavior-signals`，Issue #28 closed、父 #24 open（仅余 #29）；forum 账本移入已交付。
- 2026-12-20（续六）：#29 屏蔽词运营化经复核修复（全局版主 scope 权限、迁移 marker/逐词 upsert、前端 API 错误映射）后 PR #59 合并 `4316cd5`，CI run `50620627078` 的 Backend、Frontend、Workflow docs 三项全绿；归档 `2026-12-20-forum-blocked-words-operational`，现行 `forum-blocked-words-registry` 生效。Issue #29 与父 #24 均已 closed（剩余开放 Issue #6/#9/#18 属其他规划项），`pm-plan.yaml` 双向状态与 M3 治理里程碑 description 已通过 GitHub API 更新并逐字核对一致；当前变更见下。最终本地复跑 Model 276、User 48、Report 42、前端 88 测试与构建、workflow/openspec/diff/compose 校验通过；浏览器视觉黄金路径仍未做。
- 2026-12-27：复核 PR #60 的 CI 运行 `50624906013` 和合并提交 `cdaf212` 的运行 `50625093075`，三项检查均成功。详细命令和范围见[PR #60 验证记录](../../../openspec/changes/archive/2026-12-27-fix-arena-report-raw-responses/tasks.md)。
- 2026-12-27：登记三处历史 Purpose 告警，扩展 Model 门禁覆盖趋势和审计，合并前本地筛选 313/313 通过。
- 2026-12-27：[PR #62](https://github.com/harrickheng02/jIssWeb/pull/62) 合并 `38c692c`，同步论坛规范概述校准及审计、趋势 CI 覆盖。验证命令、范围与限制见上方归档。
- 2026-12-27 本地回归。按 [ci.yml](../../../.github/workflows/ci.yml) 的筛选条件运行 Model.Api，纳入九个论坛测试类后为 371/371，原 313 项保留。在 Docker 可用的环境逐个执行 `dotnet test backend/tests/JIssWeb.<项目>.Tests`，不加筛选的 Model.Api 542、User.Api 48、Report.Api 55、Accounting.Api 28、Frontend.Bff 24 均通过，无跳过。故障复现和隔离措施见[论坛账本](../forum/ledger.md)。
- 2026-12-27：登记后端五项目回归门禁，核对旧筛选表达式、Docker 依赖与兼容库来源。
- 2026-12-27：后端入口回归先失败 3 项，新增统一脚本后 3/3 通过。三个 Actions 固定至 Node 24 版本，开源依赖经摘要核验，actionlint 1.7.9 检查通过。
- 2026-12-27：本地运行与 Actions 相同的后端步骤，Model 542、User 48、Report 55、Accounting 28、BFF 24，共 697/697，0 跳过。Redis 子集 4/4 单独复核，零发现按预期失败。解决方案构建 0 警告 0 错误，前端 120/120、类型检查与构建通过，文档工具 7/7。命令和验证边界见[任务证据](../../../openspec/changes/archive/2026-12-29-full-backend-regression/tasks.md)。
- 2026-12-27：提交 `6349dd6` 取消跟踪两个无映射的 `.claude/worktrees/` Git 链接，未改用户工作树文件。独立检出实测 `git submodule status` 和 `git submodule foreach --recursive true` 均从退出码 128 恢复为 0。VS Code 的 DotRush 与 .NET 配置均解析到仓库内的 `backend/src/JIssWeb.sln`。本轮未变更应用和测试，回归数量以 `38a8fe7` 基线为准。
- 2026-12-27 GitHub 里程碑描述同步通过离线回归。基线 3/12，补齐分页失败、异常响应和关联保护后 15/15。接入 workflow-docs 后，在清空凭据的环境使用缓存安装依赖并重跑 15/15。命令和证据见[规划同步任务](../../../openspec/changes/archive/2026-12-29-sync-github-milestone-descriptions/tasks.md)。
- 2026-12-29：归档 #67–#69、#72。#76 的共享 JWT 校验配合[身份模块](../identity/ledger.md)的范围签发。模块地图曾报告零项，归档前实际有 14 项，已改用实时清单。
- 2026-12-29：补测历史记录、相似名称及围栏示例误判，修复前 3 项失败。修复后 `npm run workflow:test` 11/11，`npm run workflow:check` 通过，`openspec validate --all --strict` 73/73。详见[本轮验证](../../../openspec/changes/archive/2026-12-29-check-active-ledger-entries/tasks.md)。
- 2026-12-29 五个后端项目共 1,032 项通过，含十万帖基准。离线验证 24 项通过，覆盖镜像准备、测试入口、规划同步和隔离浏览器栈。见[本地记录](../../../openspec/changes/archive/2026-12-29-complete-detective-skills/tasks.md)。
- 2026-12-29 [外部 Agent 与研究授权](../../../openspec/changes/archive/2026-12-29-open-agent-and-research-access/tasks.md) 接入授权联测纳入浏览器回归。Docker 后端五项目 1,378 项无跳过，Model 和 Report 的 Release 构建通过。示例离线检查 4 项、四套隔离环境 66 个检查点通过。仅使用合成账号和测试数据。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 登记提案，尚未实现。Model 和 Report 共用判断已投递周的只读查询，BFF 沿用公告字段，浏览器回归核对匿名与个人数据隔离。
- 2026-12-29 [图灵场周报](../../../openspec/changes/archive/2026-12-29-publish-arena-weekly-recaps/tasks.md) 已本地验证，待提交与评审。Model 和 Report 共用公开周查询。实际 BFF 会话验证跨标签切换与续期失败。后端 1,424 项、四套隔离浏览器、构建、OpenSpec 和工作流检查通过。
- 2026-12-29 [V1.0 功能冻结](../../development/V1-RELEASE.md)。从 `a5fffab` 到 `a37de28` 分 10 次提交，工作树导出内容与最后提交的 Git 树相同。按锁文件安装依赖，Debug 和 Release 构建均无警告或错误。后端五项目 1,424 项、前端 706 项、两套类型检查、前端生产构建和七服务发布通过。标准浏览器回归包含 4 项离线测试及 76 个检查点，另在临时副本中切到七服务的发布目录及静态 dist，沿用隔离配置和原业务断言，76 个检查点逐项一致。临时归档演练的 62 条需求均有唯一对应，正式归档待合并。提交钩子生成的本机索引已排除。
- 2026-12-29 已提交 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80)，核对目标分支为 `master`、实现和本地验收记录相符。远端检查与评审按实际结果跟进，未归档。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80) 复审回归。Debug、Release 和七服务发布通过，后端五项目 1,480 项均通过，含十万帖基准。升级时先启动 Accounting，未核实的旧周不入账。重启后只有已投递的旧周奖励到账，详见[交付记录](../../development/V1-RELEASE.md)。
- 2026-12-29 [PR #80](https://github.com/harrickheng02/jIssWeb/pull/80)（`cf121b9`）所涉变更已归档，[四项远端检查](https://github.com/harrickheng02/jIssWeb/actions/runs/52514242428)均通过。工作流 11 项、脚本 24 项、发布包 76 个浏览器检查点通过。
- 2026-12-29 在合并提交 `cf121b9` 上归档 11 项变更，核对 26 份相关规范中的 63 条需求、213 个场景。`openspec validate --all --strict` 通过 79 项。使用 `npm run pm:push -- -- --plan <本次同步清单>` 仅更新 [M3](https://github.com/harrickheng02/jIssWeb/milestone/6)、[V1.0](https://github.com/harrickheng02/jIssWeb/milestone/10) 和[长期治理事项 #18](https://github.com/harrickheng02/jIssWeb/issues/18)。推送前比对旧值，推送后回读核对全部 10 个里程碑的描述及 #18 的标题、正文、标签、归属和开放状态。17 个已关闭事项未列入推送。
