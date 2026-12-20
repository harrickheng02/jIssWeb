# platform 实现账本

> 对应设计规格：[design.md](./design.md)
> 状态口径与证据规则：[WORKFLOW.md](../../development/WORKFLOW.md#31-账本状态口径)
> 基线盘点：2026-12-20；`master` = `588a725`（PR #56 合并提交），当前分支 `chore/docs-driven-workflow`（基于新 master 的流程重构提交）。

## 当前状态

- **阶段**：共享运行时、BFF/网关、容器本地依赖、CI 与 pm-sync 基线已在主线；新的文档驱动流程已提交到独立分支 `chore/docs-driven-workflow`，待推送 PR、评审合并与归档。
- **已交付基线**：共享核心、Gateway/BFF、Compose 本地栈、周边服务骨架、GitHub pm-sync、PR 模板与既有 CI 门禁均可追溯。
- **进行中**：`docs-driven-development-workflow`（本次流程重构：模块设计/实现账本双文件、流程权威文档、工具与 CI 文档门禁）。独立分支已提交、未合并未归档，不计已交付。
- **主要缺口**：验证门禁覆盖不完整（详见下）；旧规范/归档存在少量历史漂移；流程重构尚待 PR/远端 CI、评审合并。

## 已交付

> 以下为基线回填：依据现行 `openspec/specs/`、归档记录与 CI 配置，不是本轮重新执行测试。

| 能力 | 行为契约（唯一权威） | 代码入口 | 交付与验证证据 |
| --- | --- | --- | --- |
| 共享 API 基础、DDD 分层与多服务启动约定 | [shared-foundation](../../../openspec/specs/shared-foundation/spec.md)、[model-service](../../../openspec/specs/model-service/spec.md)、[report-service](../../../openspec/specs/report-service/spec.md) | [backend/src/JIssWeb.sln](../../../backend/src/JIssWeb.sln)、`backend/src/JIssWeb.Common`、`Domain`、`Application`、`Infrastructure` | 归档 `2026-04-08-multi-service-skeleton`；现行 spec 已同步；CI 构建并测试各 API/套件 |
| Gateway 与 BFF：认证 Cookie 生命周期、页面级并发聚合 | [yarp-api-gateway](../../../openspec/specs/yarp-api-gateway/spec.md)、[frontend-bff-service](../../../openspec/specs/frontend-bff-service/spec.md)、[bff-cookie-session](../../../openspec/specs/bff-cookie-session/spec.md)、[bff-page-init-bundles](../../../openspec/specs/bff-page-init-bundles/spec.md) | [BffAuthController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffAuthController.cs)、[BffForumInitController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffForumInitController.cs)、[BffMeController.cs](../../../backend/src/JIssWeb.Frontend.Bff/Controllers/BffMeController.cs) | 归档 `2026-04-08-yarp-gateway-bff-foundation`、`2026-06-21-bff-activation`；现行 spec 已同步 |
| 本地容器依赖与配置模板 | [docker-compose-project](../../../openspec/specs/docker-compose-project/spec.md)、[docker-local-dependencies](../../../openspec/specs/docker-local-dependencies/spec.md)、[docker-runtime-connectivity](../../../openspec/specs/docker-runtime-connectivity/spec.md) | [docker-compose.yml](../../../docker-compose.yml)、[.env.example](../../../.env.example) | 归档 `2026-04-08-docker-configuration`；现行 spec 已同步；2026-12-20 本轮未启动/验证容器 |
| 周边服务上下文骨架（客户/账务）与公开接口基础 | [customer-record-crud](../../../openspec/specs/customer-record-crud/spec.md)、[customer-profile-service](../../../openspec/specs/customer-profile-service/spec.md)、[accounting-service](../../../openspec/specs/accounting-service/spec.md) | `backend/src/JIssWeb.Customer.Api`、`backend/src/JIssWeb.Accounting.Api` | 归档 `2026-04-08-customer-domain-minimal-crud`、`2026-04-08-multi-service-skeleton`；这是骨架基线，不表示它们具备论坛级活跃度或已纳入当前账本模块 |
| GitHub 规划同步、PR 模板与 README 工作流说明 | [github-pm-sync](../../../openspec/specs/github-pm-sync/spec.md)、[repo-pr-merge-checklist](../../../openspec/specs/repo-pr-merge-checklist/spec.md)、[readme-workflow-section](../../../openspec/specs/readme-workflow-section/spec.md) | [scripts/github-sync](../../../scripts/github-sync/index.mjs)、[.github/pull_request_template.md](../../../.github/pull_request_template.md)、[README.md](../../../README.md) | 归档 `2026-04-11-gitee-pm-sync` 及后续 README/模板改动；现行 spec 与脚本存在；本轮流程重构只更新了 README/模板内容并延伸此约定 |
| 既有 CI 门禁与自包含回归套件（Model 筛选 / User.Api / Report.Api / Frontend） | [repo-pr-merge-checklist](../../../openspec/specs/repo-pr-merge-checklist/spec.md) 的 CI 自检约定 | [.github/workflows/ci.yml](../../../.github/workflows/ci.yml) | 2026-11 多次提交（如 `fef92dc`、`6b4770f`、`66eed99`）完善；PR #56 最终提交 `be31233` 的 Backend、Frontend 两项在 run `50608718377` SUCCESS（2026-12-20）；新增文档 job 属流程重构进行中效果 |

## 进行中

| change / 范围 | 当前事实（核对日期与来源） | 尚未完成 | 下一步 |
| --- | --- | --- | --- |
| [docs-driven-development-workflow](../../../openspec/changes/docs-driven-development-workflow/tasks.md)：以文章为纲重构流程，新增流程权威、6 个模块的 design/ledger 基线、OpenSpec/规则/PR 模板更新、校验器与 CI 文档 job | **2026-12-20 更新**：已在独立分支 `chore/docs-driven-workflow` 提交并变基到新 master（PR #56 合并后）；本地 `npm run workflow:test` 7/7、`workflow:check` 通过，OpenSpec strict valid；账本按 PR #56 已合并（待归档）与新测试证据刷新。尚未合并、未归档；现有 pre-existing 本地改动（settings/worktrees 删除）未纳入提交。 | 推送 PR、等三项 CI（含新增 Workflow docs job）通过、评审合并、归档同步现行 spec；在完成前不计已交付。 | 推送分支开 PR；通过后合并并按 `/opsx:archive` 归档，把本行移入「已交付」并记录 PR/归档/验证证据。 |

## 缺口与风险

- **门禁覆盖缺口（历史保留，未在本轮扩大范围修复）**：`ci.yml` 的 Model.Api 只跑自包含筛选；其注释明确 42 条环境性用例依赖实时 MongoDB/JWT/版主配置。`JIssWeb.Accounting.Api.Tests` 与 `JIssWeb.Frontend.Bff.Tests` 目前没有在 CI 步骤中执行。全仓库 `dotnet test` 未在本轮执行，不能称全量通过。
- **规范/历史漂移（只记录未篡改）**：`openspec/specs/github-pm-sync/spec.md` 正文仍引用旧 Gitee API，实际实现/README 已是 GitHub；3 个历史归档目录有未勾选任务（bounty-medal、hall-of-turing、experience-inheritance）；4 个旧归档缺少 `.openspec.yaml`（frontend-data-access-layering、bounty-medal、hall-of-turing、ops-dashboard）。这些不影响「以现行有效契约与 git 事实为准」，后续如清理应单开变更，勿改写历史账。
- **产品计划漂移**：V0.3 里程碑描述仍称技能商店与注册都待交付，实际技能商店已随 #35 交付、注册已随 PR #56 合并（`588a725`）；归档后须同步 pm-plan/Issue。登记项 `registration-rollout-gate` 尚未归档，见 [模块地图](../README.md#2026-12-20-进度快照)。
- **流程落地风险**：规则/提示词不是强制力，必须靠 `npm run workflow:check` + CI 文档 job + reviewers 执行；当前流程重构分支待 PR/远端 CI，历史归档/存量文档未全部按新模板重写。Docker daemon 未运行，未做容器实跑，仅完成 Compose 静态渲染校验。

## 更新记录

- 2026-12-20：首次建档；回填平台基线并登记 `docs-driven-development-workflow` 为进行中，记录验证覆盖与历史文档漂移（不篡改旧归档、不改 GitHub 规划状态）。本地校验：node:test 7 通过/0 失败；workflow:check 通过（265 链接）；OpenSpec strict 两个变更 valid；未运行产品测试或新 CI job。
- 2026-12-20（续）：PR #56 经复核修复后合并 `588a725`；流程重构提交变基到新 master 为 `ef10ec8`，刷新各模块账本到「已合并待归档」，补充本地实测（User.Api 46/46、Report.Api 42/42、前端 79/79、构建、Compose 静态校验）。流程重构仍未推送合并且未归档。
