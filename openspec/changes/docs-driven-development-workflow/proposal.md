# 提案：文档驱动、账本追踪与测试护栏的开发流程重构

## 背景

仓库已有 OpenSpec 行为规范、产品端 pm-plan、施工 SOP、change-review 和 CI，但 2026-12-20 盘点发现流程仍依赖分散的文字，且「文档写什么」与「实际做到哪」已出现漂移：

1. 没有模块级「设计规格 ↔ 实现账本」双文件。新人或新会话只能从数万字规范、归档目录与提交历史拼出进度，容易重复开发或高估完成度。
2. `registration-rollout-gate/tasks.md` 把尚未发生的合并、归档、同步勾为完成；`pm-plan.yaml` 的 V0.3 描述仍把已交付的技能商店列为剩余。没有单一、可核验的进度口径。
3. 流程散落在 `CLAUDE.md`、`README.md`、`.claude/commands`、`.cursor`、OpenSpec 配置，重复且部分互相矛盾（例如「全量测试」与实际 CI 筛选口径）。
4. 流程更新缺少自动校验；规格/归档/提示词一致性只能靠人工记忆。

依据用户指定文章《AI 开发大型项目的经验——文档驱动、账本追踪与测试护栏》（HarrickHeng，2026-11-17，https://www.bilibili.com/opus/1271047922937495559 ），本项目采用其三条核心机制：**唯一设计规格权威、按模块实时更新的实现账本、锁死回归的测试护栏**，不照搬文章的技术栈。

## 目标

- 建立流程唯一权威 `docs/development/WORKFLOW.md`，明确「一种事实只有一个权威来源」与产品意图、行为契约、模块设计、实现账本之间的边界。
- 为当前六大活跃模块建立成对的 `design.md` + `ledger.md`，按真实 git/PR/CI/spec 证据回填 2026-12-20 基线；把注册护栏如实记为进行中。
- 把「探索 → 提案 → 施工 → 审查/验证 → 合并 → 归档/同步」的账本与规格更新动作接入 OpenSpec 提示词、AI 会话手册、Cursor 规则、PR 模板。
- 将「每完成实现即更新账本、未合并不得算已交付、发现规格缺陷在同一变更反向修正、行为变更必须有回归测试、门禁未全绿不得宣称完成、验证覆盖边界必须如实记录」写成可检查的契约。
- 提供零依赖校验器与测试，并接入 CI：检查模块双文件、必需章节、本地相对链接、active change 是否有账本登记；测试覆盖通过/失败夹具。
- 校正当前 active change 被错误勾选的任务状态（只改与实际不符的勾选，不改产品范围或代码）。

## 非目标

- 不实现任何新论坛/图灵场/身份/前端业务功能，不改注册护栏产品代码，不合并或推送 PR #56。
- 不替产品端修改或推送 `pm-plan.yaml` 的里程碑/Issue；只把已核对的漂移写入账本。
- 不重写全部历史归档/旧规范来掩盖历史问题；不回改旧规范正文（记录为缺口，由后续变更处理）。
- 不新增浏览器 E2E、Accounting/BFF CI 覆盖或修复环境性测试；仅诚实记录当前测试护栏边界。
- 不替代 OpenSpec、pm-plan、change-review 或既有 skill 框架；它们是流程工具，本重构只统一其文档权威与同步动作。

## 方案要点

### 单权威 + 双文件

`docs/modules/<module>/design.md` 写「应该怎么做」，`ledger.md` 写「已经做到哪、证据是什么」；模块地图做秒级进度入口；`WORKFLOW.md` 是「怎么做开发」唯一权威，其他文件只导航。

### 证据化状态

「已交付」= 合并 `master` + 行为契约已进入 `openspec/specs/` + 验证证据可追溯；分支/PR 只能记「进行中」。勾选 `- [x]` 等同声明已完成，复合任务必须按事实拆分。基线回填注明不是本轮重跑。

### 闭环与测试护栏

提案即在账本登记进行中；每个实现任务验证后同步账本；规格缺陷在本 change 内反向修订并记录；合并后归档/同步 spec 与账本；CI 增加文档/账本校验 job。正确区分「必须通过的项目门禁」与「未被门禁执行的历史/环境性用例」，禁止把未运行写成通过。

### 自动校验

根脚本 `workflow:check`、`workflow:test`；Node 内置模块零依赖实现；CI 新 job 执行两者。

## 影响

- **流程文档/账本**：新增 `WORKFLOW.md`、两个模板、模块地图与 6 组模块设计/账本；更新 README 与 CLAUDE 会话手册。
- **工具配置**：更新 `openspec/config.yaml`、`.claude/commands/opsx/*`、`.cursor/commands/opsx-*` 与对应 OpenSpec skills、change-review checklist、`.cursor/rules/development-workflow.mdc`、PR 模板。
- **工具/CI**：新增 `scripts/workflow/check-docs.mjs` 与测试、根 `package.json` 脚本、`.github/workflows/ci.yml` 文档校验 job。
- **产品代码/运行时**：无变化；仅将 `registration-rollout-gate/tasks.md` 第 7 节失真勾选改为真实未完成状态。

## 验收

- `npm run workflow:check` 通过，报告模块数、active change 覆盖与链接；`npm run workflow:test` 覆盖缺失双文件、缺章节、断链、未登记 active change 的失败用例。
- `openspec validate docs-driven-development-workflow --strict` 通过。
- 账本准确反映：注册护栏 PR #56 OPEN → 进行中；V0.3 仅剩该项；技能商店已交付；V1.0 余项未开始；测试覆盖边界明确。
- 所有被声明为完成的实现任务有实际文件与验证证据；所有未发生的提交/PR/合并/归档保持未勾选，不计入已交付。
