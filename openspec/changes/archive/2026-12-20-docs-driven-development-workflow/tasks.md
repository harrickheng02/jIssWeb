# 任务：文档驱动、账本追踪与测试护栏的流程重构

## 1. 进度基线与双文件

- [x] 1.1 核对 `master`/当前分支/PR #56/CI、OpenSpec 列表与 strict 校验、`pm-plan.yaml`、GitHub 开放 Issue、归档与工作树，记录 2026-12-20 真实基线
- [x] 1.2 新增 `docs/modules/README.md` 模块地图与 `identity`、`forum`、`turing-arena`、`reporting`、`frontend`、`platform` 六组 `design.md` + `ledger.md`
- [x] 1.3 账本登记 `registration-rollout-gate` 为进行中；把其 `tasks.md` 第 7 节失真的合并/归档/同步勾选拆为真实状态；登记 V0.3 描述漂移与测试覆盖缺口

## 2. 流程权威与会话入口

- [x] 2.1 新增 `docs/development/WORKFLOW.md`（流程唯一权威）、`docs/development/templates/module-design.md`、`module-ledger.md`
- [x] 2.2 更新 `CLAUDE.md` 的流程/文档章节与 `README.md` 第四部分，指向流程权威与新闭环
- [x] 2.3 更新 `openspec/config.yaml` 的 context/rules，要求 design/ledger 同步与回归证据
- [x] 2.4 更新 `.claude/commands/opsx/*`、`.cursor/commands/opsx-*` 及对应 OpenSpec skills；新增 `.cursor/rules/development-workflow.mdc`；更新 change-review 检查项
- [x] 2.5 更新 `.github/pull_request_template.md`：规格与账本、验证证据、未覆盖/风险

## 3. 自动校验与 CI

- [x] 3.1 新增零依赖 `scripts/workflow/check-docs.mjs`：模块双文件、必需章节、相对链接、索引、active change 账本覆盖
- [x] 3.2 新增 `scripts/workflow/check-docs.test.mjs`（node:test + 临时夹具）覆盖通过、缺文件、缺章节、断链、未登记 change
- [x] 3.3 根 `package.json` 增加 `workflow:check` / `workflow:test`；`.github/workflows/ci.yml` 增加文档校验 job

## 4. 验证与交付

- [x] 4.1 本地运行 `npm run workflow:test`（7 passed）、`npm run workflow:check`（6 模块成对、2 个 active change 已入账、265 条相对链接可解析）、`openspec validate docs-driven-development-workflow --strict`（valid），核对全部相对文档链接与必需章节
- [x] 4.2 自查：不改运行时/产品代码；未把进行中写为已交付；未修改/推送远端 pm-plan、Issue、PR #56；确认未提交的本地改动隔离方式并写入交付说明（工作区改动未提交，须迁移至独立分支/PR，不能随 #56 推送）
- [x] 4.3 整理到独立分支 `chore/docs-driven-workflow` 并提交、开 PR #57；CI run `50609425200` 的 Backend、Frontend、Workflow docs 三项全绿；2026-12-20 合并到 `master`，merge commit `dab00d8`
- [x] 4.4 2026-12-20 合并后已归档为 `openspec/changes/archive/2026-12-20-docs-driven-development-workflow`，同步现行 [development-workflow](../../../../openspec/specs/development-workflow/spec.md)；platform 账本已移入已交付并记录 PR #57 / CI / 归档证据
