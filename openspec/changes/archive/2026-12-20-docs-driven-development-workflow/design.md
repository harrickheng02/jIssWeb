# 设计：文档驱动开发流程重构

## 上下文

项目的产品意图在 PRD/pm-plan，行为契约在 OpenSpec，施工方法主要靠 `CLAUDE.md` 的 Construction SOP 与命令提示词，进度靠 `openspec` 状态、任务勾选和提交历史。实际进度核对表明：规范驱动的骨架已存在，但缺少文章所述的「模块设计 ↔ 实现账本」双文件、证据化状态与自动制度检查；这导致任务被提前勾选、里程碑描述滞后、验证口径含混。

## 决策

### D1 分层单权威：流程、契约、设计、账本各司其职

| 文档 | 负责 | 不负责 |
| --- | --- | --- |
| `docs/development/WORKFLOW.md` | 开发流程唯一权威 | 业务规则或一次性进度 |
| `openspec/specs/<cap>/spec.md` | 已生效的行为 `SHALL/MUST/Scenario` | 施工步骤或代码架构细节 |
| `openspec/changes/<change>/` | 尚未生效的契约增量与施工计划 | 宣称现行已生效 |
| `docs/modules/<module>/design.md` | 稳定的模块边界、数据/并发/性能约束 | 逐条复制行为 spec |
| `docs/modules/<module>/ledger.md` | 已交付/进行中/缺口及证据 | 产品优先级决策 |
| `CLAUDE.md` / Cursor 规则 / 命令提示词 | 会话红线与导航、工具阶段提醒 | 与 WORKFLOW 并列的第二套流程 |

冲突时以 git/PR/CI/已归档 spec 为事实，历史文档不覆盖事实；流程文案以 WORKFLOW 为准并修旧文案。

### D2 按可交付边界划六个活跃模块，其余周边上下文暂不强行建档

- `identity`：User.Api 身份与账户，含注册护栏。
- `forum`：Model.Api 论坛域，含 AI 版主阶段一。
- `turing-arena`：Model.Api 图灵场实验域。
- `reporting`：Report.Api 只读聚合。
- `frontend`：SPA。
- `platform`：共享层、Gateway/BFF、Docker、CI、pm-sync、流程与工具；Customer/Accounting 等骨架只记录为外围上下文，投入开发前再按模板建档。

主责唯一：跨模块能力只在一个账本计「已交付」，其他账本只记录协作/依赖（如注册 change 主责 `identity`，`reporting`/`frontend` 记录其中投影/UI 部分仍随 PR 待合并）。

### D3 账本以证据定状态，不从任务勾选或里程碑文案倒推

状态固定为「已交付 / 进行中 / 待开始 / 缺口与风险」四类。只有合并 `master`、契约已进入现行 spec、验证可追溯才算已交付。PR 打开最多是进行中；`tasks.md` 的 `[x]` 是事实声明，复合任务须拆分；基线回填注明证据日期与来源，不写成本轮重跑。

### D4 闭环动作嵌入现有阶段，而非另起流程

- 接手/探索读模块地图 → design/ledger → 相关现行 spec 与 active change，并用 git/PR 校验账本。
- 提案创建或更新 change，账本登记进行中，tasks 含测试/账本/验证/归档；设计边界变化同步 `design.md`。
- 施工每个行为变更 TDD；每任务实际通过后勾选并更新账本；规格缺陷在本 change 反向校正并记录，不静默偏离；不直接改现行 spec。
- 审查 `change-review` 增查规格/设计/账本/证据一致性；PR 模板新增「规格与账本」「验证证据」「未覆盖/风险」。
- 合并后才 `/opsx:archive`，同步现行 spec，把账本移入已交付，同步 pm-plan/Issue。被回滚/放弃则不入已交付。

### D5 测试护栏采用诚实分层口径

任务级 targeted 测试 → 变更级受影响项目测试/构建 + 前端浏览器黄金路径（不可执行则记缺口）→ CI 必需 job 全绿。文章所说的「全量测试」在本仓库落为**全部门禁通过**，不是声称未入 CI 的每条历史测试都跑过：当前 `ci.yml` 的 Model 筛选、环境性 42 条、Accounting/BFF 未纳入由账本/流程如实登记。后续扩大门禁需先让测试自包含，不能删除失败测试求绿或虚报通过。

### D6 用零依赖 Node 校验器提供可执行底座

新增 `scripts/workflow/check-docs.mjs`（可导出 `checkWorkflow(root)` 供测试使用）与 `check-docs.test.mjs`（Node `node:test` 临时夹具）。检查：

1. 模块目录（`docs/modules/` 下除文件外）必须含 `design.md` 与 `ledger.md`，模块地图表格必须同时链接两者。
2. design 必需章节：目标与非目标 / 模块边界与公共接口 / 数据与一致性 / 并发与性能约束 / 规格与账本；并链接本模块 ledger 与至少一个 `openspec/specs` 契约。
3. ledger 必需章节：当前状态 / 已交付 / 进行中 / 缺口与风险 / 更新记录；并反向链接 design。
4. `docs/development`、`docs/modules` 下 Markdown 的相对链接目标存在（忽略外链/页内锚点）。
5. `openspec/changes/*`（排除 `archive`）每个 active change 名称至少被一份模块 ledger 提到，防止开工不登记。

不引入第三方依赖，避免与 pm-sync/前端依赖耦合；加入根 package scripts 与 CI 的独立 job。

### D7 当前进度的真值优先于旧记录

- `master` = `e16fb93`；当前 checkout `feat/registration-rollout-gate` 两提交、PR #56 OPEN/CLEAN/MERGEABLE、历史两项 CI 成功、OpenSpec strict valid；未合并/未归档。
- 仅纠正 `registration-rollout-gate/tasks.md` 第 7 节将「提交/推送/开 PR/CI」与「合并/归档/同步」混在一起并全部勾选的问题：拆成已发生与未发生任务；前 6 节实现勾选保持原样，其正确性由历史 CI/规范记录支持，本轮不重跑。
- `pm-plan.yaml` V0.3 描述仍列技能商店剩余，但 #35 已 closed 且 `arena-skill-shop` 现行 spec 存在；不改产品远端，只入账为漂移。开放 M3 六项照实登记为待开始/开放。
- 旧归档不一致（未勾选/缺 `.openspec.yaml`）只登记不改写。

## 数据流

```
读取模块地图 → design.md + ledger.md + 现行 specs + active change
        ↓（核对 git / PR / CI 事实）
提案：change 制品 + ledger「进行中」+ tasks（含回归/证据/归档）
        ↓
施工：TDD 测试 → 最小实现 → 实际验证 → 勾选 + 更新账本 →（规格缺陷则反向修订 change）
        ↓
review + npm run workflow:check + CI 必需 job 全绿 → PR 合并 master
        ↓
归档同步 openspec/specs → ledger「已交付」+ 证据 → pm-plan/Issue 同步
```

## 风险与取舍

| 风险 | 取舍 |
| --- | --- |
| 文档更多增加维护成本 | 设计只写稳定约束并链接 spec，不复制条款；账本每次任务小幅更新；用校验器硬检查必需结构和链接 |
| 账本仍可能被写错 | 规定证据口径 + 核对 git/PR 事实 + change-review/PR 模板；自动校验只能保证结构/覆盖，不判断语义真伪 |
| 校验器把模板/活文档误判 | 明确必需章节/链接约定；测试用临时夹具验证失败路径，不锁死正文措辞 |
| 历史文档债务阻塞新流程 | 只对新增/更新文件执行新约定；历史问题入账不一刀切重写 |
| 流程变更混入 PR #56 | 当前工作区改动未提交；交付说明要求迁移到独立分支/PR，合入前不得归档或计已交付 |

## 影响面

仅文档、提示词/规则、CI/Node 工具和 active tasks 的事实纠正；不改变运行时/API/数据。CI 新增 job 失败只反映流程文档不完整，不影响既有后端/前端 job 定义。
