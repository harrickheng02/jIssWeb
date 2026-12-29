# JIssWeb 开发流程

> **状态**：生效
> **适用范围**：本仓库全部产品、工程与文档变更；AI 代理与人类开发者同样适用。
> **流程依据**：[《AI 开发大型项目的经验——文档驱动、账本追踪与测试护栏》](https://www.bilibili.com/opus/1271047922937495559)（HarrickHeng，2026-11-17）。本文吸收其原则并按 JIssWeb 的 OpenSpec + pm-plan 体系落地，不照搬文中的技术栈。
> **唯一权威**：本文件是「怎么做开发」的唯一权威。`CLAUDE.md`、`README.md`、OpenSpec 提示词与 Cursor 规则只做摘要或导航；与本文冲突时以本文为准，并修正旧文案。

## 1. 三条原则

1. **规格约束先行**：一类事实只保留一个权威来源。先确认现行规格与模块边界，再改代码。
2. **账本如实追踪**：设计文档写「应该怎么做」，实现账本写「已经做到哪、证据是什么」。未合并、未验证的工作不能写成已交付。
3. **测试锁死行为**：每个行为变更配套回归测试；提交与合并前必须通过项目定义的全部门禁，不能以「应该能过」代替输出。

## 2. 权威文档地图

| 想知道什么 | 唯一权威位置 | 说明 |
| --- | --- | --- |
| 产品要做什么、优先级、里程碑 | `docs/PRD-*.md`、`scripts/github-sync/pm-plan.yaml`（镜像 GitHub Issues） | 产品意图，不是技术验收契约 |
| 已生效的行为契约 | `openspec/specs/<capability>/spec.md` | 归档后才进入现行规范；`SHALL` / `MUST` / `Scenario` 是验收依据 |
| 正在讨论或施工的契约增量 | `openspec/changes/<change>/proposal.md`、`design.md`、`specs/**`、`tasks.md` | 未归档前只代表「提案/施工中」，不能冒充现行规范 |
| 模块应如何设计 | `docs/modules/<module>/design.md` | 目标与非目标、边界与接口、数据与一致性、并发/性能约束 |
| 模块已经做到哪 | `docs/modules/<module>/ledger.md` | 当前状态、已交付、进行中、缺口与风险、更新记录 |
| 进度总览与会话入口 | `docs/modules/README.md` → 各模块 `ledger.md` | 只做导航与快照，事实以模块账本和 git/PR 为准 |
| 开发流程 | `docs/development/WORKFLOW.md`（本文） | 其他文档中的流程只做摘要 |
| AI 会话手册 | `CLAUDE.md`、`.cursor/rules/development-workflow.mdc` | 每次会话加载的架构速览、红线与导航 |
| UI 视觉约束 | `docs/ui/design-spec.md`、`.cursor/rules/forum-ui.mdc` | 视觉规范仍由它们负责 |

**冲突处理**：git、PR、CI 与已归档 spec 是事实来源；账本和提示词不是。发现文档落后或互相矛盾时，不静默绕过：把差异写入对应模块账本的「缺口与风险」或「更新记录」，并在当前变更内修正应负责的文档。现行 `openspec/specs/` 只能通过新的变更（经归档同步）修改，不在施工分支上手改来迁就实现。

## 3. 模块双文件：设计规格 + 实现账本

每个模块在 `docs/modules/<module>/` 下必须成对存在：

- `design.md`：回答「应该怎么做」。稳定边界改变时，在同一个 PR 内更新。
- `ledger.md`：回答「已经做了什么」。**代码实现完成并通过对应验证后立即更新**，不等归档才补。

新增模块：复制 [`templates/module-design.md`](./templates/module-design.md) 与 [`templates/module-ledger.md`](./templates/module-ledger.md)，在 `docs/modules/README.md` 登记，然后运行 `npm run workflow:check`。

### 3.1 账本状态口径

| 状态 | 判定标准 | 可否计入完成度 |
| --- | --- | --- |
| **已交付** | 已合并到 `master`；行为契约已归档进 `openspec/specs/`；验证证据可追溯 | 可以 |
| **进行中** | 有 active change、分支或 PR，但尚未全部合并且归档 | 不可以 |
| **待开始** | 只在产品规划或里程碑描述中，尚无已接受的 change | 不可以 |
| **缺口/风险** | 已知未实现、环境性无法验证、规格漂移、已回滚或待确认项 | 不可以 |

**证据规则**：

- 每条「已交付」至少写明：行为契约链接、代码入口或模块、交付/合并证据、验证证据。基线回填可用归档记录、合并提交、PR 与当时 CI 结果，但要注明是基线证据，不能声称本次重新跑过。
- 勾选 `tasks.md` 的 `- [x]` 等同于声明「该条实际完成且有证据」。提交 ≠ 合并，CI 通过 ≠ 已归档；复合任务若部分未发生，拆开逐条记录。
- 一个能力跨多个模块时，只在其主责模块账本登记「已交付」，其他模块账本写清依赖或影响，避免重复计算。
- 每次账本更新都在「更新记录」追加日期、变更与证据；不覆盖历史。

## 4. 闭环操作流程

```
会话接手 → 探索（只读） → 提案（/opsx:propose） → 施工（/opsx:apply）
   ↑                                                    ↓
   └── 归档/同步（/opsx:archive） ← 合并 master ← PR + CI 门禁 + change-review
```

### 4.1 会话接手 / 探索（只读）

1. 读 `docs/modules/README.md`，按任务找到受影响模块，读其 `design.md`、`ledger.md`。
2. 读相关现行 `openspec/specs/`、active change 的 `proposal.md` / `design.md` / `tasks.md`，并核对 `git status`、分支、PR 与 CI 事实。
3. 对外先报告：现在做到哪、什么是进行中、下一步与缺口是什么；发现账本与 git/PR 不一致时先记录差异，不沿用过时勾选。
4. `/opsx:explore` 只讨论方案与风险，不写业务代码，不把探索写成已交付。

### 4.2 提案（`/opsx:propose`）

1. 创建或更新 `openspec/changes/<change>/`：`proposal.md`（含非目标）、`design.md`、行为 delta `specs/<capability>/spec.md`、`tasks.md`。
2. 在受影响模块 `ledger.md` 的「进行中」章节登记完整变更目录名、范围与当前事实。可以使用普通文本、行内代码或链接。历史提及和围栏代码示例不算登记。提案阶段只算「提出」，不算实现完成。
3. 若会改变模块边界、数据所有权、并发或性能约束，同一变更内更新对应 `design.md`。
4. `tasks.md` 必须包含：回归测试、验证命令/结果记录、账本更新、审查、PR、合并后的归档与 pm-plan 同步。任务粒度和证据要求见 `openspec/config.yaml` 与模板。

### 4.3 施工（`/opsx:apply`）

1. 开工前核对 active change 的现行任务；遵循 TDD：行为变更先写失败测试，再最小实现至通过。前端还要验证黄金路径；确实不能运行时明确写「未验证及原因」，不得写成通过。
2. 每完成一个任务：先跑对应验证，通过后才勾选；同步更新账本「进行中」的已实现接口/类/行为、测试证据与未决缺口。
3. **实现发现规格有缺陷或不可行**：停止静默偏离，反向修改本 change 的 `proposal.md` / `design.md` / delta spec，并在账本或本 change 的决策记录说明「原规格 → 实际约束 → 新决定」。涉及产品范围的改动仍按 README 的角色边界与产品端确认。
4. 保持任务、规格、代码、账本四者同步；不得在未合并前把账本状态改为「已交付」。

### 4.4 审查与验证（`change-review` + PR）

1. 逐条核对 delta 与相关现行 spec 的 `SHALL` / `MUST` / `Scenario`，确认未越出非目标；对照模块 `design.md` 检查边界、并发与性能约束。
2. 按第 5 节执行验证，并把命令与真实结果写入 PR 的「验证证据」；若有未跑或环境性失败，列入「未覆盖/风险」，不能称全绿。
3. 确认 `ledger.md` 已更新、没有把进行中写成已交付、没有抢先勾选。运行 `npm run workflow:check`；改动流程工具时同时运行 `npm run workflow:test`。
4. 按 `.github/pull_request_template.md` 创建 PR；CI 必需 job 全绿且评审通过才合并。

### 4.5 交付、归档与同步（PR 合并进 `master` 之后）

1. 以 PR 已合并、合并提交存在为交付边界。
2. `/opsx:archive` 归档 change 并把 delta 同步进 `openspec/specs/`；随后把模块 `ledger.md` 的该能力从「进行中」移入「已交付」，补齐归档链接、PR/合并提交、验证证据与余留缺口。
3. 更新 `scripts/github-sync/pm-plan.yaml` 与对应 Issue 状态，运行 `npm run pm:push`；保留已关闭条目的 `title` / `body` / `issue_number` 等字段。同步里程碑描述，避免出现「已交付仍写剩余」。
4. 再运行 `npm run workflow:check`。被回滚或关闭但未合并的 change：不得留在「已交付」，在账本写明回滚/放弃原因与现状。

## 5. 测试护栏与验证协议

1. **测试先于实现**：新增或修复行为先补自动化测试并纳入回归套件；至少要覆盖正常路径、关键边界与失败路径。仅手工验证或临时脚本不能替代回归测试。
2. **任务级验证**：每完成一个任务运行最接近的 targeted test（后端 `dotnet test --filter ...`、前端 `npx vitest run <spec>`）。测试文件/命令写入账本或 tasks。
3. **变更级回归**：触及的项目运行其完整测试/构建；前端为 `vue-tsc` + Vitest + `vite build`，后端至少做解决方案构建并跑受影响测试项目。UI 变更补浏览器黄金路径证据；不能执行时在 PR 与账本标注。
4. **提交/合并门禁**：`.github/workflows/ci.yml` 中全部必需 job 通过，包括后端五个完整测试项目、前端类型检查/单测/构建，[隔离浏览器回归](../../scripts/e2e/README.md)以及文档/账本一致性 job。CI 是最终护栏，不绕过、不删除失败测试来求绿。
5. **诚实口径**：[后端入口](../../scripts/workflow/test-backend.sh) 通过 Docker 运行 Redis 集成测试，无筛选执行 Model、User、Report、Accounting 和 BFF。新增测试项目须同步纳入入口和[覆盖检查](../../scripts/workflow/test-backend.test.mjs)。核对各项目实际执行与跳过数，未运行的项目、用例或浏览器路径须列入账本「缺口与风险」和 PR。Docker 不可用、零发现或验证失败时保留失败结果。
6. **证据留痕**：PR 写命令、通过/失败数量、跳过项与原因；账本写回归落点（测试路径或套件）与结果。任何「全量通过」都须有时间、命令与输出来源。

## 6. 角色边界与异常

- 产品端（PM）：PRD、实施蓝图、`pm-plan.yaml`；决定做什么、优先级与验收目标。工程端：OpenSpec、模块设计、账本、测试、PR；决定怎么做并证明做对了。任何一方不替对方伪造状态。
- 紧急 bug：可直接开 change 修复，但同样要补回归测试、模块账本与归档；Issue 可事后补录。
- 规格不明确：先提出差异并确认，不自行扩展；未决写入账本缺口/风险。
- 并行变更：使用独立 git worktree 或分支，避免共享 active change、账本和 tasks 的并发修改冲突；合并前由整合者统一更新账本。
- `git pull` 只更新 Git 提交；`npm run pm:pull` 才回填 GitHub Issues 到 `pm-plan.yaml`；`pm:push` 只在合并后同步已发生的事实。
- 模板位于 [`templates/`](./templates/)；流程自动校验入口：`npm run workflow:check`；校验器自身测试：`npm run workflow:test`。
